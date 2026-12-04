using System.ComponentModel.DataAnnotations;
using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Accounts;

public sealed record AccountDto(
    Guid Id, string AccountNumber, string Name, AccountKind Kind, string Currency, AccountStatus Status,
    decimal Balance, decimal AvailableBalance, decimal OverdraftLimit, Guid? CustomerId, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt);

public sealed record OpenAccountRequest(
    [property: Required] AccountKind Kind,
    [property: RegularExpression("^[A-Z]{3}$")] string? Currency,
    [property: StringLength(60)] string? Name);

public sealed record AccountStatusRequest([property: Required, StringLength(300, MinimumLength = 3)] string Reason);

public sealed record AccountSearch(string? AccountNumber, Guid? CustomerId, AccountStatus? Status, AccountKind? Kind,
    int Page = 1, int PageSize = 20) : PageRequest(Page, PageSize);

public sealed record StatementLineDto(string Reference, string Type, string Description, string Direction, decimal Amount,
    decimal BalanceAfter, DateTimeOffset PostedAt);

public sealed record StatementDto(AccountDto Account, DateOnly From, DateOnly To, decimal OpeningBalance, decimal ClosingBalance,
    decimal TotalCredits, decimal TotalDebits, IReadOnlyList<StatementLineDto> Lines);

public sealed class AccountService(
    IBankDbContext db, ICurrentUser user, AccountAccess access, CustomerService customers, AuditWriter audit, Notifier notifier, TimeProvider clock)
{
    public const int MaxOpenAccountsPerCustomer = 10;
    private const string AccountNumberConstraint = "ux_accounts_account_number";

    public async Task<AccountDto> OpenAsync(OpenAccountRequest request, CancellationToken ct)
    {
        var customer = await customers.GetCurrentAsync(ct);
        customer.EnsureActive();
        var currency = request.Currency ?? Currency.Default;
        var openCount = await db.Accounts.CountAsync(a => a.CustomerId == customer.Id && a.Status != AccountStatus.Closed, ct);
        if (openCount >= MaxOpenAccountsPerCustomer)
            throw new DomainException(ErrorCodes.ValidationFailed, $"A customer may hold at most {MaxOpenAccountsPerCustomer} open accounts.");

        for (var attempt = 1; ; attempt++)
        {
            var account = Account.OpenCustomerAccount(customer.Id, request.Kind, currency, request.Name, clock.GetUtcNow());
            db.Accounts.Add(account);
            audit.Record("account.opened", "Account", account.Id, new { account.AccountNumber, account.Kind, account.Currency });
            notifier.Notify(user.UserId, customer.Email, NotificationCategory.Account, "Account opened",
                $"Your {account.Kind.ToString().ToLowerInvariant()} account {Mask(account.AccountNumber)} is ready.");
            try
            {
                await db.SaveChangesAsync(ct);
                return ToDto(account);
            }
            catch (Exception ex) when (attempt < 3 && db.IsUniqueViolation(ex, AccountNumberConstraint))
            {
                db.ClearChangeTracker(); // account-number collision: retry with a fresh number
                customer = await customers.GetCurrentAsync(ct);
            }
        }
    }

    public async Task<IReadOnlyList<AccountDto>> ListMineAsync(CancellationToken ct)
    {
        var customerId = await access.CurrentCustomerIdAsync(ct) ?? throw new NotFoundException("Customer profile");
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CustomerId == customerId)
            .OrderBy(a => a.Status).ThenBy(a => a.OpenedAt).ToListAsync(ct);
        return accounts.Select(ToDto).ToList();
    }

    public async Task<AccountDto> GetAsync(Guid id, CancellationToken ct)
    {
        await access.EnsureAccessibleAsync(id, ct);
        return ToDto(await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == id, ct));
    }

    public async Task<PagedResult<AccountDto>> SearchAsync(AccountSearch search, CancellationToken ct)
    {
        var q = db.Accounts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search.AccountNumber)) q = q.Where(a => a.AccountNumber.StartsWith(search.AccountNumber.Trim()));
        if (search.CustomerId is { } cid) q = q.Where(a => a.CustomerId == cid);
        if (search.Status is { } st) q = q.Where(a => a.Status == st);
        if (search.Kind is { } k) q = q.Where(a => a.Kind == k);
        var page = await q.OrderByDescending(a => a.OpenedAt).ToPagedAsync(search, ct);
        return new PagedResult<AccountDto>(page.Items.Select(ToDto).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public Task<AccountDto> FreezeAsync(Guid id, string reason, CancellationToken ct) =>
        ChangeStatusAsync(id, "account.frozen", a => a.Freeze(), reason, "Account frozen", "has been frozen. Outgoing payments are blocked.", ct);

    public Task<AccountDto> UnfreezeAsync(Guid id, string reason, CancellationToken ct) =>
        ChangeStatusAsync(id, "account.unfrozen", a => a.Unfreeze(), reason, "Account unfrozen", "is active again.", ct);

    public async Task<AccountDto> CloseAsync(Guid id, string reason, CancellationToken ct)
    {
        await access.EnsureAccessibleAsync(id, ct);
        return await ChangeStatusAsync(id, "account.closed", a => a.Close(clock.GetUtcNow()), reason, "Account closed", "has been closed.", ct);
    }

    /// <summary>Status changes lock the row so they serialize with concurrent postings.</summary>
    private async Task<AccountDto> ChangeStatusAsync(Guid id, string action, Action<Account> change, string reason, string title,
        string message, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await db.LockAccountsAsync([id], ct);
        if (!locked.TryGetValue(id, out var account) || account.IsInternal) throw new NotFoundException("Account");
        var previous = account.Status;
        change(account);
        audit.Record(action, "Account", account.Id, new { from = previous, to = account.Status, reason });
        if (account.CustomerId is { } customerId)
        {
            var owner = await db.Customers.AsNoTracking().Where(c => c.Id == customerId).Select(c => new { c.UserId, c.Email }).SingleAsync(ct);
            notifier.Notify(owner.UserId, owner.Email, NotificationCategory.Account, title, $"Your account {Mask(account.AccountNumber)} {message}");
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToDto(account);
    }

    public async Task<StatementDto> StatementAsync(Guid id, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from) throw RequestValidationException.For("to", "'to' must be on or after 'from'.");
        if (to.DayNumber - from.DayNumber > 366) throw RequestValidationException.For("to", "A statement can cover at most 366 days.");
        var account = await GetAsync(id, ct);
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        var opening = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.AccountId == id && e.CreatedAt < start)
            .OrderByDescending(e => e.Id).Select(e => (decimal?)e.BalanceAfter).FirstOrDefaultAsync(ct) ?? 0m;

        var lines = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.AccountId == id && e.CreatedAt >= start && e.CreatedAt < end)
            .OrderBy(e => e.Id)
            .Join(db.LedgerTransactions, e => e.TransactionId, t => t.Id, (e, t) => new { e, t })
            .Select(x => new StatementLineDto(x.t.Reference, x.t.Type.ToString(), x.t.Description, x.e.Direction.ToString(),
                x.e.Amount, x.e.BalanceAfter, x.e.CreatedAt))
            .ToListAsync(ct);

        var credits = lines.Where(l => l.Direction == "Credit").Sum(l => l.Amount);
        var debits = lines.Where(l => l.Direction == "Debit").Sum(l => l.Amount);
        var closing = lines.Count > 0 ? lines[^1].BalanceAfter : opening;
        if (opening + credits - debits != closing)
            throw new InvalidOperationException($"Statement for account {id} does not reconcile."); // invariant guard
        return new StatementDto(account, from, to, opening, closing, credits, debits, lines);
    }

    public static string Mask(string accountNumber) => $"****{accountNumber[^4..]}";

    public static AccountDto ToDto(Account a) => new(a.Id, a.AccountNumber, a.Name, a.Kind, a.Currency, a.Status, a.Balance,
        a.IsInternal ? a.Balance : a.AvailableBalance, a.OverdraftLimit, a.CustomerId, a.OpenedAt, a.ClosedAt);
}

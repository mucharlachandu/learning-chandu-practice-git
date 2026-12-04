using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Accounts;
using DigitalBank.Application.Common;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Ledger;

public sealed record DepositRequest(
    [property: Required] Guid AccountId,
    [property: Range(typeof(decimal), "0.01", "1000000")] decimal Amount,
    [property: StringLength(140)] string? Description);

public sealed record WithdrawalRequest(
    [property: Required] Guid AccountId,
    [property: Range(typeof(decimal), "0.01", "1000000")] decimal Amount,
    [property: StringLength(140)] string? Description);

public sealed record TransferRequest(
    [property: Required] Guid FromAccountId,
    [property: Required, RegularExpression(@"^\d{12}$")] string ToAccountNumber,
    [property: Range(typeof(decimal), "0.01", "1000000")] decimal Amount,
    [property: StringLength(140)] string? Description);

public sealed record ReversalRequest([property: Required, StringLength(300, MinimumLength = 3)] string Reason);

/// <summary>
/// The only component that moves money. Every posting runs in a database transaction that row-locks the affected
/// accounts, validates business rules, inserts a balanced journal and updates cached balances atomically.
/// </summary>
public sealed class LedgerService(
    IBankDbContext db, ICurrentUser user, AccountAccess access, AuditWriter audit, Notifier notifier,
    TransactionQueries queries, TimeProvider clock)
{
    public const decimal LargeTransactionThreshold = 10_000m;
    public const string IdempotencyConstraint = "ux_ledger_transactions_idempotency";
    public const string ReversalConstraint = "ux_ledger_transactions_reversal_of";

    public Task<TransactionReceiptDto> DepositAsync(DepositRequest r, string idempotencyKey, CancellationToken ct) =>
        RunIdempotentAsync(idempotencyKey, ("deposit", r), async requestHash =>
        {
            var target = await access.EnsureAccessibleAsync(r.AccountId, ct);
            await EnsureCustomerActiveAsync(target, ct);
            var money = Money.FromUserInput(r.Amount, target.Currency);
            var cashId = await SystemAccountIdAsync(SystemAccounts.Cash, target.Currency, ct);
            var locked = await db.LockAccountsAsync([target.Id, cashId], ct);
            return LedgerTransaction.Post(TransactionType.Deposit, money.Currency,
                [new(locked[cashId], EntryDirection.Debit, money.Amount), new(locked[target.Id], EntryDirection.Credit, money.Amount)],
                Describe(r.Description, "Cash deposit"), user.UserId, clock.GetUtcNow(), idempotencyKey, requestHash);
        }, ct);

    public Task<TransactionReceiptDto> WithdrawAsync(WithdrawalRequest r, string idempotencyKey, CancellationToken ct) =>
        RunIdempotentAsync(idempotencyKey, ("withdrawal", r), async requestHash =>
        {
            var source = await access.EnsureAccessibleAsync(r.AccountId, ct);
            EnsureDepositAccount(source);
            await EnsureCustomerActiveAsync(source, ct);
            var money = Money.FromUserInput(r.Amount, source.Currency);
            var cashId = await SystemAccountIdAsync(SystemAccounts.Cash, source.Currency, ct);
            var locked = await db.LockAccountsAsync([source.Id, cashId], ct);
            return LedgerTransaction.Post(TransactionType.Withdrawal, money.Currency,
                [new(locked[source.Id], EntryDirection.Debit, money.Amount), new(locked[cashId], EntryDirection.Credit, money.Amount)],
                Describe(r.Description, "Cash withdrawal"), user.UserId, clock.GetUtcNow(), idempotencyKey, requestHash);
        }, ct);

    public Task<TransactionReceiptDto> TransferAsync(TransferRequest r, string idempotencyKey, CancellationToken ct) =>
        RunIdempotentAsync(idempotencyKey, ("transfer", r), async requestHash =>
        {
            var source = await access.EnsureAccessibleAsync(r.FromAccountId, ct);
            EnsureDepositAccount(source);
            await EnsureCustomerActiveAsync(source, ct);
            var destinationId = await db.Accounts.AsNoTracking()
                .Where(a => a.AccountNumber == r.ToAccountNumber && a.Kind != AccountKind.Internal)
                .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Recipient account");
            if (destinationId == source.Id)
                throw new DomainException(ErrorCodes.SameAccount, "Source and destination accounts must differ.");
            var money = Money.FromUserInput(r.Amount, source.Currency);
            var locked = await db.LockAccountsAsync([source.Id, destinationId], ct);
            return LedgerTransaction.Post(TransactionType.Transfer, money.Currency,
                [new(locked[source.Id], EntryDirection.Debit, money.Amount), new(locked[destinationId], EntryDirection.Credit, money.Amount)],
                Describe(r.Description, $"Transfer to {AccountService.Mask(r.ToAccountNumber)}"), user.UserId, clock.GetUtcNow(), idempotencyKey, requestHash);
        }, ct);

    /// <summary>Staff-only: posts a compensating transaction that mirrors every entry of the original.</summary>
    public async Task<TransactionReceiptDto> ReverseAsync(Guid transactionId, ReversalRequest r, CancellationToken ct)
    {
        var original = await db.LedgerTransactions.AsNoTracking().Include(t => t.Entries)
            .SingleOrDefaultAsync(t => t.Id == transactionId, ct) ?? throw new NotFoundException("Transaction");
        if (original.Type is TransactionType.LoanDisbursement or TransactionType.LoanRepayment)
            throw new DomainException(ErrorCodes.NotReversible, "Loan transactions are corrected through the loan module, not reversed.");
        if (await db.LedgerTransactions.AnyAsync(t => t.ReversalOfId == transactionId, ct))
            throw new ConflictException(ErrorCodes.AlreadyReversed, "This transaction has already been reversed.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var locked = await db.LockAccountsAsync(original.Entries.Select(e => e.AccountId), ct);
            var reversal = LedgerTransaction.Post(TransactionType.Reversal, original.Currency, original.BuildReversalLegs(locked),
                $"Reversal of {original.Reference}: {r.Reason.Trim()}", user.UserId, clock.GetUtcNow(), reversalOfId: original.Id);
            await RecordPostingAsync(reversal, locked.Values, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return await queries.ReceiptAsync(reversal.Id, ct);
        }
        catch (Exception ex) when (db.IsUniqueViolation(ex, ReversalConstraint))
        {
            throw new ConflictException(ErrorCodes.AlreadyReversed, "This transaction has already been reversed.");
        }
    }

    /// <summary>
    /// Adds a posted transaction to the unit of work together with its audit record, customer notifications and
    /// (for large amounts) a staff alert. Used by other modules (cards, loans) that manage their own transaction.
    /// </summary>
    public async Task RecordPostingAsync(LedgerTransaction txn, IEnumerable<Account> accounts, CancellationToken ct)
    {
        db.LedgerTransactions.Add(txn);
        audit.Record($"ledger.{txn.Type.ToString().ToLowerInvariant()}", "LedgerTransaction", txn.Id,
            new { txn.Reference, txn.Amount, txn.Currency, txn.ReversalOfId });

        var accountList = accounts.ToList();
        var customerIds = accountList.Where(a => a.CustomerId != null).Select(a => a.CustomerId!.Value).Distinct().ToList();
        var owners = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.UserId, c.Email }).ToDictionaryAsync(c => c.Id, ct);

        foreach (var entry in txn.Entries)
        {
            var account = accountList.Single(a => a.Id == entry.AccountId);
            if (account.CustomerId is not { } cid || !owners.TryGetValue(cid, out var owner)) continue;
            var sign = entry.Direction == EntryDirection.Credit ? "+" : "-";
            notifier.Notify(owner.UserId, owner.Email, NotificationCategory.Transaction,
                $"{Humanize(txn.Type)} {sign}{entry.Amount:N2} {txn.Currency}",
                $"{Humanize(txn.Type)} of {entry.Amount:N2} {txn.Currency} on account {AccountService.Mask(account.AccountNumber)}. " +
                $"New balance: {entry.BalanceAfter:N2} {txn.Currency}. Reference: {txn.Reference}.");
        }

        if (txn.Amount >= LargeTransactionThreshold)
            notifier.AlertStaff("Large transaction", $"{Humanize(txn.Type)} {txn.Reference} for {txn.Amount:N2} {txn.Currency} requires review.");
    }

    public async Task<Guid> SystemAccountIdAsync(string code, string currency, CancellationToken ct) =>
        await db.Accounts.AsNoTracking().Where(a => a.SystemCode == code && a.Currency == currency)
            .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct)
        ?? throw new InvalidOperationException($"System account {code} ({currency}) is not configured.");

    /// <summary>
    /// Executes a posting at most once per (user, idempotency key). A replay with the same payload returns the original
    /// receipt; a replay with a different payload is rejected with 409. Failed attempts are not recorded, so a client may
    /// retry them with the same key.
    /// </summary>
    internal async Task<TransactionReceiptDto> RunIdempotentAsync(string idempotencyKey, object request,
        Func<string, Task<LedgerTransaction>> post, CancellationToken ct)
    {
        var hash = HashRequest(request);
        if (await FindReplayAsync(idempotencyKey, hash, ct) is { } replay) return replay;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var txn = await post(hash);
            var accounts = db.ChangeTrackerAccounts();
            await RecordPostingAsync(txn, accounts, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return await queries.ReceiptAsync(txn.Id, ct);
        }
        catch (Exception ex) when (db.IsUniqueViolation(ex, IdempotencyConstraint))
        {
            // A concurrent request with the same key committed first.
            await tx.RollbackAsync(CancellationToken.None);
            db.ClearChangeTracker();
            return await FindReplayAsync(idempotencyKey, hash, ct)
                   ?? throw new ConflictException("idempotency_conflict", "A concurrent request with this idempotency key is in progress.");
        }
    }

    private async Task<TransactionReceiptDto?> FindReplayAsync(string key, string hash, CancellationToken ct)
    {
        var existing = await db.LedgerTransactions.AsNoTracking()
            .Where(t => t.InitiatedByUserId == user.UserId && t.IdempotencyKey == key)
            .Select(t => new { t.Id, t.RequestHash }).SingleOrDefaultAsync(ct);
        if (existing is null) return null;
        if (existing.RequestHash != hash)
            throw new ConflictException("idempotency_key_reused", "This idempotency key was already used for a different request.");
        return await queries.ReceiptAsync(existing.Id, ct) with { Replayed = true };
    }

    private static string HashRequest(object request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, request.GetType(),
            new JsonSerializerOptions { IncludeFields = true }))));

    private async Task EnsureCustomerActiveAsync(AccountSummary account, CancellationToken ct)
    {
        if (access.IsStaff || account.CustomerId is not { } customerId) return;
        var status = await db.Customers.AsNoTracking().Where(c => c.Id == customerId).Select(c => c.Status).SingleAsync(ct);
        if (status != CustomerStatus.Active)
            throw new DomainException(ErrorCodes.CustomerNotActive, $"Customer profile is {status}.");
    }

    private static void EnsureDepositAccount(AccountSummary account)
    {
        if (account.Kind is not (AccountKind.Checking or AccountKind.Savings))
            throw new DomainException(ErrorCodes.ValidationFailed, "Money can only be withdrawn or transferred from checking or savings accounts.");
    }

    private static string Describe(string? description, string fallback) =>
        string.IsNullOrWhiteSpace(description) ? fallback : description.Trim();

    internal static string Humanize(TransactionType type) => type switch
    {
        TransactionType.CardPurchase => "Card purchase",
        TransactionType.LoanDisbursement => "Loan disbursement",
        TransactionType.LoanRepayment => "Loan repayment",
        _ => type.ToString(),
    };
}

internal static class BankDbContextExtensions
{
    /// <summary>The accounts locked (and therefore tracked) in the current unit of work.</summary>
    public static IEnumerable<Account> ChangeTrackerAccounts(this IBankDbContext db) => db.Accounts.Local;
}

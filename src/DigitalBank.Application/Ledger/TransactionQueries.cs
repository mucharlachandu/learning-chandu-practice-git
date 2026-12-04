using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Accounts;
using DigitalBank.Application.Common;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Ledger;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Ledger;

public sealed record ReceiptEntryDto(string Account, string AccountName, string Direction, decimal Amount, decimal? BalanceAfter);

public sealed record TransactionReceiptDto(
    Guid Id, string Reference, TransactionType Type, string Status, decimal Amount, string Currency, string Description,
    DateTimeOffset CreatedAt, IReadOnlyList<ReceiptEntryDto> Entries, string? ReversalOfReference, string? ReversedByReference,
    bool Replayed = false);

public sealed record HistoryItemDto(
    Guid TransactionId, string Reference, TransactionType Type, string Description, string Direction, decimal Amount,
    decimal BalanceAfter, string Currency, DateTimeOffset CreatedAt, bool Reversed);

public sealed record HistoryFilter(
    DateOnly? From, DateOnly? To, TransactionType? Type, decimal? MinAmount, decimal? MaxAmount, string? Sort,
    int Page = 1, int PageSize = 20) : PageRequest(Page, PageSize);

public sealed record MonitoringFilter(
    string? Reference, TransactionType? Type, decimal? MinAmount, DateOnly? From, DateOnly? To, bool? LargeOnly,
    int Page = 1, int PageSize = 20) : PageRequest(Page, PageSize);

public sealed record MonitoringItemDto(
    Guid Id, string Reference, TransactionType Type, decimal Amount, string Currency, string Description, DateTimeOffset CreatedAt,
    bool Reversed, bool IsReversal, bool Large);

/// <summary>Read side of the ledger: no tracking, projections straight to DTOs.</summary>
public sealed class TransactionQueries(IBankDbContext db, AccountAccess access)
{
    public async Task<PagedResult<HistoryItemDto>> HistoryAsync(Guid accountId, HistoryFilter f, CancellationToken ct)
    {
        await access.EnsureAccessibleAsync(accountId, ct);
        var q = from e in db.LedgerEntries.AsNoTracking()
                join t in db.LedgerTransactions.AsNoTracking() on e.TransactionId equals t.Id
                where e.AccountId == accountId
                select new { e, t };
        if (f.From is { } from) { var s = Start(from); q = q.Where(x => x.e.CreatedAt >= s); }
        if (f.To is { } to) { var s = Start(to.AddDays(1)); q = q.Where(x => x.e.CreatedAt < s); }
        if (f.Type is { } type) q = q.Where(x => x.t.Type == type);
        if (f.MinAmount is { } min) q = q.Where(x => x.e.Amount >= min);
        if (f.MaxAmount is { } max) q = q.Where(x => x.e.Amount <= max);
        q = f.Sort switch
        {
            "amount" => q.OrderBy(x => x.e.Amount).ThenBy(x => x.e.Id),
            "-amount" => q.OrderByDescending(x => x.e.Amount).ThenByDescending(x => x.e.Id),
            "date" => q.OrderBy(x => x.e.Id),
            _ => q.OrderByDescending(x => x.e.Id), // newest first (entry ids are monotonically increasing)
        };
        return await q.Select(x => new HistoryItemDto(x.t.Id, x.t.Reference, x.t.Type, x.t.Description, x.e.Direction.ToString(),
                x.e.Amount, x.e.BalanceAfter, x.e.Currency, x.e.CreatedAt,
                db.LedgerTransactions.Any(r => r.ReversalOfId == x.t.Id)))
            .ToPagedAsync(f, ct);
    }

    public async Task<TransactionReceiptDto> ReceiptByReferenceAsync(string reference, CancellationToken ct)
    {
        var id = await db.LedgerTransactions.AsNoTracking().Where(t => t.Reference == reference.Trim().ToUpperInvariant())
            .Select(t => (Guid?)t.Id).SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Transaction");
        return await ReceiptAsync(id, ct);
    }

    /// <summary>
    /// Receipt visible to staff, or to a customer who owns at least one account in the transaction. A customer sees their
    /// own account numbers in full and other parties' masked.
    /// </summary>
    public async Task<TransactionReceiptDto> ReceiptAsync(Guid id, CancellationToken ct)
    {
        var txn = await db.LedgerTransactions.AsNoTracking().Include(t => t.Entries)
            .SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Transaction");
        var accountIds = txn.Entries.Select(e => e.AccountId).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.AccountNumber, a.Name, a.CustomerId, a.Kind }).ToDictionaryAsync(a => a.Id, ct);

        var viewerCustomerId = access.IsStaff ? null : await access.CurrentCustomerIdAsync(ct);
        if (!access.IsStaff && (viewerCustomerId is null || accounts.Values.All(a => a.CustomerId != viewerCustomerId)))
            throw new NotFoundException("Transaction");

        var reversalOf = txn.ReversalOfId is { } ro
            ? await db.LedgerTransactions.AsNoTracking().Where(t => t.Id == ro).Select(t => t.Reference).SingleAsync(ct)
            : null;
        var reversedBy = await db.LedgerTransactions.AsNoTracking().Where(t => t.ReversalOfId == id)
            .Select(t => t.Reference).SingleOrDefaultAsync(ct);

        var entries = txn.Entries.OrderBy(e => e.Sequence).Select(e =>
        {
            var a = accounts[e.AccountId];
            var own = access.IsStaff || a.CustomerId == viewerCustomerId;
            return new ReceiptEntryDto(
                a.Kind == AccountKind.Internal ? a.Name : own ? a.AccountNumber : AccountService.Mask(a.AccountNumber),
                a.Kind == AccountKind.Internal ? "Bank" : own ? a.Name : "External party",
                e.Direction.ToString(), e.Amount, own ? e.BalanceAfter : null);
        }).ToList();

        return new TransactionReceiptDto(txn.Id, txn.Reference, txn.Type, reversedBy is null ? "Posted" : "Reversed", txn.Amount,
            txn.Currency, txn.Description, txn.CreatedAt, entries, reversalOf, reversedBy);
    }

    /// <summary>Staff transaction monitoring across the whole bank.</summary>
    public async Task<PagedResult<MonitoringItemDto>> MonitorAsync(MonitoringFilter f, CancellationToken ct)
    {
        var q = db.LedgerTransactions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(f.Reference)) q = q.Where(t => t.Reference.StartsWith(f.Reference.Trim().ToUpper()));
        if (f.Type is { } type) q = q.Where(t => t.Type == type);
        if (f.MinAmount is { } min) q = q.Where(t => t.Amount >= min);
        if (f.LargeOnly == true) q = q.Where(t => t.Amount >= LedgerService.LargeTransactionThreshold);
        if (f.From is { } from) { var s = Start(from); q = q.Where(t => t.CreatedAt >= s); }
        if (f.To is { } to) { var s = Start(to.AddDays(1)); q = q.Where(t => t.CreatedAt < s); }
        return await q.OrderByDescending(t => t.CreatedAt)
            .Select(t => new MonitoringItemDto(t.Id, t.Reference, t.Type, t.Amount, t.Currency, t.Description, t.CreatedAt,
                db.LedgerTransactions.Any(r => r.ReversalOfId == t.Id), t.ReversalOfId != null,
                t.Amount >= LedgerService.LargeTransactionThreshold))
            .ToPagedAsync(f, ct);
    }

    private static DateTimeOffset Start(DateOnly d) => new(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}

using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Common;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Loans;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Administration;

public sealed record CountByDto(string Key, int Count);
public sealed record BalanceByProductDto(AccountKind Kind, string Currency, int Accounts, decimal TotalBalance);

public sealed record DashboardDto(
    int TotalCustomers, IReadOnlyList<CountByDto> CustomersByStatus, int OpenAccounts, IReadOnlyList<BalanceByProductDto> Balances,
    int PendingLoans, decimal OutstandingLoanPrincipal, int TransactionsLast24h, decimal VolumeLast24h, int LargeTransactionsLast24h,
    int UnreadAlerts, DateTimeOffset GeneratedAt);

public sealed record AccountMismatchDto(Guid AccountId, string AccountNumber, decimal CachedBalance, decimal LedgerBalance);
public sealed record CurrencyTotalsDto(string Currency, decimal TotalDebits, decimal TotalCredits, decimal SumOfBalances);

public sealed record ReconciliationReportDto(
    bool Balanced, int AccountsChecked, int TransactionsChecked, IReadOnlyList<CurrencyTotalsDto> Totals,
    IReadOnlyList<AccountMismatchDto> AccountMismatches, IReadOnlyList<string> UnbalancedTransactions, DateTimeOffset RunAt);

public sealed record TransactionVolumeDto(TransactionType Type, string Currency, int Count, decimal Total);

public sealed record AuditLogDto(long Id, DateTimeOffset OccurredAt, Guid? ActorUserId, string Action, string EntityType, string? EntityId,
    string? Details, string? CorrelationId, string? IpAddress);

public sealed record AuditFilter(string? Action, string? EntityType, string? EntityId, Guid? ActorUserId, DateOnly? From, DateOnly? To,
    int Page = 1, int PageSize = 50) : PageRequest(Page, PageSize);

public sealed class AdminQueries(IBankDbContext db, AuditWriter audit, Notifier notifier, TimeProvider clock)
{
    public async Task<DashboardDto> DashboardAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = now.AddHours(-24);
        var byStatus = await db.Customers.GroupBy(c => c.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var recent = db.LedgerTransactions.Where(t => t.CreatedAt >= since);
        return new DashboardDto(
            byStatus.Sum(x => x.Count),
            byStatus.Select(x => new CountByDto(x.Key.ToString(), x.Count)).ToList(),
            await db.Accounts.CountAsync(a => a.Kind != AccountKind.Internal && a.Status != AccountStatus.Closed, ct),
            await BalancesByProductAsync(ct),
            await db.Loans.CountAsync(l => l.Status == LoanStatus.Pending, ct),
            await db.Loans.Where(l => l.Status == LoanStatus.Active).SumAsync(l => l.OutstandingPrincipal, ct),
            await recent.CountAsync(ct),
            await recent.Where(t => t.Type != TransactionType.Reversal).SumAsync(t => t.Amount, ct),
            await recent.CountAsync(t => t.Amount >= Ledger.LedgerService.LargeTransactionThreshold, ct),
            await db.Notifications.CountAsync(n => n.UserId == null && n.ReadAt == null, ct),
            now);
    }

    public Task<List<BalanceByProductDto>> BalancesByProductAsync(CancellationToken ct) =>
        db.Accounts.Where(a => a.Kind != AccountKind.Internal)
            .GroupBy(a => new { a.Kind, a.Currency })
            .OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Currency)
            .Select(g => new BalanceByProductDto(g.Key.Kind, g.Key.Currency, g.Count(), g.Sum(a => a.Balance)))
            .ToListAsync(ct);

    public Task<List<TransactionVolumeDto>> VolumeByTypeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return db.LedgerTransactions.Where(t => t.CreatedAt >= start && t.CreatedAt < end)
            .GroupBy(t => new { t.Type, t.Currency })
            .OrderBy(g => g.Key.Type).ThenBy(g => g.Key.Currency)
            .Select(g => new TransactionVolumeDto(g.Key.Type, g.Key.Currency, g.Count(), g.Sum(t => t.Amount)))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Full ledger reconciliation:
    /// (1) every transaction's debits equal its credits;
    /// (2) every account's cached balance equals Σcredits − Σdebits of its entries;
    /// (3) per currency, total debits equal total credits and all balances sum to zero.
    /// Any discrepancy raises a staff alert. The run itself is audited.
    /// </summary>
    public async Task<ReconciliationReportDto> ReconcileAsync(CancellationToken ct)
    {
        var unbalanced = await db.LedgerEntries
            .GroupBy(e => e.TransactionId)
            .Select(g => new
            {
                Id = g.Key,
                Net = g.Sum(e => e.Direction == EntryDirection.Debit ? e.Amount : -e.Amount),
                Count = g.Count(),
            })
            .Where(x => x.Net != 0 || x.Count < 2)
            .Join(db.LedgerTransactions, x => x.Id, t => t.Id, (x, t) => t.Reference)
            .ToListAsync(ct);

        var ledgerBalances = await db.LedgerEntries
            .GroupBy(e => e.AccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(e => e.Direction == EntryDirection.Credit ? e.Amount : -e.Amount) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Balance, ct);
        var accounts = await db.Accounts.AsNoTracking().Select(a => new { a.Id, a.AccountNumber, a.Balance }).ToListAsync(ct);
        var mismatches = accounts
            .Select(a => new AccountMismatchDto(a.Id, a.AccountNumber, a.Balance, ledgerBalances.GetValueOrDefault(a.Id)))
            .Where(m => m.CachedBalance != m.LedgerBalance).ToList();

        var totals = await db.LedgerEntries.GroupBy(e => e.Currency).Select(g => new
        {
            Currency = g.Key,
            Debits = g.Where(e => e.Direction == EntryDirection.Debit).Sum(e => e.Amount),
            Credits = g.Where(e => e.Direction == EntryDirection.Credit).Sum(e => e.Amount),
        }).ToListAsync(ct);
        var balanceSums = await db.Accounts.GroupBy(a => a.Currency).Select(g => new { g.Key, Sum = g.Sum(a => a.Balance) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var totalDtos = totals.Select(t => new CurrencyTotalsDto(t.Currency, t.Debits, t.Credits, balanceSums.GetValueOrDefault(t.Currency))).ToList();

        var balanced = unbalanced.Count == 0 && mismatches.Count == 0 &&
                       totalDtos.All(t => t.TotalDebits == t.TotalCredits && t.SumOfBalances == 0m);
        var report = new ReconciliationReportDto(balanced, accounts.Count, await db.LedgerTransactions.CountAsync(ct), totalDtos,
            mismatches, unbalanced, clock.GetUtcNow());

        audit.Record("ledger.reconciliation_run", "Ledger", null, new { report.Balanced, mismatches = mismatches.Count, unbalanced = unbalanced.Count });
        if (!balanced)
            notifier.AlertStaff("Reconciliation failed",
                $"{mismatches.Count} account mismatches and {unbalanced.Count} unbalanced transactions detected.");
        await db.SaveChangesAsync(ct);
        return report;
    }

    public Task<PagedResult<AuditLogDto>> AuditLogsAsync(AuditFilter f, CancellationToken ct)
    {
        var q = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(f.Action)) q = q.Where(a => a.Action.StartsWith(f.Action.Trim()));
        if (!string.IsNullOrWhiteSpace(f.EntityType)) q = q.Where(a => a.EntityType == f.EntityType.Trim());
        if (!string.IsNullOrWhiteSpace(f.EntityId)) q = q.Where(a => a.EntityId == f.EntityId.Trim());
        if (f.ActorUserId is { } actor) q = q.Where(a => a.ActorUserId == actor);
        if (f.From is { } from) { var s = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(a => a.OccurredAt >= s); }
        if (f.To is { } to) { var s = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(a => a.OccurredAt < s); }
        return q.OrderByDescending(a => a.Id)
            .Select(a => new AuditLogDto(a.Id, a.OccurredAt, a.ActorUserId, a.Action, a.EntityType, a.EntityId, a.Details, a.CorrelationId, a.IpAddress))
            .ToPagedAsync(f, ct);
    }
}

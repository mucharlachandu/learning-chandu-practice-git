using System.ComponentModel.DataAnnotations;
using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Accounts;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Ledger;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Loans;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Loans;

public sealed record LoanApplicationRequest(
    [property: Range(typeof(decimal), "500", "100000")] decimal Amount,
    [property: Range(3, 84)] int TermMonths,
    [property: Required, StringLength(200, MinimumLength = 3)] string Purpose,
    [property: Required] Guid DisbursementAccountId);

public sealed record ApproveLoanRequest([property: Range(typeof(decimal), "0", "36")] decimal AnnualRatePercent);

public sealed record RejectLoanRequest([property: Required, StringLength(300, MinimumLength = 3)] string Reason);

public sealed record RepayLoanRequest(Guid? FromAccountId);

public sealed record InstallmentDto(int Number, DateOnly DueDate, decimal Principal, decimal Interest, decimal Total,
    InstallmentStatus Status, DateTimeOffset? PaidAt, string? TransactionReference);

public sealed record LoanDto(
    Guid Id, Guid CustomerId, string? CustomerName, decimal Principal, string Currency, int TermMonths, string Purpose, LoanStatus Status,
    decimal? AnnualRatePercent, decimal OutstandingPrincipal, decimal? MonthlyPayment, Guid DisbursementAccountId, string? DisbursementAccountNumber,
    string? RejectionReason, DateTimeOffset? DecidedAt, DateTimeOffset CreatedAt, IReadOnlyList<InstallmentDto> Installments);

public sealed record LoanQuoteDto(decimal Amount, int TermMonths, decimal AnnualRatePercent, decimal MonthlyPayment, decimal TotalInterest,
    IReadOnlyList<InstallmentDto> Schedule);

public sealed record LoanSearch(LoanStatus? Status, int Page = 1, int PageSize = 20) : PageRequest(Page, PageSize);

public sealed class LoanService(
    IBankDbContext db, ICurrentUser user, AccountAccess access, CustomerService customers, LedgerService ledger,
    AuditWriter audit, Notifier notifier, TimeProvider clock)
{
    public const int MaxOpenLoansPerCustomer = 3;

    public async Task<LoanDto> ApplyAsync(LoanApplicationRequest r, CancellationToken ct)
    {
        var customer = await customers.GetCurrentAsync(ct);
        customer.EnsureActive();
        var account = await access.EnsureAccessibleAsync(r.DisbursementAccountId, ct);
        if (account.Kind is not (AccountKind.Checking or AccountKind.Savings) || account.Status == AccountStatus.Closed)
            throw new DomainException(ErrorCodes.AccountNotActive, "Loans are disbursed to an open checking or savings account.");
        var open = await db.Loans.CountAsync(l => l.CustomerId == customer.Id && (l.Status == LoanStatus.Pending || l.Status == LoanStatus.Active), ct);
        if (open >= MaxOpenLoansPerCustomer)
            throw new DomainException(ErrorCodes.ValidationFailed, $"At most {MaxOpenLoansPerCustomer} pending or active loans are allowed.");

        var loan = Loan.Apply(customer.Id, account.Id, r.Amount, account.Currency, r.TermMonths, r.Purpose, clock.GetUtcNow());
        db.Loans.Add(loan);
        audit.Record("loan.applied", "Loan", loan.Id, new { loan.Principal, loan.TermMonths });
        notifier.Notify(user.UserId, customer.Email, NotificationCategory.Loan, "Loan application received",
            $"We received your application for {loan.Principal:N2} {loan.Currency} over {loan.TermMonths} months.");
        notifier.AlertStaff("Loan application pending", $"{customer.FullName} applied for {loan.Principal:N2} {loan.Currency}.");
        await db.SaveChangesAsync(ct);
        return await GetAsync(loan.Id, ct);
    }

    /// <summary>Indicative schedule without applying (rate is a fixed simulated quote rate).</summary>
    public static LoanQuoteDto Quote(decimal amount, int termMonths, decimal annualRatePercent, DateOnly today)
    {
        var schedule = Amortization.Schedule(amount, annualRatePercent, termMonths, today.AddMonths(1));
        return new LoanQuoteDto(amount, termMonths, annualRatePercent, schedule[0].Total, schedule.Sum(s => s.Interest),
            schedule.Select(s => new InstallmentDto(s.Number, s.DueDate, s.Principal, s.Interest, s.Total, InstallmentStatus.Due, null, null)).ToList());
    }

    public async Task<IReadOnlyList<LoanDto>> ListMineAsync(CancellationToken ct)
    {
        var customerId = await access.CurrentCustomerIdAsync(ct) ?? throw new NotFoundException("Customer profile");
        var ids = await db.Loans.AsNoTracking().Where(l => l.CustomerId == customerId).OrderByDescending(l => l.CreatedAt).Select(l => l.Id).ToListAsync(ct);
        var result = new List<LoanDto>();
        foreach (var id in ids) result.Add(await GetAsync(id, ct));
        return result;
    }

    public async Task<PagedResult<LoanDto>> SearchAsync(LoanSearch search, CancellationToken ct)
    {
        var q = db.Loans.AsNoTracking();
        if (search.Status is { } s) q = q.Where(l => l.Status == s);
        var page = await q.OrderByDescending(l => l.CreatedAt).Select(l => l.Id).ToPagedAsync(search, ct);
        var items = new List<LoanDto>();
        foreach (var id in page.Items) items.Add(await GetAsync(id, ct, includeSchedule: false));
        return new PagedResult<LoanDto>(items, page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<LoanDto> GetAsync(Guid id, CancellationToken ct, bool includeSchedule = true)
    {
        var loan = await db.Loans.AsNoTracking().Include(l => l.Installments).SingleOrDefaultAsync(l => l.Id == id, ct)
                   ?? throw new NotFoundException("Loan");
        if (!access.IsStaff && loan.CustomerId != await access.CurrentCustomerIdAsync(ct)) throw new NotFoundException("Loan");
        var customerName = await db.Customers.AsNoTracking().Where(c => c.Id == loan.CustomerId).Select(c => c.FirstName + " " + c.LastName).SingleOrDefaultAsync(ct);
        var accountNumber = await db.Accounts.AsNoTracking().Where(a => a.Id == loan.DisbursementAccountId).Select(a => a.AccountNumber).SingleOrDefaultAsync(ct);
        var txnIds = loan.Installments.Where(i => i.LedgerTransactionId != null).Select(i => i.LedgerTransactionId!.Value).ToList();
        var refs = await db.LedgerTransactions.AsNoTracking().Where(t => txnIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Reference, ct);
        var installments = includeSchedule
            ? loan.Installments.OrderBy(i => i.Number).Select(i => new InstallmentDto(i.Number, i.DueDate, i.Principal, i.Interest, i.Total, i.Status,
                i.PaidAt, i.LedgerTransactionId is { } t ? refs[t] : null)).ToList()
            : [];
        return new LoanDto(loan.Id, loan.CustomerId, customerName, loan.Principal, loan.Currency, loan.TermMonths, loan.Purpose, loan.Status,
            loan.AnnualRatePercent, loan.OutstandingPrincipal, loan.Installments.OrderBy(i => i.Number).FirstOrDefault()?.Total,
            loan.DisbursementAccountId, accountNumber, loan.RejectionReason, loan.DecidedAt, loan.CreatedAt, installments);
    }

    /// <summary>
    /// Approves and disburses atomically: the loan update, the disbursement journal (debit loans receivable, credit customer)
    /// and the audit record commit together. The loan's row version prevents a double approval.
    /// </summary>
    public async Task<LoanDto> ApproveAsync(Guid id, ApproveLoanRequest r, CancellationToken ct)
    {
        var loan = await db.Loans.Include(l => l.Installments).SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Loan");
        if (loan.Status != LoanStatus.Pending) throw new DomainException(ErrorCodes.LoanNotPending, $"Loan is already {loan.Status}.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receivableId = await ledger.SystemAccountIdAsync(SystemAccounts.LoansReceivable, loan.Currency, ct);
        var locked = await db.LockAccountsAsync([receivableId, loan.DisbursementAccountId], ct);
        var now = clock.GetUtcNow();
        var txn = LedgerTransaction.Post(TransactionType.LoanDisbursement, loan.Currency,
            [new(locked[receivableId], EntryDirection.Debit, loan.Principal), new(locked[loan.DisbursementAccountId], EntryDirection.Credit, loan.Principal)],
            $"Loan disbursement {loan.Id.ToString()[..8]}", user.UserId, now);
        loan.Approve(r.AnnualRatePercent, user.UserId, txn.Id, now);
        await ledger.RecordPostingAsync(txn, locked.Values, ct);
        audit.Record("loan.approved", "Loan", loan.Id, new { r.AnnualRatePercent, txn.Reference });
        await NotifyOwnerAsync(loan, "Loan approved",
            $"Your loan of {loan.Principal:N2} {loan.Currency} was approved at {r.AnnualRatePercent}% p.a. and disbursed. Reference {txn.Reference}.", ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<LoanDto> RejectAsync(Guid id, RejectLoanRequest r, CancellationToken ct)
    {
        var loan = await db.Loans.SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Loan");
        loan.Reject(r.Reason, user.UserId, clock.GetUtcNow());
        audit.Record("loan.rejected", "Loan", loan.Id, new { r.Reason });
        await NotifyOwnerAsync(loan, "Loan application declined", $"Your loan application was declined: {r.Reason.Trim()}", ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Pays the next due installment: debit the customer, credit loans receivable (principal) and interest income (interest).</summary>
    public async Task<TransactionReceiptDto> RepayAsync(Guid id, RepayLoanRequest r, string idempotencyKey, CancellationToken ct)
    {
        var view = await GetAsync(id, ct, includeSchedule: false); // access check
        var fromId = r.FromAccountId ?? view.DisbursementAccountId;
        var from = await access.EnsureAccessibleAsync(fromId, ct);
        if (from.Kind is not (AccountKind.Checking or AccountKind.Savings))
            throw new DomainException(ErrorCodes.ValidationFailed, "Repayments are made from a checking or savings account.");

        return await ledger.RunIdempotentAsync(idempotencyKey, ("loan-repayment", id, fromId), async requestHash =>
        {
            var receivableId = await ledger.SystemAccountIdAsync(SystemAccounts.LoansReceivable, view.Currency, ct);
            var incomeId = await ledger.SystemAccountIdAsync(SystemAccounts.InterestIncome, view.Currency, ct);
            var locked = await db.LockAccountsAsync([fromId, receivableId, incomeId], ct);
            var loan = await db.Loans.Include(l => l.Installments).SingleAsync(l => l.Id == id, ct);
            var installment = loan.NextDueInstallment();
            var now = clock.GetUtcNow();

            List<PostingLeg> legs = [new(locked[fromId], EntryDirection.Debit, installment.Total),
                                     new(locked[receivableId], EntryDirection.Credit, installment.Principal)];
            if (installment.Interest > 0) legs.Add(new(locked[incomeId], EntryDirection.Credit, installment.Interest));
            var txn = LedgerTransaction.Post(TransactionType.LoanRepayment, loan.Currency, legs,
                $"Loan repayment {installment.Number}/{loan.TermMonths}", user.UserId, now, idempotencyKey, requestHash);
            loan.RecordRepayment(installment, txn.Id, now);
            audit.Record("loan.repayment", "Loan", loan.Id, new { installment.Number, installment.Principal, installment.Interest, txn.Reference });
            if (loan.Status == LoanStatus.PaidOff) await NotifyOwnerAsync(loan, "Loan paid off", "Congratulations, your loan is fully repaid.", ct);
            return txn;
        }, ct);
    }

    private async Task NotifyOwnerAsync(Loan loan, string title, string body, CancellationToken ct)
    {
        var owner = await db.Customers.AsNoTracking().Where(c => c.Id == loan.CustomerId).Select(c => new { c.UserId, c.Email }).SingleAsync(ct);
        notifier.Notify(owner.UserId, owner.Email, NotificationCategory.Loan, title, body);
    }
}

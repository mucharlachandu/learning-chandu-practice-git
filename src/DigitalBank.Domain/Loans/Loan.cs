using DigitalBank.Domain.Common;

namespace DigitalBank.Domain.Loans;

public enum LoanStatus { Pending, Active, Rejected, PaidOff }

public enum InstallmentStatus { Due, Paid }

public sealed class Loan
{
    public const decimal MinPrincipal = 500m;
    public const decimal MaxPrincipal = 100_000m;

    private readonly List<LoanInstallment> _installments = [];

    private Loan() { } // EF Core

    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid DisbursementAccountId { get; private set; }
    public decimal Principal { get; private set; }
    public string Currency { get; private set; } = null!;
    public int TermMonths { get; private set; }
    public string Purpose { get; private set; } = null!;
    public LoanStatus Status { get; private set; }
    public decimal? AnnualRatePercent { get; private set; }
    public decimal OutstandingPrincipal { get; private set; }
    public Guid? DecidedByUserId { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? RejectionReason { get; private set; }
    public Guid? DisbursementTransactionId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<LoanInstallment> Installments => _installments;

    public static Loan Apply(Guid customerId, Guid disbursementAccountId, decimal principal, string currency, int termMonths,
        string purpose, DateTimeOffset now)
    {
        if (principal < MinPrincipal || principal > MaxPrincipal || decimal.Round(principal, 2) != principal)
            throw new DomainException(ErrorCodes.InvalidLoanTerms, $"Loan amount must be between {MinPrincipal:N2} and {MaxPrincipal:N2}.");
        if (termMonths is < 3 or > 84)
            throw new DomainException(ErrorCodes.InvalidLoanTerms, "Term must be between 3 and 84 months.");
        if (string.IsNullOrWhiteSpace(purpose) || purpose.Length > 200)
            throw new DomainException(ErrorCodes.ValidationFailed, "Purpose is required (max 200 characters).");
        return new Loan
        {
            Id = Guid.CreateVersion7(),
            CustomerId = customerId,
            DisbursementAccountId = disbursementAccountId,
            Principal = principal,
            Currency = currency,
            TermMonths = termMonths,
            Purpose = purpose.Trim(),
            Status = LoanStatus.Pending,
            CreatedAt = now,
        };
    }

    /// <summary>Approves the loan, builds the repayment schedule and records the disbursement transaction.</summary>
    public void Approve(decimal annualRatePercent, Guid decidedBy, Guid disbursementTransactionId, DateTimeOffset now)
    {
        EnsurePending();
        var firstDue = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(1);
        foreach (var s in Amortization.Schedule(Principal, annualRatePercent, TermMonths, firstDue))
            _installments.Add(new LoanInstallment(Id, s.Number, s.DueDate, s.Principal, s.Interest));
        AnnualRatePercent = annualRatePercent;
        OutstandingPrincipal = Principal;
        Status = LoanStatus.Active;
        DecidedByUserId = decidedBy;
        DecidedAt = now;
        DisbursementTransactionId = disbursementTransactionId;
    }

    public void Reject(string reason, Guid decidedBy, DateTimeOffset now)
    {
        EnsurePending();
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException(ErrorCodes.ValidationFailed, "A rejection reason is required.");
        Status = LoanStatus.Rejected;
        RejectionReason = reason.Trim();
        DecidedByUserId = decidedBy;
        DecidedAt = now;
    }

    public LoanInstallment NextDueInstallment()
    {
        if (Status != LoanStatus.Active)
            throw new DomainException(ErrorCodes.LoanNotActive, $"Loan is {Status}.");
        return _installments.OrderBy(i => i.Number).First(i => i.Status == InstallmentStatus.Due);
    }

    public void RecordRepayment(LoanInstallment installment, Guid ledgerTransactionId, DateTimeOffset now)
    {
        installment.MarkPaid(ledgerTransactionId, now);
        OutstandingPrincipal -= installment.Principal;
        if (_installments.All(i => i.Status == InstallmentStatus.Paid)) Status = LoanStatus.PaidOff;
    }

    private void EnsurePending()
    {
        if (Status != LoanStatus.Pending)
            throw new DomainException(ErrorCodes.LoanNotPending, $"Loan is already {Status}.");
    }
}

public sealed class LoanInstallment
{
    private LoanInstallment() { }

    internal LoanInstallment(Guid loanId, int number, DateOnly dueDate, decimal principal, decimal interest)
    {
        LoanId = loanId;
        Number = number;
        DueDate = dueDate;
        Principal = principal;
        Interest = interest;
        Status = InstallmentStatus.Due;
    }

    public Guid LoanId { get; private set; }
    public int Number { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal Principal { get; private set; }
    public decimal Interest { get; private set; }
    public decimal Total => Principal + Interest;
    public InstallmentStatus Status { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public Guid? LedgerTransactionId { get; private set; }

    internal void MarkPaid(Guid ledgerTransactionId, DateTimeOffset now)
    {
        if (Status == InstallmentStatus.Paid)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, "Installment already paid.");
        Status = InstallmentStatus.Paid;
        PaidAt = now;
        LedgerTransactionId = ledgerTransactionId;
    }
}

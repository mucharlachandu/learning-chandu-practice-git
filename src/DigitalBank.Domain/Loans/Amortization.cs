using DigitalBank.Domain.Common;

namespace DigitalBank.Domain.Loans;

public sealed record ScheduledInstallment(int Number, DateOnly DueDate, decimal Principal, decimal Interest)
{
    public decimal Total => Principal + Interest;
}

/// <summary>
/// Fixed-payment (annuity) amortization computed entirely in decimal.
/// Payment = P·r / (1 − (1+r)^−n) with r = annual rate / 12. Each month's interest is rounded half away from zero
/// to cents. The final installment absorbs rounding so the principal parts sum exactly to the loan amount.
/// </summary>
public static class Amortization
{
    public static IReadOnlyList<ScheduledInstallment> Schedule(decimal principal, decimal annualRatePercent, int termMonths, DateOnly firstDueDate)
    {
        if (principal <= 0 || decimal.Round(principal, 2) != principal)
            throw new DomainException(ErrorCodes.InvalidLoanTerms, "Principal must be positive with at most 2 decimals.");
        if (termMonths is < 1 or > 360)
            throw new DomainException(ErrorCodes.InvalidLoanTerms, "Term must be between 1 and 360 months.");
        if (annualRatePercent is < 0 or > 100)
            throw new DomainException(ErrorCodes.InvalidLoanTerms, "Annual rate must be between 0 and 100 percent.");

        var monthlyRate = annualRatePercent / 100m / 12m;
        var payment = MonthlyPayment(principal, monthlyRate, termMonths);

        var schedule = new List<ScheduledInstallment>(termMonths);
        var remaining = principal;
        for (var n = 1; n <= termMonths; n++)
        {
            var interest = Round(remaining * monthlyRate);
            var principalPart = n == termMonths ? remaining : Math.Min(payment - interest, remaining);
            schedule.Add(new ScheduledInstallment(n, firstDueDate.AddMonths(n - 1), principalPart, interest));
            remaining -= principalPart;
        }
        return schedule;
    }

    public static decimal MonthlyPayment(decimal principal, decimal monthlyRate, int termMonths)
    {
        if (monthlyRate == 0m) return Round(principal / termMonths);
        var growth = 1m;
        for (var i = 0; i < termMonths; i++) growth *= 1m + monthlyRate; // (1+r)^n without floating point
        return Round(principal * monthlyRate * growth / (growth - 1m));
    }

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}

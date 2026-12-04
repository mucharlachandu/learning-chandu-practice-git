using DigitalBank.Domain.Cards;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Loans;

namespace DigitalBank.UnitTests.Domain;

public class AmortizationTests
{
    private static readonly DateOnly First = new(2027, 1, 3);

    [Fact]
    public void Known_annuity_payment_matches_reference_value()
    {
        // 10,000 at 12% for 12 months: standard annuity payment is 888.49
        Assert.Equal(888.49m, Amortization.MonthlyPayment(10_000m, 0.01m, 12));
    }

    [Theory]
    [InlineData(10_000, 12, 12)]
    [InlineData(500, 7.25, 3)]
    [InlineData(99_999.99, 19.99, 84)]
    [InlineData(1_000, 0, 7)]
    public void Principal_parts_sum_exactly_to_principal(decimal principal, decimal rate, int months)
    {
        var schedule = Amortization.Schedule(principal, rate, months, First);
        Assert.Equal(months, schedule.Count);
        Assert.Equal(principal, schedule.Sum(s => s.Principal));
        Assert.All(schedule, s => { Assert.True(s.Principal > 0); Assert.True(s.Interest >= 0); Assert.Equal(decimal.Round(s.Interest, 2), s.Interest); });
        Assert.Equal(First.AddMonths(months - 1), schedule[^1].DueDate);
    }

    [Fact]
    public void Zero_rate_has_no_interest()
    {
        var schedule = Amortization.Schedule(1_000m, 0m, 3, First);
        Assert.All(schedule, s => Assert.Equal(0m, s.Interest));
        Assert.Equal([333.33m, 333.33m, 333.34m], schedule.Select(s => s.Principal));
    }

    [Theory]
    [InlineData(0, 5, 12)]
    [InlineData(1000, -1, 12)]
    [InlineData(1000, 5, 0)]
    public void Invalid_terms_are_rejected(decimal principal, decimal rate, int months) =>
        Assert.Equal(ErrorCodes.InvalidLoanTerms, Assert.Throws<DomainException>(() => Amortization.Schedule(principal, rate, months, First)).Code);
}

public class LoanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Approve_builds_schedule_and_repayments_pay_off_loan()
    {
        var loan = Loan.Apply(Guid.NewGuid(), Guid.NewGuid(), 1_200m, "USD", 3, "Laptop", Now);
        loan.Approve(6m, Guid.NewGuid(), Guid.NewGuid(), Now);
        Assert.Equal(LoanStatus.Active, loan.Status);
        Assert.Equal(3, loan.Installments.Count);

        for (var i = 1; i <= 3; i++)
        {
            var next = loan.NextDueInstallment();
            Assert.Equal(i, next.Number);
            loan.RecordRepayment(next, Guid.NewGuid(), Now);
        }
        Assert.Equal(LoanStatus.PaidOff, loan.Status);
        Assert.Equal(0m, loan.OutstandingPrincipal);
        Assert.Equal(ErrorCodes.LoanNotActive, Assert.Throws<DomainException>(() => loan.NextDueInstallment()).Code);
    }

    [Fact]
    public void Decided_loan_cannot_be_decided_again()
    {
        var loan = Loan.Apply(Guid.NewGuid(), Guid.NewGuid(), 1_000m, "USD", 12, "Car repair", Now);
        loan.Reject("Insufficient income", Guid.NewGuid(), Now);
        Assert.Equal(ErrorCodes.LoanNotPending, Assert.Throws<DomainException>(() => loan.Approve(5, Guid.NewGuid(), Guid.NewGuid(), Now)).Code);
    }

    [Theory]
    [InlineData(499.99, 12)]
    [InlineData(100_000.01, 12)]
    [InlineData(1000, 2)]
    [InlineData(1000, 85)]
    public void Application_limits_are_enforced(decimal amount, int term) =>
        Assert.Equal(ErrorCodes.InvalidLoanTerms, Assert.Throws<DomainException>(() =>
            Loan.Apply(Guid.NewGuid(), Guid.NewGuid(), amount, "USD", term, "x", Now)).Code);
}

public class CardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Issued_card_stores_only_last4_and_full_number_is_luhn_valid()
    {
        var (card, number) = Card.Issue(Guid.NewGuid(), Guid.NewGuid(), CardType.Debit, "Priya Shah", 1_000m, Now);
        Assert.True(Luhn.IsValid(number));
        Assert.StartsWith("400000", number);
        Assert.Equal(number[^4..], card.Last4);
        Assert.Equal("PRIYA SHAH", card.CardholderName);
        Assert.Equal(2030, card.ExpiryYear);
    }

    [Fact]
    public void Authorization_checks_status_limit_and_expiry()
    {
        var (card, _) = Card.Issue(Guid.NewGuid(), Guid.NewGuid(), CardType.Debit, "A B", 100m, Now);
        Assert.Null(card.CheckAuthorization(60m, 40m, Now));
        Assert.Equal(ErrorCodes.DailyLimitExceeded, card.CheckAuthorization(60.01m, 40m, Now));
        card.Freeze();
        Assert.Equal(ErrorCodes.CardNotActive, card.CheckAuthorization(1m, 0m, Now));
        card.Unfreeze();
        Assert.Equal(ErrorCodes.CardExpired, card.CheckAuthorization(1m, 0m, Now.AddYears(5)));
        card.Cancel();
        Assert.Throws<DomainException>(card.Unfreeze);
    }
}

public class CustomerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
    private static readonly Address Addr = new("1 Main St", null, "Springfield", "IL", "62701", "US");

    private static Customer WithAddress()
    {
        var c = Customer.Register(Guid.NewGuid(), " Priya ", "Shah", "PRIYA@Example.com", Now);
        c.UpdateContact("Priya", "Shah", null, Addr, Now);
        return c;
    }

    [Fact]
    public void Registration_normalizes_and_starts_pending()
    {
        var c = Customer.Register(Guid.NewGuid(), " Priya ", "Shah", "PRIYA@Example.com", Now);
        Assert.Equal("Priya", c.FirstName);
        Assert.Equal("priya@example.com", c.Email);
        Assert.Equal(CustomerStatus.PendingVerification, c.Status);
        Assert.Equal(ErrorCodes.CustomerNotActive, Assert.Throws<DomainException>(c.EnsureActive).Code);
    }

    [Fact]
    public void Successful_kyc_activates_and_keeps_only_last4()
    {
        var c = WithAddress();
        var outcome = c.SubmitIdentityVerification(new DateOnly(1995, 5, 1), "123-45-6789", Now);
        Assert.True(outcome.Verified);
        Assert.Equal(CustomerStatus.Active, c.Status);
        Assert.Equal("6789", c.GovernmentIdLast4);
    }

    [Theory]
    [InlineData("2010-01-01", "123456789", "18")]
    [InlineData("1990-01-01", "123450000", "matched")]
    public void Failed_kyc_is_rejected_with_reason(string dob, string id, string reasonFragment)
    {
        var c = WithAddress();
        var outcome = c.SubmitIdentityVerification(DateOnly.Parse(dob), id, Now);
        Assert.False(outcome.Verified);
        Assert.Contains(reasonFragment, outcome.Reason);
        Assert.Equal(CustomerStatus.PendingVerification, c.Status);
    }

    [Fact]
    public void Age_boundary_exactly_18_today_is_accepted()
    {
        var c = WithAddress();
        Assert.True(c.SubmitIdentityVerification(new DateOnly(2008, 12, 3), "987654321", Now).Verified);
    }

    [Fact]
    public void Status_transitions_follow_lifecycle()
    {
        var c = WithAddress();
        c.SubmitIdentityVerification(new DateOnly(1990, 1, 1), "111222333", Now);
        c.ChangeStatus(CustomerStatus.Suspended, Now);
        c.ChangeStatus(CustomerStatus.Active, Now);
        c.ChangeStatus(CustomerStatus.Closed, Now);
        Assert.Throws<DomainException>(() => c.ChangeStatus(CustomerStatus.Active, Now));
    }
}

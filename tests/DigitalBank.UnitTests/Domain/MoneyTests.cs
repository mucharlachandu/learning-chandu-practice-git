using DigitalBank.Domain.Common;

namespace DigitalBank.UnitTests.Domain;

public class MoneyTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.001")]
    [InlineData("1000000.01")]
    public void FromUserInput_rejects_invalid_amounts(string amount) =>
        Assert.Equal(ErrorCodes.InvalidAmount,
            Assert.Throws<DomainException>(() => Money.FromUserInput(decimal.Parse(amount), "USD")).Code);

    [Fact]
    public void FromUserInput_accepts_cent_precision_and_maximum()
    {
        Assert.Equal(0.01m, Money.FromUserInput(0.01m, "USD").Amount);
        Assert.Equal(1_000_000m, Money.FromUserInput(1_000_000m, "USD").Amount);
    }

    [Fact]
    public void Unsupported_currency_is_rejected() =>
        Assert.Equal(ErrorCodes.UnsupportedCurrency, Assert.Throws<DomainException>(() => new Money(1, "XYZ")).Code);

    [Fact]
    public void Arithmetic_across_currencies_is_rejected() =>
        Assert.Equal(ErrorCodes.CurrencyMismatch,
            Assert.Throws<DomainException>(() => new Money(1, "USD") + new Money(1, "EUR")).Code);

    [Fact]
    public void Decimal_arithmetic_is_exact()
    {
        var total = Money.Zero("USD");
        for (var i = 0; i < 10; i++) total += new Money(0.10m, "USD");
        Assert.Equal(1.00m, total.Amount); // would be 0.9999999999999999 with double
    }

    [Theory]
    [InlineData("2.345", "2.35")]
    [InlineData("-2.345", "-2.35")]
    [InlineData("2.344", "2.34")]
    public void Rounding_is_half_away_from_zero(string input, string expected) =>
        Assert.Equal(decimal.Parse(expected), new Money(decimal.Parse(input), "USD").RoundToMinorUnits().Amount);
}

public class LuhnTests
{
    [Theory]
    [InlineData("79927398713", true)]
    [InlineData("79927398710", false)]
    [InlineData("4111111111111111", true)]
    public void Validates_known_numbers(string number, bool valid) => Assert.Equal(valid, Luhn.IsValid(number));

    [Fact]
    public void Generated_numbers_are_valid_and_have_requested_shape()
    {
        for (var i = 0; i < 200; i++)
        {
            var n = Luhn.Generate("10", 12);
            Assert.Equal(12, n.Length);
            Assert.StartsWith("10", n);
            Assert.True(Luhn.IsValid(n));
        }
    }
}

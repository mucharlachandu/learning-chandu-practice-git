namespace DigitalBank.Domain.Common;

/// <summary>
/// An immutable amount in a specific currency. Arithmetic across currencies is rejected.
/// Amounts are <see cref="decimal"/> — never floating point.
/// </summary>
public readonly record struct Money
{
    /// <summary>Upper bound for any single customer-initiated amount (keeps values well inside JSON/JS number precision).</summary>
    public const decimal MaxTransactionAmount = 1_000_000m;

    public decimal Amount { get; }
    public string Currency { get; }

    public Money(decimal amount, string currency)
    {
        if (!Common.Currency.IsSupported(currency))
            throw new DomainException(ErrorCodes.UnsupportedCurrency, $"Currency '{currency}' is not supported.");
        Amount = amount;
        Currency = currency;
    }

    public static Money Zero(string currency) => new(0m, currency);

    /// <summary>
    /// Validates an amount supplied by a user: strictly positive, at most <see cref="MaxTransactionAmount"/>,
    /// and no more decimal places than the currency's minor units.
    /// </summary>
    public static Money FromUserInput(decimal amount, string currency)
    {
        var money = new Money(amount, currency);
        if (amount <= 0m)
            throw new DomainException(ErrorCodes.InvalidAmount, "Amount must be greater than zero.");
        if (amount > MaxTransactionAmount)
            throw new DomainException(ErrorCodes.InvalidAmount, $"Amount must not exceed {MaxTransactionAmount:N2}.");
        if (decimal.Round(amount, Common.Currency.MinorUnitsOf(currency)) != amount)
            throw new DomainException(ErrorCodes.InvalidAmount,
                $"Amount has more than {Common.Currency.MinorUnitsOf(currency)} decimal places.");
        return money;
    }

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount + other.Amount, Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount - other.Amount, Currency);
    }

    /// <summary>Rounds to the currency's minor units using commercial rounding (half away from zero).</summary>
    public Money RoundToMinorUnits() =>
        new(decimal.Round(Amount, Common.Currency.MinorUnitsOf(Currency), MidpointRounding.AwayFromZero), Currency);

    public static Money operator +(Money a, Money b) => a.Add(b);
    public static Money operator -(Money a, Money b) => a.Subtract(b);

    private void EnsureSameCurrency(Money other)
    {
        if (!string.Equals(Currency, other.Currency, StringComparison.Ordinal))
            throw new DomainException(ErrorCodes.CurrencyMismatch,
                $"Cannot combine {Currency} with {other.Currency}.");
    }

    public override string ToString() => $"{Amount:0.00##} {Currency}";
}

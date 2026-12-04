using DigitalBank.Domain.Common;

namespace DigitalBank.Domain.Cards;

public enum CardType { Debit, Credit }

public enum CardStatus { Active, Frozen, Cancelled }

/// <summary>
/// A simulated payment card. The full card number is shown once at issuance and never stored;
/// only the last four digits are persisted. No CVV is stored.
/// </summary>
public sealed class Card
{
    private const string SimulatedBin = "400000"; // reserved test range, never a real issuer
    public const decimal MaxDailyLimit = 10_000m;

    private Card() { } // EF Core

    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid AccountId { get; private set; }
    public CardType Type { get; private set; }
    public string Last4 { get; private set; } = null!;
    public string CardholderName { get; private set; } = null!;
    public int ExpiryMonth { get; private set; }
    public int ExpiryYear { get; private set; }
    public CardStatus Status { get; private set; }
    public decimal DailyLimit { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public string MaskedNumber => $"**** **** **** {Last4}";

    /// <returns>The card and its full (simulated) number, which the caller shows once and then discards.</returns>
    public static (Card Card, string FullNumber) Issue(Guid customerId, Guid accountId, CardType type, string cardholderName,
        decimal dailyLimit, DateTimeOffset now)
    {
        ValidateLimit(dailyLimit);
        var number = Luhn.Generate(SimulatedBin, 16);
        var expiry = now.UtcDateTime.AddYears(4);
        var card = new Card
        {
            Id = Guid.CreateVersion7(),
            CustomerId = customerId,
            AccountId = accountId,
            Type = type,
            Last4 = number[^4..],
            CardholderName = cardholderName.Trim().ToUpperInvariant(),
            ExpiryMonth = expiry.Month,
            ExpiryYear = expiry.Year,
            Status = CardStatus.Active,
            DailyLimit = dailyLimit,
            CreatedAt = now,
        };
        return (card, number);
    }

    public void Freeze()
    {
        if (Status != CardStatus.Active)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, $"Cannot freeze a card that is {Status}.");
        Status = CardStatus.Frozen;
    }

    public void Unfreeze()
    {
        if (Status != CardStatus.Frozen)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, $"Cannot unfreeze a card that is {Status}.");
        Status = CardStatus.Active;
    }

    public void Cancel()
    {
        if (Status == CardStatus.Cancelled)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, "Card is already cancelled.");
        Status = CardStatus.Cancelled;
    }

    public void ChangeDailyLimit(decimal limit)
    {
        if (Status == CardStatus.Cancelled)
            throw new DomainException(ErrorCodes.CardNotActive, "Card is cancelled.");
        ValidateLimit(limit);
        DailyLimit = limit;
    }

    public bool IsExpired(DateTimeOffset now) =>
        new DateOnly(ExpiryYear, ExpiryMonth, 1).AddMonths(1) <= DateOnly.FromDateTime(now.UtcDateTime);

    /// <summary>Returns null when the purchase may proceed, otherwise the decline code.</summary>
    public string? CheckAuthorization(decimal amount, decimal spentToday, DateTimeOffset now)
    {
        if (Status != CardStatus.Active) return ErrorCodes.CardNotActive;
        if (IsExpired(now)) return ErrorCodes.CardExpired;
        if (spentToday + amount > DailyLimit) return ErrorCodes.DailyLimitExceeded;
        return null;
    }

    private static void ValidateLimit(decimal limit)
    {
        if (limit <= 0m || limit > MaxDailyLimit || decimal.Round(limit, 2) != limit)
            throw new DomainException(ErrorCodes.InvalidAmount, $"Daily limit must be between 0.01 and {MaxDailyLimit:N2}.");
    }
}

public enum AuthorizationOutcome { Approved, Declined }

/// <summary>A record of every simulated card purchase attempt, approved or declined.</summary>
public sealed class CardAuthorization
{
    private CardAuthorization() { }

    public Guid Id { get; private set; }
    public Guid CardId { get; private set; }
    public string Merchant { get; private set; } = null!;
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public AuthorizationOutcome Outcome { get; private set; }
    public string? DeclineReason { get; private set; }
    public Guid? LedgerTransactionId { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static CardAuthorization Create(Guid cardId, string merchant, decimal amount, string currency,
        string? declineReason, Guid? ledgerTransactionId, string? idempotencyKey, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        CardId = cardId,
        Merchant = merchant.Trim(),
        Amount = amount,
        Currency = currency,
        Outcome = declineReason is null ? AuthorizationOutcome.Approved : AuthorizationOutcome.Declined,
        DeclineReason = declineReason,
        LedgerTransactionId = ledgerTransactionId,
        IdempotencyKey = idempotencyKey,
        CreatedAt = now,
    };
}

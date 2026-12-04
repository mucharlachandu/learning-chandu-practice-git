using System.Security.Cryptography;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Common;

namespace DigitalBank.Domain.Ledger;

public enum EntryDirection { Debit, Credit }

public enum TransactionType { Deposit, Withdrawal, Transfer, Reversal, CardPurchase, LoanDisbursement, LoanRepayment }

/// <summary>One leg of a posting request.</summary>
public sealed record PostingLeg(Account Account, EntryDirection Direction, decimal Amount);

/// <summary>
/// An immutable, balanced journal transaction. Once created it is never modified; corrections are made
/// with a compensating reversal transaction.
/// </summary>
public sealed class LedgerTransaction
{
    private readonly List<LedgerEntry> _entries = [];

    private LedgerTransaction() { } // EF Core

    public Guid Id { get; private set; }
    public string Reference { get; private set; } = null!;
    public TransactionType Type { get; private set; }
    public string Description { get; private set; } = null!;
    public string Currency { get; private set; } = null!;

    /// <summary>Total of the debit side (equal to the credit side).</summary>
    public decimal Amount { get; private set; }
    public Guid InitiatedByUserId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    /// <summary>Hash of the original request, used to detect an idempotency key reused with a different payload.</summary>
    public string? RequestHash { get; private set; }
    public Guid? ReversalOfId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<LedgerEntry> Entries => _entries;

    /// <summary>
    /// Validates and posts a balanced transaction, applying each leg to its (already locked) account.
    /// Either every leg is applied or an exception is thrown before any balance changes.
    /// </summary>
    public static LedgerTransaction Post(
        TransactionType type,
        string currency,
        IReadOnlyList<PostingLeg> legs,
        string description,
        Guid initiatedBy,
        DateTimeOffset now,
        string? idempotencyKey = null,
        string? requestHash = null,
        Guid? reversalOfId = null)
    {
        Validate(currency, legs);
        var isCompensation = reversalOfId is not null;

        // Check every leg before mutating anything so a failure leaves no partial balance change.
        // Debits to the same account are aggregated so two legs cannot jointly overdraw it.
        foreach (var group in legs.GroupBy(l => l.Account))
        {
            var netDebit = group.Sum(l => l.Direction == EntryDirection.Debit ? l.Amount : -l.Amount);
            foreach (var leg in group)
                group.Key.EnsureCanPost(leg.Direction, Math.Max(netDebit, 0m), isCompensation);
        }

        var txn = new LedgerTransaction
        {
            Id = Guid.CreateVersion7(),
            Reference = GenerateReference(now),
            Type = type,
            Description = description.Trim(),
            Currency = currency,
            Amount = legs.Where(l => l.Direction == EntryDirection.Debit).Sum(l => l.Amount),
            InitiatedByUserId = initiatedBy,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            ReversalOfId = reversalOfId,
            CreatedAt = now,
        };

        var sequence = 1;
        foreach (var leg in legs)
        {
            var balanceAfter = leg.Account.ApplyEntry(leg.Direction, leg.Amount);
            txn._entries.Add(new LedgerEntry(txn.Id, sequence++, leg.Account.Id, leg.Direction, leg.Amount, currency, balanceAfter, now));
        }
        return txn;
    }

    /// <summary>Builds the legs of the compensating transaction: every entry mirrored (debit ⇄ credit).</summary>
    public IReadOnlyList<PostingLeg> BuildReversalLegs(IReadOnlyDictionary<Guid, Account> lockedAccounts)
    {
        if (Type == TransactionType.Reversal)
            throw new DomainException(ErrorCodes.NotReversible, "A reversal cannot itself be reversed.");
        return _entries
            .OrderBy(e => e.Sequence)
            .Select(e => new PostingLeg(
                lockedAccounts[e.AccountId],
                e.Direction == EntryDirection.Debit ? EntryDirection.Credit : EntryDirection.Debit,
                e.Amount))
            .ToList();
    }

    private static void Validate(string currency, IReadOnlyList<PostingLeg> legs)
    {
        var minorUnits = Common.Currency.MinorUnitsOf(currency);
        if (legs.Count < 2)
            throw new DomainException(ErrorCodes.UnbalancedTransaction, "A transaction needs at least two entries.");
        foreach (var leg in legs)
        {
            if (leg.Amount <= 0m || decimal.Round(leg.Amount, minorUnits) != leg.Amount)
                throw new DomainException(ErrorCodes.InvalidAmount, "Entry amounts must be positive and in minor units.");
            if (!string.Equals(leg.Account.Currency, currency, StringComparison.Ordinal))
                throw new DomainException(ErrorCodes.CurrencyMismatch,
                    $"Account {leg.Account.AccountNumber} is in {leg.Account.Currency}, transaction is in {currency}.");
        }
        var debits = legs.Where(l => l.Direction == EntryDirection.Debit).Sum(l => l.Amount);
        var credits = legs.Where(l => l.Direction == EntryDirection.Credit).Sum(l => l.Amount);
        if (debits != credits)
            throw new DomainException(ErrorCodes.UnbalancedTransaction, $"Debits ({debits}) must equal credits ({credits}).");
    }

    private const string ReferenceAlphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789"; // no ambiguous characters

    /// <summary>Human-readable unique reference, e.g. <c>TXN-261203-7K2M9QXR</c>. Uniqueness is enforced by the database.</summary>
    public static string GenerateReference(DateTimeOffset now)
    {
        Span<char> suffix = stackalloc char[8];
        for (var i = 0; i < suffix.Length; i++)
            suffix[i] = ReferenceAlphabet[RandomNumberGenerator.GetInt32(ReferenceAlphabet.Length)];
        return $"TXN-{now.UtcDateTime:yyMMdd}-{suffix}";
    }
}

/// <summary>An immutable ledger entry. <see cref="BalanceAfter"/> is the account's balance immediately after this entry.</summary>
public sealed class LedgerEntry
{
    private LedgerEntry() { } // EF Core

    internal LedgerEntry(Guid transactionId, int sequence, Guid accountId, EntryDirection direction, decimal amount,
        string currency, decimal balanceAfter, DateTimeOffset createdAt)
    {
        TransactionId = transactionId;
        Sequence = sequence;
        AccountId = accountId;
        Direction = direction;
        Amount = amount;
        Currency = currency;
        BalanceAfter = balanceAfter;
        CreatedAt = createdAt;
    }

    public long Id { get; private set; }
    public Guid TransactionId { get; private set; }
    public int Sequence { get; private set; }
    public Guid AccountId { get; private set; }
    public EntryDirection Direction { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = null!;
    public decimal BalanceAfter { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

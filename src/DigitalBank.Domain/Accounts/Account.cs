using DigitalBank.Domain.Common;
using DigitalBank.Domain.Ledger;

namespace DigitalBank.Domain.Accounts;

public enum AccountKind { Checking, Savings, CreditCard, Internal }

/// <summary>Active: all movements. Frozen: no debits (incoming credits still allowed). Closed: no movements.</summary>
public enum AccountStatus { Active, Frozen, Closed }

/// <summary>
/// A ledger account. Balances use the bank's perspective with a uniform sign convention:
/// credits add to <see cref="Balance"/> and debits subtract from it. Only <see cref="ApplyEntry"/> changes the balance,
/// and only the ledger calls it.
/// </summary>
public sealed class Account
{
    public const int AccountNumberLength = 12;
    private const string AccountNumberPrefix = "10";

    private Account() { } // EF Core

    public Guid Id { get; private set; }
    public string AccountNumber { get; private set; } = null!;
    public Guid? CustomerId { get; private set; }
    public AccountKind Kind { get; private set; }
    public string Currency { get; private set; } = null!;
    public AccountStatus Status { get; private set; }
    public decimal Balance { get; private set; }

    /// <summary>How far below zero the balance may go: 0 for checking/savings, the credit limit for credit-card accounts.</summary>
    public decimal OverdraftLimit { get; private set; }
    public string Name { get; private set; } = null!;

    /// <summary>Stable code for internal (general-ledger) accounts, e.g. <c>GL-CASH</c>.</summary>
    public string? SystemCode { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }

    public bool IsInternal => Kind == AccountKind.Internal;
    public decimal AvailableBalance => IsInternal ? decimal.MaxValue : Balance + OverdraftLimit;

    public static Account OpenCustomerAccount(Guid customerId, AccountKind kind, string currency, string? name, DateTimeOffset now)
    {
        if (kind is not (AccountKind.Checking or AccountKind.Savings))
            throw new DomainException(ErrorCodes.ValidationFailed, "Only checking and savings accounts can be opened directly.");
        Common.Currency.MinorUnitsOf(currency); // validates
        return new Account
        {
            Id = Guid.CreateVersion7(),
            AccountNumber = GenerateAccountNumber(),
            CustomerId = customerId,
            Kind = kind,
            Currency = currency,
            Status = AccountStatus.Active,
            Name = string.IsNullOrWhiteSpace(name) ? $"{kind} account" : name.Trim(),
            OpenedAt = now,
        };
    }

    public static Account OpenCreditCardAccount(Guid customerId, string currency, decimal creditLimit, DateTimeOffset now)
    {
        if (creditLimit <= 0 || creditLimit > 50_000m || decimal.Round(creditLimit, 2) != creditLimit)
            throw new DomainException(ErrorCodes.InvalidAmount, "Credit limit must be between 0.01 and 50,000.00.");
        return new Account
        {
            Id = Guid.CreateVersion7(),
            AccountNumber = GenerateAccountNumber(),
            CustomerId = customerId,
            Kind = AccountKind.CreditCard,
            Currency = currency,
            Status = AccountStatus.Active,
            OverdraftLimit = creditLimit,
            Name = "Credit card account",
            OpenedAt = now,
        };
    }

    public static Account CreateInternal(string systemCode, string name, string currency, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        AccountNumber = GenerateAccountNumber(),
        Kind = AccountKind.Internal,
        Currency = currency,
        Status = AccountStatus.Active,
        Name = name,
        SystemCode = systemCode,
        OpenedAt = now,
    };

    /// <summary>Generates a new 12-digit account number with a Luhn check digit. Uniqueness is enforced by the database.</summary>
    public static string GenerateAccountNumber() => Luhn.Generate(AccountNumberPrefix, AccountNumberLength);

    public void Freeze()
    {
        if (Status != AccountStatus.Active)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, $"Cannot freeze an account that is {Status}.");
        Status = AccountStatus.Frozen;
    }

    public void Unfreeze()
    {
        if (Status != AccountStatus.Frozen)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, $"Cannot unfreeze an account that is {Status}.");
        Status = AccountStatus.Active;
    }

    public void Close(DateTimeOffset now)
    {
        if (Status == AccountStatus.Closed)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, "Account is already closed.");
        if (IsInternal)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, "Internal accounts cannot be closed.");
        if (Balance != 0m)
            throw new DomainException(ErrorCodes.AccountHasBalance, "Only accounts with a zero balance can be closed.");
        Status = AccountStatus.Closed;
        ClosedAt = now;
    }

    /// <summary>Verifies the account may take part in a posting in the given direction.</summary>
    public void EnsureCanPost(EntryDirection direction, decimal amount, bool isCompensation)
    {
        if (Status == AccountStatus.Closed)
            throw new DomainException(ErrorCodes.AccountClosed, $"Account {AccountNumber} is closed.");
        // Compensating entries (reversals) are operational corrections and may touch frozen accounts.
        if (direction == EntryDirection.Debit && Status == AccountStatus.Frozen && !isCompensation)
            throw new DomainException(ErrorCodes.AccountNotActive, $"Account {AccountNumber} is frozen.");
        if (direction == EntryDirection.Debit && !IsInternal && amount > AvailableBalance)
            throw new DomainException(ErrorCodes.InsufficientFunds, $"Insufficient funds in account {AccountNumber}.");
    }

    /// <summary>Applies a posted entry to the cached balance. Called only by <see cref="LedgerTransaction"/>.</summary>
    internal decimal ApplyEntry(EntryDirection direction, decimal amount)
    {
        Balance += direction == EntryDirection.Credit ? amount : -amount;
        return Balance;
    }
}

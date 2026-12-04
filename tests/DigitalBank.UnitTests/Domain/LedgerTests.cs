using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Ledger;

namespace DigitalBank.UnitTests.Domain;

public class LedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();

    private static Account Customer(string currency = "USD") =>
        Account.OpenCustomerAccount(Guid.NewGuid(), AccountKind.Checking, currency, null, Now);

    private static Account Cash(string currency = "USD") => Account.CreateInternal(SystemAccounts.Cash, "Cash", currency, Now);

    private static LedgerTransaction Deposit(Account account, decimal amount, Account? cash = null) =>
        LedgerTransaction.Post(TransactionType.Deposit, account.Currency,
            [new(cash ?? Cash(account.Currency), EntryDirection.Debit, amount), new(account, EntryDirection.Credit, amount)],
            "deposit", User, Now);

    [Fact]
    public void Deposit_credits_customer_and_debits_cash_keeping_ledger_balanced()
    {
        var acc = Customer();
        var cash = Cash();
        var txn = Deposit(acc, 100m, cash);

        Assert.Equal(100m, acc.Balance);
        Assert.Equal(-100m, cash.Balance);
        Assert.Equal(0m, acc.Balance + cash.Balance);
        Assert.Equal(100m, txn.Amount);
        Assert.Equal(2, txn.Entries.Count);
        Assert.Equal(txn.Entries.Where(e => e.Direction == EntryDirection.Debit).Sum(e => e.Amount),
                     txn.Entries.Where(e => e.Direction == EntryDirection.Credit).Sum(e => e.Amount));
        Assert.Equal(100m, txn.Entries.Single(e => e.AccountId == acc.Id).BalanceAfter);
        Assert.Matches(@"^TXN-\d{6}-[A-Z0-9]{8}$", txn.Reference);
    }

    [Fact]
    public void Unbalanced_transaction_is_rejected_without_touching_balances()
    {
        var a = Customer(); var b = Customer();
        var ex = Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.Transfer, "USD",
            [new(a, EntryDirection.Debit, 10m), new(b, EntryDirection.Credit, 9.99m)], "x", User, Now));
        Assert.Equal(ErrorCodes.UnbalancedTransaction, ex.Code);
        Assert.Equal(0m, a.Balance);
        Assert.Equal(0m, b.Balance);
    }

    [Fact]
    public void Single_leg_transaction_is_rejected() =>
        Assert.Equal(ErrorCodes.UnbalancedTransaction, Assert.Throws<DomainException>(() =>
            LedgerTransaction.Post(TransactionType.Deposit, "USD", [new(Customer(), EntryDirection.Credit, 1m)], "x", User, Now)).Code);

    [Fact]
    public void Insufficient_funds_rejects_whole_transfer_atomically()
    {
        var from = Customer(); var to = Customer();
        Deposit(from, 50m);
        var ex = Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.Transfer, "USD",
            [new(from, EntryDirection.Debit, 50.01m), new(to, EntryDirection.Credit, 50.01m)], "x", User, Now));
        Assert.Equal(ErrorCodes.InsufficientFunds, ex.Code);
        Assert.Equal(50m, from.Balance);
        Assert.Equal(0m, to.Balance);
    }

    [Fact]
    public void Exact_balance_can_be_withdrawn_to_zero()
    {
        var acc = Customer();
        Deposit(acc, 25.50m);
        LedgerTransaction.Post(TransactionType.Withdrawal, "USD",
            [new(acc, EntryDirection.Debit, 25.50m), new(Cash(), EntryDirection.Credit, 25.50m)], "w", User, Now);
        Assert.Equal(0m, acc.Balance);
    }

    [Fact]
    public void Split_debits_to_same_account_cannot_jointly_overdraw()
    {
        var acc = Customer(); var other = Customer();
        Deposit(acc, 100m);
        Assert.Equal(ErrorCodes.InsufficientFunds, Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.Transfer, "USD",
            [new(acc, EntryDirection.Debit, 60m), new(acc, EntryDirection.Debit, 60m), new(other, EntryDirection.Credit, 120m)],
            "x", User, Now)).Code);
        Assert.Equal(100m, acc.Balance);
    }

    [Fact]
    public void Currency_mismatch_is_rejected()
    {
        var usd = Customer("USD"); var eur = Customer("EUR");
        Deposit(usd, 10m);
        Assert.Equal(ErrorCodes.CurrencyMismatch, Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.Transfer, "USD",
            [new(usd, EntryDirection.Debit, 5m), new(eur, EntryDirection.Credit, 5m)], "x", User, Now)).Code);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("1.005")]
    public void Invalid_entry_amounts_are_rejected(string amount)
    {
        var a = Customer(); var cash = Cash(); var value = decimal.Parse(amount);
        Assert.Equal(ErrorCodes.InvalidAmount, Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.Deposit, "USD",
            [new(cash, EntryDirection.Debit, value), new(a, EntryDirection.Credit, value)], "x", User, Now)).Code);
    }

    [Fact]
    public void Frozen_account_cannot_be_debited_but_can_receive_credits()
    {
        var acc = Customer();
        Deposit(acc, 100m);
        acc.Freeze();
        Assert.Equal(ErrorCodes.AccountNotActive, Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.Withdrawal, "USD",
            [new(acc, EntryDirection.Debit, 1m), new(Cash(), EntryDirection.Credit, 1m)], "w", User, Now)).Code);
        Deposit(acc, 5m);
        Assert.Equal(105m, acc.Balance);
    }

    [Fact]
    public void Closed_account_cannot_be_credited()
    {
        var acc = Customer();
        acc.Close(Now);
        Assert.Equal(ErrorCodes.AccountClosed, Assert.Throws<DomainException>(() => Deposit(acc, 1m)).Code);
    }

    [Fact]
    public void Reversal_mirrors_entries_and_restores_balances()
    {
        var from = Customer(); var to = Customer(); var cash = Cash();
        Deposit(from, 100m, cash);
        var transfer = LedgerTransaction.Post(TransactionType.Transfer, "USD",
            [new(from, EntryDirection.Debit, 40m), new(to, EntryDirection.Credit, 40m)], "t", User, Now);

        var accounts = new Dictionary<Guid, Account> { [from.Id] = from, [to.Id] = to };
        var reversal = LedgerTransaction.Post(TransactionType.Reversal, "USD", transfer.BuildReversalLegs(accounts),
            "reversal", User, Now, reversalOfId: transfer.Id);

        Assert.Equal(100m, from.Balance);
        Assert.Equal(0m, to.Balance);
        Assert.Equal(transfer.Id, reversal.ReversalOfId);
        Assert.All(reversal.Entries, e => Assert.Equal(
            transfer.Entries.Single(o => o.AccountId == e.AccountId).Direction == EntryDirection.Debit ? EntryDirection.Credit : EntryDirection.Debit,
            e.Direction));
    }

    [Fact]
    public void Reversal_of_reversal_is_rejected()
    {
        var acc = Customer(); var cash = Cash();
        var dep = Deposit(acc, 10m, cash);
        var map = new Dictionary<Guid, Account> { [acc.Id] = acc, [cash.Id] = cash };
        var rev = LedgerTransaction.Post(TransactionType.Reversal, "USD", dep.BuildReversalLegs(map), "r", User, Now, reversalOfId: dep.Id);
        Assert.Equal(ErrorCodes.NotReversible, Assert.Throws<DomainException>(() => rev.BuildReversalLegs(map)).Code);
    }

    [Fact]
    public void Credit_card_account_can_go_negative_up_to_its_limit_only()
    {
        var card = Account.OpenCreditCardAccount(Guid.NewGuid(), "USD", 500m, Now);
        var settlement = Account.CreateInternal(SystemAccounts.CardSettlement, "s", "USD", Now);
        LedgerTransaction.Post(TransactionType.CardPurchase, "USD",
            [new(card, EntryDirection.Debit, 500m), new(settlement, EntryDirection.Credit, 500m)], "p", User, Now);
        Assert.Equal(-500m, card.Balance);
        Assert.Equal(ErrorCodes.InsufficientFunds, Assert.Throws<DomainException>(() => LedgerTransaction.Post(TransactionType.CardPurchase, "USD",
            [new(card, EntryDirection.Debit, 0.01m), new(settlement, EntryDirection.Credit, 0.01m)], "p", User, Now)).Code);
    }
}

public class AccountTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void New_account_has_valid_luhn_number_and_zero_balance()
    {
        var acc = Account.OpenCustomerAccount(Guid.NewGuid(), AccountKind.Savings, "USD", " My savings ", Now);
        Assert.True(Luhn.IsValid(acc.AccountNumber));
        Assert.Equal(12, acc.AccountNumber.Length);
        Assert.Equal(0m, acc.Balance);
        Assert.Equal("My savings", acc.Name);
        Assert.Equal(AccountStatus.Active, acc.Status);
    }

    [Fact]
    public void Status_transitions_are_enforced()
    {
        var acc = Account.OpenCustomerAccount(Guid.NewGuid(), AccountKind.Checking, "USD", null, Now);
        Assert.Throws<DomainException>(acc.Unfreeze);
        acc.Freeze();
        Assert.Throws<DomainException>(acc.Freeze);
        acc.Unfreeze();
        acc.Close(Now);
        Assert.Equal(AccountStatus.Closed, acc.Status);
        Assert.Throws<DomainException>(acc.Freeze);
        Assert.Throws<DomainException>(() => acc.Close(Now));
    }

    [Fact]
    public void Account_with_balance_cannot_be_closed()
    {
        var acc = Account.OpenCustomerAccount(Guid.NewGuid(), AccountKind.Checking, "USD", null, Now);
        LedgerTransaction.Post(TransactionType.Deposit, "USD",
            [new(Account.CreateInternal("GL-CASH", "c", "USD", Now), EntryDirection.Debit, 1m), new(acc, EntryDirection.Credit, 1m)],
            "d", Guid.NewGuid(), Now);
        Assert.Equal(ErrorCodes.AccountHasBalance, Assert.Throws<DomainException>(() => acc.Close(Now)).Code);
    }

    [Fact]
    public void Cannot_open_internal_or_credit_accounts_directly() =>
        Assert.Throws<DomainException>(() => Account.OpenCustomerAccount(Guid.NewGuid(), AccountKind.Internal, "USD", null, Now));
}

using System.ComponentModel.DataAnnotations;
using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Accounts;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Ledger;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Cards;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Cards;

public sealed record CardDto(
    Guid Id, CardType Type, string MaskedNumber, string Last4, string CardholderName, int ExpiryMonth, int ExpiryYear,
    CardStatus Status, decimal DailyLimit, decimal SpentToday, Guid AccountId, string AccountNumber, decimal? CreditLimit,
    decimal? AvailableCredit, DateTimeOffset CreatedAt);

/// <summary>The full simulated card number is returned exactly once, at issuance.</summary>
public sealed record IssuedCardDto(CardDto Card, string FullNumber);

public sealed record IssueCardRequest(
    [property: Required] CardType Type,
    Guid? AccountId,
    [property: Range(typeof(decimal), "0.01", "10000")] decimal DailyLimit,
    [property: Range(typeof(decimal), "100", "5000")] decimal? CreditLimit);

public sealed record CardLimitRequest([property: Range(typeof(decimal), "0.01", "10000")] decimal DailyLimit);

public sealed record SimulatePurchaseRequest(
    [property: Required, StringLength(80, MinimumLength = 2)] string Merchant,
    [property: Range(typeof(decimal), "0.01", "10000")] decimal Amount);

public sealed record CardAuthorizationDto(
    Guid Id, Guid CardId, string Merchant, decimal Amount, string Currency, AuthorizationOutcome Outcome, string? DeclineReason,
    string? TransactionReference, DateTimeOffset CreatedAt, bool Replayed = false);

public sealed class CardService(
    IBankDbContext db, ICurrentUser user, AccountAccess access, CustomerService customers, LedgerService ledger,
    AuditWriter audit, Notifier notifier, TimeProvider clock)
{
    public const int MaxActiveCardsPerCustomer = 5;
    private const string IdempotencyConstraint = "ux_card_authorizations_idempotency";

    public async Task<IssuedCardDto> IssueAsync(IssueCardRequest r, CancellationToken ct)
    {
        var customer = await customers.GetCurrentAsync(ct);
        customer.EnsureActive();
        var active = await db.Cards.CountAsync(c => c.CustomerId == customer.Id && c.Status != CardStatus.Cancelled, ct);
        if (active >= MaxActiveCardsPerCustomer)
            throw new DomainException(ErrorCodes.ValidationFailed, $"At most {MaxActiveCardsPerCustomer} active cards are allowed.");

        var now = clock.GetUtcNow();
        Account account;
        if (r.Type == CardType.Debit)
        {
            if (r.AccountId is not { } accountId) throw RequestValidationException.For("accountId", "A debit card must be linked to an account.");
            var summary = await access.EnsureAccessibleAsync(accountId, ct);
            if (summary.Kind is not (AccountKind.Checking or AccountKind.Savings) || summary.Status != AccountStatus.Active)
                throw new DomainException(ErrorCodes.AccountNotActive, "Debit cards require an active checking or savings account.");
            account = await db.Accounts.SingleAsync(a => a.Id == accountId, ct);
        }
        else
        {
            var limit = r.CreditLimit ?? throw RequestValidationException.For("creditLimit", "A credit limit is required for credit cards.");
            account = Account.OpenCreditCardAccount(customer.Id, Currency.Default, limit, now); // auto-approved (simulation)
            db.Accounts.Add(account);
        }

        var (card, fullNumber) = Card.Issue(customer.Id, account.Id, r.Type, customer.FullName, r.DailyLimit, now);
        db.Cards.Add(card);
        audit.Record("card.issued", "Card", card.Id, new { card.Type, card.Last4, account.AccountNumber });
        notifier.Notify(user.UserId, customer.Email, NotificationCategory.Card, "Card issued",
            $"Your {card.Type.ToString().ToLowerInvariant()} card ending {card.Last4} is active.");
        await db.SaveChangesAsync(ct);
        return new IssuedCardDto(ToDto(card, account, 0m), fullNumber);
    }

    public async Task<IReadOnlyList<CardDto>> ListMineAsync(CancellationToken ct)
    {
        var customerId = await access.CurrentCustomerIdAsync(ct) ?? throw new NotFoundException("Customer profile");
        var cards = await db.Cards.AsNoTracking().Where(c => c.CustomerId == customerId).OrderBy(c => c.Status).ThenByDescending(c => c.CreatedAt).ToListAsync(ct);
        var result = new List<CardDto>();
        foreach (var c in cards) result.Add(await BuildDtoAsync(c, ct));
        return result;
    }

    public async Task<IReadOnlyList<CardDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct)
    {
        var cards = await db.Cards.AsNoTracking().Where(c => c.CustomerId == customerId).ToListAsync(ct);
        var result = new List<CardDto>();
        foreach (var c in cards) result.Add(await BuildDtoAsync(c, ct));
        return result;
    }

    public Task<CardDto> FreezeAsync(Guid id, CancellationToken ct) => MutateAsync(id, "card.frozen", c => c.Freeze(), "Card frozen", ct);
    public Task<CardDto> UnfreezeAsync(Guid id, CancellationToken ct) => MutateAsync(id, "card.unfrozen", c => c.Unfreeze(), "Card unfrozen", ct);
    public Task<CardDto> CancelAsync(Guid id, CancellationToken ct) => MutateAsync(id, "card.cancelled", c => c.Cancel(), "Card cancelled", ct);
    public Task<CardDto> ChangeLimitAsync(Guid id, decimal limit, CancellationToken ct) =>
        MutateAsync(id, "card.limit_changed", c => c.ChangeDailyLimit(limit), "Card limit changed", ct);

    public async Task<PagedResult<CardAuthorizationDto>> AuthorizationsAsync(Guid id, PageRequest page, CancellationToken ct)
    {
        await LoadAccessibleAsync(id, tracked: false, ct);
        return await db.CardAuthorizations.AsNoTracking().Where(a => a.CardId == id).OrderByDescending(a => a.CreatedAt)
            .Select(a => new CardAuthorizationDto(a.Id, a.CardId, a.Merchant, a.Amount, a.Currency, a.Outcome, a.DeclineReason,
                db.LedgerTransactions.Where(t => t.Id == a.LedgerTransactionId).Select(t => t.Reference).FirstOrDefault(), a.CreatedAt))
            .ToPagedAsync(page, ct);
    }

    /// <summary>
    /// Simulates a merchant purchase. The linked account row is locked first, so the daily-limit check and the debit
    /// are serialized with every other purchase on the same account. Declines are recorded, never silently dropped.
    /// </summary>
    public async Task<CardAuthorizationDto> PurchaseAsync(Guid cardId, SimulatePurchaseRequest r, string idempotencyKey, CancellationToken ct)
    {
        await LoadAccessibleAsync(cardId, tracked: false, ct);
        if (await FindReplayAsync(cardId, idempotencyKey, ct) is { } replay) return replay;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var card = await db.Cards.AsNoTracking().SingleAsync(c => c.Id == cardId, ct);
            var accountCurrency = await db.Accounts.AsNoTracking().Where(a => a.Id == card.AccountId).Select(a => a.Currency).SingleAsync(ct);
            var settlementId = await ledger.SystemAccountIdAsync(SystemAccounts.CardSettlement, accountCurrency, ct);
            var locked = await db.LockAccountsAsync([card.AccountId, settlementId], ct);
            var account = locked[card.AccountId];
            card = await db.Cards.SingleAsync(c => c.Id == cardId, ct); // re-read under the account lock
            var now = clock.GetUtcNow();
            var money = Money.FromUserInput(r.Amount, account.Currency);

            var spent = await SpentTodayAsync(card.Id, now, ct);
            var decline = card.CheckAuthorization(money.Amount, spent, now);
            LedgerTransaction? txn = null;
            if (decline is null)
            {
                try
                {
                    txn = LedgerTransaction.Post(TransactionType.CardPurchase, money.Currency,
                        [new(account, EntryDirection.Debit, money.Amount), new(locked[settlementId], EntryDirection.Credit, money.Amount)],
                        $"Card *{card.Last4} at {r.Merchant.Trim()}", user.UserId, now);
                }
                catch (DomainException ex) when (ex.Code is ErrorCodes.InsufficientFunds or ErrorCodes.AccountNotActive or ErrorCodes.AccountClosed)
                {
                    decline = ex.Code;
                }
            }

            var authorization = CardAuthorization.Create(card.Id, r.Merchant, money.Amount, money.Currency, decline, txn?.Id, idempotencyKey, now);
            db.CardAuthorizations.Add(authorization);
            if (txn is not null) await ledger.RecordPostingAsync(txn, locked.Values, ct);
            else
            {
                audit.Record("card.purchase_declined", "Card", card.Id, new { r.Merchant, money.Amount, decline });
                var owner = await db.Customers.AsNoTracking().Where(c => c.Id == card.CustomerId).Select(c => new { c.UserId, c.Email }).SingleAsync(ct);
                notifier.Notify(owner.UserId, owner.Email, NotificationCategory.Card, "Card purchase declined",
                    $"A purchase of {money.Amount:N2} {money.Currency} at {r.Merchant.Trim()} on card ending {card.Last4} was declined ({decline}).");
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new CardAuthorizationDto(authorization.Id, card.Id, authorization.Merchant, authorization.Amount, authorization.Currency,
                authorization.Outcome, decline, txn?.Reference, authorization.CreatedAt);
        }
        catch (Exception ex) when (db.IsUniqueViolation(ex, IdempotencyConstraint))
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ClearChangeTracker();
            return await FindReplayAsync(cardId, idempotencyKey, ct)
                   ?? throw new ConflictException("idempotency_conflict", "A concurrent request with this idempotency key is in progress.");
        }
    }

    private async Task<CardAuthorizationDto?> FindReplayAsync(Guid cardId, string key, CancellationToken ct)
    {
        var existing = await db.CardAuthorizations.AsNoTracking().Where(a => a.CardId == cardId && a.IdempotencyKey == key)
            .Select(a => new CardAuthorizationDto(a.Id, a.CardId, a.Merchant, a.Amount, a.Currency, a.Outcome, a.DeclineReason,
                db.LedgerTransactions.Where(t => t.Id == a.LedgerTransactionId).Select(t => t.Reference).FirstOrDefault(), a.CreatedAt, true))
            .SingleOrDefaultAsync(ct);
        return existing;
    }

    private Task<decimal> SpentTodayAsync(Guid cardId, DateTimeOffset now, CancellationToken ct)
    {
        var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        return db.CardAuthorizations.Where(a => a.CardId == cardId && a.Outcome == AuthorizationOutcome.Approved && a.CreatedAt >= dayStart)
            .SumAsync(a => a.Amount, ct);
    }

    private async Task<CardDto> MutateAsync(Guid id, string action, Action<Card> change, string title, CancellationToken ct)
    {
        var card = await LoadAccessibleAsync(id, tracked: true, ct);
        change(card);
        audit.Record(action, "Card", card.Id, new { card.Status, card.DailyLimit });
        var owner = await db.Customers.AsNoTracking().Where(c => c.Id == card.CustomerId).Select(c => new { c.UserId, c.Email }).SingleAsync(ct);
        notifier.Notify(owner.UserId, owner.Email, NotificationCategory.Card, title, $"{title}: card ending {card.Last4}.");
        await db.SaveChangesAsync(ct);
        return await BuildDtoAsync(card, ct);
    }

    private async Task<Card> LoadAccessibleAsync(Guid id, bool tracked, CancellationToken ct)
    {
        var query = tracked ? db.Cards : db.Cards.AsNoTracking();
        var card = await query.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Card");
        if (!access.IsStaff && card.CustomerId != await access.CurrentCustomerIdAsync(ct)) throw new NotFoundException("Card");
        return card;
    }

    private async Task<CardDto> BuildDtoAsync(Card card, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == card.AccountId, ct);
        return ToDto(card, account, await SpentTodayAsync(card.Id, clock.GetUtcNow(), ct));
    }

    private static CardDto ToDto(Card c, Account a, decimal spentToday) => new(c.Id, c.Type, c.MaskedNumber, c.Last4, c.CardholderName,
        c.ExpiryMonth, c.ExpiryYear, c.Status, c.DailyLimit, spentToday, a.Id, a.AccountNumber,
        a.Kind == AccountKind.CreditCard ? a.OverdraftLimit : null, a.Kind == AccountKind.CreditCard ? a.AvailableBalance : null, c.CreatedAt);
}

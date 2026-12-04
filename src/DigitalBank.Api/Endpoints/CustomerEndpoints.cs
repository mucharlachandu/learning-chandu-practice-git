using DigitalBank.Api.Infrastructure;
using DigitalBank.Application.Accounts;
using DigitalBank.Application.Cards;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Ledger;
using DigitalBank.Application.Loans;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Common;
using DigitalBank.Domain.Ledger;

namespace DigitalBank.Api.Endpoints;

public static class CustomerEndpoints
{
    public static void MapCustomerEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/customers/me").WithTags("Customer profile").RequireAuthorization(Policies.Customer);
        g.MapGet("", (CustomerService s, CancellationToken ct) => s.GetMineAsync(ct));
        g.MapPut("", (UpdateProfileRequest r, CustomerService s, CancellationToken ct) => s.UpdateMineAsync(r, ct));
        g.MapPost("/verification", (VerifyIdentityRequest r, CustomerService s, CancellationToken ct) => s.VerifyMineAsync(r, ct));
    }

    public static void MapAccountEndpoints(this RouteGroupBuilder api)
    {
        // Customers reach their own accounts; staff reach any account (resource checks live in AccountAccess).
        var g = api.MapGroup("/accounts").WithTags("Accounts").RequireAuthorization();
        g.MapGet("", (AccountService s, CancellationToken ct) => s.ListMineAsync(ct)).RequireAuthorization(Policies.Customer);
        g.MapPost("", async (OpenAccountRequest r, AccountService s, CancellationToken ct) =>
        {
            var account = await s.OpenAsync(r, ct);
            return Results.Created($"/api/accounts/{account.Id}", account);
        }).RequireAuthorization(Policies.Customer);
        g.MapGet("/{id:guid}", (Guid id, AccountService s, CancellationToken ct) => s.GetAsync(id, ct));
        g.MapPost("/{id:guid}/close", (Guid id, AccountStatusRequest r, AccountService s, CancellationToken ct) => s.CloseAsync(id, r.Reason, ct));
        g.MapGet("/{id:guid}/transactions", (Guid id, [AsParameters] HistoryFilter f, TransactionQueries q, CancellationToken ct) => q.HistoryAsync(id, f, ct));
        g.MapGet("/{id:guid}/statement", (Guid id, DateOnly from, DateOnly to, AccountService s, CancellationToken ct) => s.StatementAsync(id, from, to, ct));
    }

    public static void MapTransactionEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/transactions").WithTags("Transactions").RequireAuthorization();
        g.MapPost("/deposits", async (DepositRequest r, HttpRequest http, LedgerService s, CancellationToken ct) =>
            Created(await s.DepositAsync(r, IdempotencyKey.Require(http), ct)));
        g.MapPost("/withdrawals", async (WithdrawalRequest r, HttpRequest http, LedgerService s, CancellationToken ct) =>
            Created(await s.WithdrawAsync(r, IdempotencyKey.Require(http), ct)));
        g.MapPost("/transfers", async (TransferRequest r, HttpRequest http, LedgerService s, CancellationToken ct) =>
            Created(await s.TransferAsync(r, IdempotencyKey.Require(http), ct)));
        g.MapGet("/{reference}", (string reference, TransactionQueries q, CancellationToken ct) => q.ReceiptByReferenceAsync(reference, ct));
    }

    /// <summary>201 for a new posting; 200 with <c>replayed: true</c> when an idempotent retry returns the original.</summary>
    private static IResult Created(TransactionReceiptDto receipt) =>
        receipt.Replayed ? Results.Ok(receipt) : Results.Created($"/api/transactions/{receipt.Reference}", receipt);

    public static void MapCardEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/cards").WithTags("Cards").RequireAuthorization();
        g.MapGet("", (CardService s, CancellationToken ct) => s.ListMineAsync(ct)).RequireAuthorization(Policies.Customer);
        g.MapPost("", async (IssueCardRequest r, CardService s, CancellationToken ct) =>
        {
            var issued = await s.IssueAsync(r, ct);
            return Results.Created($"/api/cards/{issued.Card.Id}", issued);
        }).RequireAuthorization(Policies.Customer);
        g.MapPost("/{id:guid}/freeze", (Guid id, CardService s, CancellationToken ct) => s.FreezeAsync(id, ct));
        g.MapPost("/{id:guid}/unfreeze", (Guid id, CardService s, CancellationToken ct) => s.UnfreezeAsync(id, ct));
        g.MapPost("/{id:guid}/cancel", (Guid id, CardService s, CancellationToken ct) => s.CancelAsync(id, ct));
        g.MapPut("/{id:guid}/limit", (Guid id, CardLimitRequest r, CardService s, CancellationToken ct) => s.ChangeLimitAsync(id, r.DailyLimit, ct));
        g.MapGet("/{id:guid}/authorizations", (Guid id, [AsParameters] PageRequest p, CardService s, CancellationToken ct) => s.AuthorizationsAsync(id, p, ct));
        g.MapPost("/{id:guid}/purchases", async (Guid id, SimulatePurchaseRequest r, HttpRequest http, CardService s, CancellationToken ct) =>
        {
            var auth = await s.PurchaseAsync(id, r, IdempotencyKey.Require(http), ct);
            return auth.Replayed ? Results.Ok(auth) : Results.Created($"/api/cards/{id}/authorizations/{auth.Id}", auth);
        }).RequireAuthorization(Policies.Customer);
    }

    public static void MapLoanEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/loans").WithTags("Loans").RequireAuthorization();
        g.MapGet("", (LoanService s, CancellationToken ct) => s.ListMineAsync(ct)).RequireAuthorization(Policies.Customer);
        g.MapGet("/quote", (decimal amount, int termMonths, TimeProvider clock) =>
            LoanService.Quote(amount, termMonths, LoanPricing.IndicativeRate(termMonths), DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)));
        g.MapPost("", async (LoanApplicationRequest r, LoanService s, CancellationToken ct) =>
        {
            var loan = await s.ApplyAsync(r, ct);
            return Results.Created($"/api/loans/{loan.Id}", loan);
        }).RequireAuthorization(Policies.Customer);
        g.MapGet("/{id:guid}", (Guid id, LoanService s, CancellationToken ct) => s.GetAsync(id, ct));
        g.MapPost("/{id:guid}/repayments", async (Guid id, RepayLoanRequest r, HttpRequest http, LoanService s, CancellationToken ct) =>
            Created(await s.RepayAsync(id, r, IdempotencyKey.Require(http), ct))).RequireAuthorization(Policies.Customer);
    }

    public static void MapNotificationEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/notifications").WithTags("Notifications").RequireAuthorization();
        g.MapGet("", ([AsParameters] NotificationFilter f, NotificationQueries q, CancellationToken ct) => q.ListMineAsync(f, ct));
        g.MapGet("/unread-count", async (NotificationQueries q, CancellationToken ct) => new { count = await q.UnreadCountAsync(ct) });
        g.MapPost("/{id:guid}/read", async (Guid id, NotificationQueries q, CancellationToken ct) => { await q.MarkReadAsync(id, false, ct); return Results.NoContent(); });
        g.MapPost("/read-all", async (NotificationQueries q, CancellationToken ct) => new { updated = await q.MarkAllReadAsync(ct) });
    }
}

/// <summary>Simulated pricing used for indicative quotes; staff set the actual rate on approval.</summary>
public static class LoanPricing
{
    public static decimal IndicativeRate(int termMonths) => termMonths switch { <= 12 => 7.5m, <= 36 => 8.9m, _ => 10.5m };
}

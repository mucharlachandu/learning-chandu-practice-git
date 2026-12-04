using DigitalBank.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;

namespace DigitalBank.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class CardTests(BankApiFactory factory)
{
    private static async Task<JsonNode> IssueDebitAsync(BankClient client, Guid accountId, decimal dailyLimit = 100m) =>
        await BankClient.ExpectAsync(await client.PostAsync("/api/cards", new { type = "Debit", accountId, dailyLimit }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> PurchaseAsync(BankClient client, string cardId, decimal amount, string? key = null) =>
        client.PostAsync($"/api/cards/{cardId}/purchases", new { merchant = "Coffee Shop", amount }, key ?? BankClient.NewKey());

    [Fact]
    public async Task Debit_card_purchase_debits_account_and_full_number_is_shown_once()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 200m);
        var issued = await IssueDebitAsync(client, a.Id);
        var fullNumber = issued["fullNumber"]!.GetValue<string>();
        Assert.Equal(16, fullNumber.Length);
        var cardId = issued["card"]!["id"]!.GetValue<string>();

        var auth = await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 12.5m), HttpStatusCode.Created);
        Assert.Equal("Approved", auth["outcome"]!.GetValue<string>());
        Assert.Equal(187.5m, await client.BalanceAsync(a.Id));

        var list = await client.GetJsonAsync("/api/cards");
        var json = list.ToJsonString();
        Assert.DoesNotContain(fullNumber, json);
        Assert.Equal(12.5m, list[0]!["spentToday"]!.GetValue<decimal>());
    }

    [Fact]
    public async Task Purchases_over_daily_limit_frozen_card_or_insufficient_funds_are_declined_and_recorded()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 60m);
        var cardId = (await IssueDebitAsync(client, a.Id, dailyLimit: 50m))["card"]!["id"]!.GetValue<string>();

        Assert.Equal("Approved", (await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 40m), HttpStatusCode.Created))["outcome"]!.GetValue<string>());
        var overLimit = await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 10.01m), HttpStatusCode.Created);
        Assert.Equal("daily_limit_exceeded", overLimit["declineReason"]!.GetValue<string>());

        await BankClient.ExpectAsync(await client.PutAsync($"/api/cards/{cardId}/limit", new { dailyLimit = 500m }), HttpStatusCode.OK);
        var noFunds = await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 30m), HttpStatusCode.Created);
        Assert.Equal("insufficient_funds", noFunds["declineReason"]!.GetValue<string>());

        await BankClient.ExpectAsync(await client.PostAsync($"/api/cards/{cardId}/freeze"), HttpStatusCode.OK);
        var frozen = await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 1m), HttpStatusCode.Created);
        Assert.Equal("card_not_active", frozen["declineReason"]!.GetValue<string>());
        await BankClient.ExpectAsync(await client.PostAsync($"/api/cards/{cardId}/unfreeze"), HttpStatusCode.OK);

        Assert.Equal(20m, await client.BalanceAsync(a.Id));
        var history = await client.GetJsonAsync($"/api/cards/{cardId}/authorizations");
        Assert.Equal(4, history["totalCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Concurrent_purchases_respect_daily_limit()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 1000m);
        var cardId = (await IssueDebitAsync(client, a.Id, dailyLimit: 100m))["card"]!["id"]!.GetValue<string>();

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => PurchaseAsync(client, cardId, 10m)));
        var outcomes = await Task.WhenAll(results.Select(async r => (await BankClient.ExpectAsync(r, HttpStatusCode.Created))["outcome"]!.GetValue<string>()));
        Assert.Equal(10, outcomes.Count(o => o == "Approved"));
        Assert.Equal(900m, await client.BalanceAsync(a.Id));
    }

    [Fact]
    public async Task Purchase_retry_with_same_key_is_not_charged_twice()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 100m);
        var cardId = (await IssueDebitAsync(client, a.Id))["card"]!["id"]!.GetValue<string>();
        var key = BankClient.NewKey();
        await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 30m, key), HttpStatusCode.Created);
        var replay = await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 30m, key), HttpStatusCode.OK);
        Assert.True(replay["replayed"]!.GetValue<bool>());
        Assert.Equal(70m, await client.BalanceAsync(a.Id));
    }

    [Fact]
    public async Task Credit_card_spends_against_credit_limit_and_can_be_repaid()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var checking = await client.OpenAccountAsync();
        await client.DepositAsync(checking.Id, 500m);
        var issued = await BankClient.ExpectAsync(await client.PostAsync("/api/cards", new { type = "Credit", dailyLimit = 1000m, creditLimit = 300m }), HttpStatusCode.Created);
        var cardId = issued["card"]!["id"]!.GetValue<string>();
        var creditAccountId = Guid.Parse(issued["card"]!["accountId"]!.GetValue<string>());
        var creditAccountNumber = issued["card"]!["accountNumber"]!.GetValue<string>();

        Assert.Equal("Approved", (await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 300m), HttpStatusCode.Created))["outcome"]!.GetValue<string>());
        Assert.Equal("insufficient_funds", (await BankClient.ExpectAsync(await PurchaseAsync(client, cardId, 0.01m), HttpStatusCode.Created))["declineReason"]!.GetValue<string>());
        Assert.Equal(-300m, await client.BalanceAsync(creditAccountId));

        await BankClient.ExpectAsync(await client.TransferAsync(checking.Id, creditAccountNumber, 300m), HttpStatusCode.Created);
        Assert.Equal(0m, await client.BalanceAsync(creditAccountId));

        var cashAdvance = await client.WithdrawAsync(creditAccountId, 10m);
        Assert.Equal(HttpStatusCode.BadRequest, cashAdvance.StatusCode);
    }

    [Fact]
    public async Task Other_customers_cannot_control_my_card()
    {
        var owner = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await owner.OpenAccountAsync();
        var cardId = (await IssueDebitAsync(owner, a.Id))["card"]!["id"]!.GetValue<string>();
        var other = await BankClient.NewVerifiedCustomerAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/cards/{cardId}/freeze")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PurchaseAsync(other, cardId, 1m)).StatusCode);
    }
}

[Collection(ApiCollection.Name)]
public sealed class LoanTests(BankApiFactory factory)
{
    [Fact]
    public async Task Loan_lifecycle_apply_approve_disburse_repay_to_paid_off()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var loan = await BankClient.ExpectAsync(await client.PostAsync("/api/loans", new { amount = 1200m, termMonths = 3, purpose = "New laptop", disbursementAccountId = a.Id }), HttpStatusCode.Created);
        var loanId = loan["id"]!.GetValue<string>();
        Assert.Equal("Pending", loan["status"]!.GetValue<string>());

        var staff = await BankClient.NewStaffAsync(factory);
        var pending = await staff.GetJsonAsync("/api/staff/loans?status=Pending&pageSize=100");
        Assert.Contains(pending["items"]!.AsArray(), l => l!["id"]!.GetValue<string>() == loanId);

        var approved = await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/loans/{loanId}/approve", new { annualRatePercent = 12m }), HttpStatusCode.OK);
        Assert.Equal("Active", approved["status"]!.GetValue<string>());
        var schedule = approved["installments"]!.AsArray();
        Assert.Equal(3, schedule.Count);
        Assert.Equal(1200m, schedule.Sum(i => i!["principal"]!.GetValue<decimal>()));
        Assert.Equal(1200m, await client.BalanceAsync(a.Id));

        var doubleApprove = await staff.PostAsync($"/api/staff/loans/{loanId}/approve", new { annualRatePercent = 12m });
        Assert.Equal("loan_not_pending", await BankClient.ErrorCodeAsync(doubleApprove));
        Assert.Equal(1200m, await client.BalanceAsync(a.Id));

        await client.DepositAsync(a.Id, 100m); // enough to cover interest
        var totalDue = schedule.Sum(i => i!["total"]!.GetValue<decimal>());
        for (var i = 0; i < 3; i++)
            await BankClient.ExpectAsync(await client.PostAsync($"/api/loans/{loanId}/repayments", new { }, BankClient.NewKey()), HttpStatusCode.Created);

        var final = await client.GetJsonAsync($"/api/loans/{loanId}");
        Assert.Equal("PaidOff", final["status"]!.GetValue<string>());
        Assert.Equal(0m, final["outstandingPrincipal"]!.GetValue<decimal>());
        Assert.All(final["installments"]!.AsArray(), i => Assert.NotNull(i!["transactionReference"]));
        Assert.Equal(1300m - totalDue, await client.BalanceAsync(a.Id));

        var extra = await client.PostAsync($"/api/loans/{loanId}/repayments", new { }, BankClient.NewKey());
        Assert.Equal("loan_not_active", await BankClient.ErrorCodeAsync(extra));
    }

    [Fact]
    public async Task Concurrent_approvals_disburse_only_once()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var loanId = (await BankClient.ExpectAsync(await client.PostAsync("/api/loans", new { amount = 5000m, termMonths = 12, purpose = "Car repair", disbursementAccountId = a.Id }), HttpStatusCode.Created))["id"]!.GetValue<string>();
        var staff = await BankClient.NewStaffAsync(factory);
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => staff.PostAsync($"/api/staff/loans/{loanId}/approve", new { annualRatePercent = 9m })));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(5000m, await client.BalanceAsync(a.Id));
    }

    [Fact]
    public async Task Rejected_loan_moves_no_money_and_customer_cannot_approve()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var loanId = (await BankClient.ExpectAsync(await client.PostAsync("/api/loans", new { amount = 900m, termMonths = 6, purpose = "Holiday", disbursementAccountId = a.Id }), HttpStatusCode.Created))["id"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/staff/loans/{loanId}/approve", new { annualRatePercent = 1m })).StatusCode);

        var staff = await BankClient.NewStaffAsync(factory);
        var rejected = await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/loans/{loanId}/reject", new { reason = "Insufficient history" }), HttpStatusCode.OK);
        Assert.Equal("Rejected", rejected["status"]!.GetValue<string>());
        Assert.Equal(0m, await client.BalanceAsync(a.Id));
    }

    [Fact]
    public async Task Quote_returns_amortized_schedule()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var quote = await client.GetJsonAsync("/api/loans/quote?amount=10000&termMonths=12");
        Assert.Equal(12, quote["schedule"]!.AsArray().Count);
        Assert.Equal(10000m, quote["schedule"]!.AsArray().Sum(i => i!["principal"]!.GetValue<decimal>()));
    }

    [Fact]
    public async Task Repayment_with_insufficient_funds_changes_nothing()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var b = await client.OpenAccountAsync();
        var loanId = (await BankClient.ExpectAsync(await client.PostAsync("/api/loans", new { amount = 600m, termMonths = 3, purpose = "Bills", disbursementAccountId = a.Id }), HttpStatusCode.Created))["id"]!.GetValue<string>();
        var staff = await BankClient.NewStaffAsync(factory);
        await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/loans/{loanId}/approve", new { annualRatePercent = 5m }), HttpStatusCode.OK);
        var response = await client.PostAsync($"/api/loans/{loanId}/repayments", new { fromAccountId = b.Id }, BankClient.NewKey());
        Assert.Equal("insufficient_funds", await BankClient.ErrorCodeAsync(response));
        var loan = await client.GetJsonAsync($"/api/loans/{loanId}");
        Assert.Equal(600m, loan["outstandingPrincipal"]!.GetValue<decimal>());
    }
}

[Collection(ApiCollection.Name)]
public sealed class OperationsTests(BankApiFactory factory)
{
    [Fact]
    public async Task Transactions_create_notifications_and_simulated_emails()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 42m);

        var notifications = await client.GetJsonAsync("/api/notifications?pageSize=50");
        Assert.Contains(notifications["items"]!.AsArray(), n => n!["category"]!.GetValue<string>() == "Transaction" && n["title"]!.GetValue<string>().Contains("42.00"));
        var unread = await client.GetJsonAsync("/api/notifications/unread-count");
        Assert.True(unread["count"]!.GetValue<int>() > 0);
        await BankClient.ExpectAsync(await client.PostAsync("/api/notifications/read-all"), HttpStatusCode.OK);
        Assert.Equal(0, (await client.GetJsonAsync("/api/notifications/unread-count"))["count"]!.GetValue<int>());

        await factory.DeliverEmailsAsync();
        var files = Directory.GetFiles(factory.MailDirectory, "*.eml");
        Assert.Contains(files, f => File.ReadAllText(f).Contains($"To: {client.Email}") && File.ReadAllText(f).Contains("42.00"));
    }

    [Fact]
    public async Task Large_transactions_raise_staff_alerts_and_appear_in_monitoring()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var deposit = await client.DepositAsync(a.Id, 15000m);
        var staff = await BankClient.NewStaffAsync(factory);
        var monitored = await staff.GetJsonAsync($"/api/staff/transactions?reference={deposit["reference"]}");
        Assert.True(monitored["items"]![0]!["large"]!.GetValue<bool>());
        var alerts = await staff.GetJsonAsync("/api/staff/alerts?pageSize=100");
        Assert.Contains(alerts["items"]!.AsArray(), n => n!["body"]!.GetValue<string>().Contains(deposit["reference"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Staff_can_search_and_suspend_customer_which_blocks_money_movement()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 10m);
        var me = await client.GetJsonAsync("/api/customers/me");
        var staff = await BankClient.NewStaffAsync(factory);
        var search = await staff.GetJsonAsync($"/api/staff/customers?query={Uri.EscapeDataString(client.Email!)}");
        Assert.Equal(1, search["totalCount"]!.GetValue<int>());

        await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/customers/{me["id"]}/status", new { status = "Suspended", reason = "Fraud review" }), HttpStatusCode.OK);
        Assert.Equal("customer_not_active", await BankClient.ErrorCodeAsync(await client.WithdrawAsync(a.Id, 1m)));
    }

    [Fact]
    public async Task Admin_sees_audit_trail_dashboard_and_balanced_reconciliation()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 75m);
        await BankClient.ExpectAsync(await client.WithdrawAsync(a.Id, 5m), HttpStatusCode.Created);

        var admin = await BankClient.NewStaffAsync(factory, admin: true);
        var audit = await admin.GetJsonAsync($"/api/admin/audit-logs?entityType=Account&entityId={a.Id}");
        Assert.Contains(audit["items"]!.AsArray(), x => x!["action"]!.GetValue<string>() == "account.opened");

        var dashboard = await admin.GetJsonAsync("/api/staff/dashboard");
        Assert.True(dashboard["totalCustomers"]!.GetValue<int>() >= 1);

        var report = await BankClient.ExpectAsync(await admin.PostAsync("/api/admin/reconciliation"), HttpStatusCode.OK);
        Assert.True(report["balanced"]!.GetValue<bool>(), report.ToJsonString());
        Assert.Empty(report["accountMismatches"]!.AsArray());
    }

    [Fact]
    public async Task Admin_can_create_staff_and_lock_users()
    {
        var admin = await BankClient.NewStaffAsync(factory, admin: true);
        var email = $"ops-{Guid.NewGuid():N}@test.local";
        var created = await BankClient.ExpectAsync(await admin.PostAsync("/api/admin/users", new { email, displayName = "New Ops", password = "Ops#Passw0rd!!", role = "Employee" }), HttpStatusCode.Created);
        var employee = factory.CreateBankClient();
        await employee.LoginAsync(email, "Ops#Passw0rd!!");
        await BankClient.ExpectAsync(await employee.GetAsync("/api/staff/dashboard"), HttpStatusCode.OK);

        await BankClient.ExpectAsync(await admin.PostAsync($"/api/admin/users/{created["id"]}/lock"), HttpStatusCode.OK);
        var login = await factory.CreateBankClient().PostAsync("/api/auth/login", new { email, password = "Ops#Passw0rd!!" });
        Assert.Equal((HttpStatusCode)423, login.StatusCode);
    }

    [Fact]
    public async Task Pagination_is_bounded()
    {
        var staff = await BankClient.NewStaffAsync(factory);
        var page = await staff.GetJsonAsync("/api/staff/customers?pageSize=100000");
        Assert.Equal(100, page["pageSize"]!.GetValue<int>());
    }

    /// <summary>
    /// Simulates an application restart: a second host on the same database sees all data, and an existing session cookie
    /// remains valid because data-protection keys are persisted in PostgreSQL.
    /// </summary>
    [Fact]
    public async Task Data_and_sessions_survive_application_restart()
    {
        var cookies = new CookieContainerHandler();
        var client = new BankClient(factory.CreateDefaultClient(new CsrfHandler(), cookies));
        await client.RegisterAsync();
        await client.VerifyIdentityAsync();
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 33m);

        await using var restarted = factory.WithWebHostBuilder(b => b.UseSetting("Database:MigrateOnStartup", "true"));
        var sameSession = new BankClient(restarted.CreateDefaultClient(new CsrfHandler(), new CookieContainerHandler(cookies.Container)));
        Assert.Equal(33m, await sameSession.BalanceAsync(a.Id));
    }
}

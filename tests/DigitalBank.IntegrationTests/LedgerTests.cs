using DigitalBank.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DigitalBank.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class LedgerTests(BankApiFactory factory)
{
    [Fact]
    public async Task Unverified_customer_cannot_open_accounts()
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        var response = await client.PostAsync("/api/accounts", new { kind = "Checking" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("customer_not_active", await BankClient.ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Failed_kyc_keeps_customer_pending()
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        await BankClient.ExpectAsync(await client.PutAsync("/api/customers/me", new
        {
            firstName = "T", lastName = "C",
            address = new { line1 = "1 Main", city = "X", state = "Y", postalCode = "12345", country = "US" },
        }), HttpStatusCode.OK);
        var result = await BankClient.ExpectAsync(await client.PostAsync("/api/customers/me/verification",
            new { dateOfBirth = "1990-01-01", governmentIdNumber = "123450000" }), HttpStatusCode.OK);
        Assert.False(result["verified"]!.GetValue<bool>());
        Assert.Equal("PendingVerification", result["customer"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deposit_withdraw_transfer_update_balances_and_history_and_statement_reconcile()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var checking = await client.OpenAccountAsync();
        var savings = await client.OpenAccountAsync("Savings");
        Assert.Matches(@"^\d{12}$", checking.Number);

        var deposit = await client.DepositAsync(checking.Id, 500m);
        Assert.Matches(@"^TXN-\d{6}-[A-Z0-9]{8}$", deposit["reference"]!.GetValue<string>());
        await BankClient.ExpectAsync(await client.WithdrawAsync(checking.Id, 120.25m), HttpStatusCode.Created);
        await BankClient.ExpectAsync(await client.TransferAsync(checking.Id, savings.Number, 79.75m), HttpStatusCode.Created);

        Assert.Equal(300m, await client.BalanceAsync(checking.Id));
        Assert.Equal(79.75m, await client.BalanceAsync(savings.Id));

        var history = await client.GetJsonAsync($"/api/accounts/{checking.Id}/transactions?pageSize=10");
        Assert.Equal(3, history["totalCount"]!.GetValue<int>());
        Assert.Equal("Transfer", history["items"]![0]!["type"]!.GetValue<string>()); // newest first

        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var statement = await client.GetJsonAsync($"/api/accounts/{checking.Id}/statement?from={today}&to={today}");
        Assert.Equal(0m, statement["openingBalance"]!.GetValue<decimal>());
        Assert.Equal(300m, statement["closingBalance"]!.GetValue<decimal>());
        Assert.Equal(500m, statement["totalCredits"]!.GetValue<decimal>());
        Assert.Equal(200m, statement["totalDebits"]!.GetValue<decimal>());
    }

    [Fact]
    public async Task Insufficient_funds_is_rejected_without_any_ledger_effect()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var b = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 50m);
        var response = await client.TransferAsync(a.Id, b.Number, 50.01m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("insufficient_funds", await BankClient.ErrorCodeAsync(response));
        Assert.Equal(50m, await client.BalanceAsync(a.Id));
        Assert.Equal(0m, await client.BalanceAsync(b.Id));
        var entries = await factory.WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.AccountId == b.Id));
        Assert.Equal(0, entries);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(1000000.01)]
    public async Task Invalid_amounts_are_rejected(decimal amount)
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var response = await client.PostAsync("/api/transactions/deposits", new { accountId = a.Id, amount }, BankClient.NewKey());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_to_unknown_or_same_account_is_rejected()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 10m);
        Assert.Equal(HttpStatusCode.NotFound, (await client.TransferAsync(a.Id, "100000000000", 1m)).StatusCode);
        var same = await client.TransferAsync(a.Id, a.Number, 1m);
        Assert.Equal("same_account", await BankClient.ErrorCodeAsync(same));
    }

    [Fact]
    public async Task Customers_cannot_see_or_move_other_customers_money()
    {
        var alice = await BankClient.NewVerifiedCustomerAsync(factory);
        var mallory = await BankClient.NewVerifiedCustomerAsync(factory);
        var aliceAccount = await alice.OpenAccountAsync();
        var malloryAccount = await mallory.OpenAccountAsync();
        var deposit = await alice.DepositAsync(aliceAccount.Id, 100m);
        var reference = deposit["reference"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync($"/api/accounts/{aliceAccount.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync($"/api/accounts/{aliceAccount.Id}/transactions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.GetAsync($"/api/transactions/{reference}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.TransferAsync(aliceAccount.Id, malloryAccount.Number, 50m)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.WithdrawAsync(aliceAccount.Id, 50m)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await mallory.PostAsync($"/api/accounts/{aliceAccount.Id}/close", new { reason = "steal" })).StatusCode);
        Assert.Equal(100m, await alice.BalanceAsync(aliceAccount.Id));
    }

    [Fact]
    public async Task Recipient_sees_receipt_with_payer_masked()
    {
        var alice = await BankClient.NewVerifiedCustomerAsync(factory);
        var bob = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await alice.OpenAccountAsync();
        var b = await bob.OpenAccountAsync();
        await alice.DepositAsync(a.Id, 40m);
        var receipt = await BankClient.ExpectAsync(await alice.TransferAsync(a.Id, b.Number, 15m), HttpStatusCode.Created);

        var bobView = await bob.GetJsonAsync($"/api/transactions/{receipt["reference"]}");
        var entries = bobView["entries"]!.AsArray();
        Assert.Contains(entries, e => e!["account"]!.GetValue<string>() == b.Number);
        Assert.Contains(entries, e => e!["account"]!.GetValue<string>() == "****" + a.Number[^4..] && e["balanceAfter"] is null);
    }

    [Fact]
    public async Task Idempotent_retry_returns_original_and_posts_once()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var key = BankClient.NewKey();
        var first = await client.DepositAsync(a.Id, 25m, key);

        var retry = await client.PostAsync("/api/transactions/deposits", new { accountId = a.Id, amount = 25m }, key);
        var replay = await BankClient.ExpectAsync(retry, HttpStatusCode.OK);
        Assert.Equal(first["reference"]!.GetValue<string>(), replay["reference"]!.GetValue<string>());
        Assert.True(replay["replayed"]!.GetValue<bool>());
        Assert.Equal(25m, await client.BalanceAsync(a.Id));

        var different = await client.PostAsync("/api/transactions/deposits", new { accountId = a.Id, amount = 26m }, key);
        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        Assert.Equal("idempotency_key_reused", await BankClient.ErrorCodeAsync(different));
    }

    [Fact]
    public async Task Missing_idempotency_key_is_rejected()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var response = await client.PostAsync("/api/transactions/deposits", new { accountId = a.Id, amount = 1m });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Concurrent_duplicate_requests_with_same_key_post_exactly_once()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var key = BankClient.NewKey();
        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => client.PostAsync("/api/transactions/deposits", new { accountId = a.Id, amount = 10m }, key)));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.Conflict, r.StatusCode.ToString()));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(10m, await client.BalanceAsync(a.Id));
    }

    [Fact]
    public async Task Concurrent_withdrawals_never_overdraw()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 100m);

        var responses = await Task.WhenAll(Enumerable.Range(0, 25).Select(_ => client.WithdrawAsync(a.Id, 10m)));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(15, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(0m, await client.BalanceAsync(a.Id));
    }

    [Fact]
    public async Task Concurrent_opposing_transfers_do_not_deadlock_and_conserve_money()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var b = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 100m);
        await client.DepositAsync(b.Id, 100m);

        var tasks = Enumerable.Range(0, 30).Select(i => i % 2 == 0
            ? client.TransferAsync(a.Id, b.Number, 7m)
            : client.TransferAsync(b.Id, a.Number, 5m));
        var responses = await Task.WhenAll(tasks);

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity, r.StatusCode.ToString()));
        var balanceA = await client.BalanceAsync(a.Id);
        var balanceB = await client.BalanceAsync(b.Id);
        Assert.Equal(200m, balanceA + balanceB);
        Assert.True(balanceA >= 0 && balanceB >= 0);
    }

    [Fact]
    public async Task Frozen_account_blocks_debits_but_accepts_credits()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 30m);
        var staff = await BankClient.NewStaffAsync(factory);
        await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/accounts/{a.Id}/freeze", new { reason = "Suspicious activity" }), HttpStatusCode.OK);

        var withdrawal = await client.WithdrawAsync(a.Id, 1m);
        Assert.Equal("account_not_active", await BankClient.ErrorCodeAsync(withdrawal));
        await client.DepositAsync(a.Id, 5m);
        Assert.Equal(35m, await client.BalanceAsync(a.Id));

        await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/accounts/{a.Id}/unfreeze", new { reason = "Cleared" }), HttpStatusCode.OK);
        await BankClient.ExpectAsync(await client.WithdrawAsync(a.Id, 1m), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Customer_cannot_freeze_accounts()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/staff/accounts/{a.Id}/freeze", new { reason = "test it" })).StatusCode);
    }

    [Fact]
    public async Task Account_can_only_be_closed_at_zero_and_then_rejects_movements()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 5m);
        var closeWithBalance = await client.PostAsync($"/api/accounts/{a.Id}/close", new { reason = "No longer needed" });
        Assert.Equal("account_has_balance", await BankClient.ErrorCodeAsync(closeWithBalance));

        await BankClient.ExpectAsync(await client.WithdrawAsync(a.Id, 5m), HttpStatusCode.Created);
        var closed = await BankClient.ExpectAsync(await client.PostAsync($"/api/accounts/{a.Id}/close", new { reason = "No longer needed" }), HttpStatusCode.OK);
        Assert.Equal("Closed", closed["status"]!.GetValue<string>());

        var deposit = await client.PostAsync("/api/transactions/deposits", new { accountId = a.Id, amount = 1m }, BankClient.NewKey());
        Assert.Equal("account_closed", await BankClient.ErrorCodeAsync(deposit));
    }

    [Fact]
    public async Task Staff_reversal_posts_compensating_entries_exactly_once()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var b = await client.OpenAccountAsync();
        await client.DepositAsync(a.Id, 100m);
        var transfer = await BankClient.ExpectAsync(await client.TransferAsync(a.Id, b.Number, 60m), HttpStatusCode.Created);
        var txnId = transfer["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/staff/transactions/{txnId}/reversal", new { reason = "Customer error" })).StatusCode);

        var staff = await BankClient.NewStaffAsync(factory);
        var reversal = await BankClient.ExpectAsync(await staff.PostAsync($"/api/staff/transactions/{txnId}/reversal", new { reason = "Sent in error" }), HttpStatusCode.Created);
        Assert.Equal("Reversal", reversal["type"]!.GetValue<string>());
        Assert.Equal(transfer["reference"]!.GetValue<string>(), reversal["reversalOfReference"]!.GetValue<string>());
        Assert.Equal(100m, await client.BalanceAsync(a.Id));
        Assert.Equal(0m, await client.BalanceAsync(b.Id));

        var original = await client.GetJsonAsync($"/api/transactions/{transfer["reference"]}");
        Assert.Equal("Reversed", original["status"]!.GetValue<string>());

        var again = await staff.PostAsync($"/api/staff/transactions/{txnId}/reversal", new { reason = "Twice" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("already_reversed", await BankClient.ErrorCodeAsync(again));

        // The original rows are untouched: history now shows both postings.
        var history = await client.GetJsonAsync($"/api/accounts/{a.Id}/transactions");
        Assert.Equal(3, history["totalCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Reversal_fails_cleanly_when_funds_were_already_spent()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var deposit = await client.DepositAsync(a.Id, 50m);
        await BankClient.ExpectAsync(await client.WithdrawAsync(a.Id, 40m), HttpStatusCode.Created);
        var staff = await BankClient.NewStaffAsync(factory);
        var response = await staff.PostAsync($"/api/staff/transactions/{deposit["id"]}/reversal", new { reason = "Bad deposit" });
        Assert.Equal("insufficient_funds", await BankClient.ErrorCodeAsync(response));
        Assert.Equal(10m, await client.BalanceAsync(a.Id));
    }
}

/// <summary>The database itself must refuse to corrupt the ledger, even if application code is bypassed.</summary>
[Collection(ApiCollection.Name)]
public sealed class DatabaseInvariantTests(BankApiFactory factory)
{
    private async Task<(Guid AccountId, Guid TxnId, long EntryId)> SeedAsync()
    {
        var client = await BankClient.NewVerifiedCustomerAsync(factory);
        var a = await client.OpenAccountAsync();
        var deposit = await client.DepositAsync(a.Id, 20m);
        var txnId = Guid.Parse(deposit["id"]!.GetValue<string>());
        var entryId = await factory.WithDbAsync(db => db.LedgerEntries.Where(e => e.TransactionId == txnId).Select(e => e.Id).FirstAsync());
        return (a.Id, txnId, entryId);
    }

    private async Task<PostgresException> ExecuteFailingAsync(string sql, params object[] parameters)
    {
        await using var conn = new NpgsqlConnection(factory.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        for (var i = 0; i < parameters.Length; i++) cmd.Parameters.AddWithValue($"p{i}", parameters[i]);
        return await Assert.ThrowsAsync<PostgresException>(async () => { await cmd.ExecuteNonQueryAsync(); await tx.CommitAsync(); });
    }

    [Fact]
    public async Task Posted_entries_cannot_be_updated_or_deleted()
    {
        var (_, txnId, entryId) = await SeedAsync();
        Assert.Contains("append-only", (await ExecuteFailingAsync("UPDATE ledger_entries SET amount = 999 WHERE id = @p0", entryId)).MessageText);
        Assert.Contains("append-only", (await ExecuteFailingAsync("DELETE FROM ledger_entries WHERE id = @p0", entryId)).MessageText);
        Assert.Contains("append-only", (await ExecuteFailingAsync("UPDATE ledger_transactions SET description = 'x' WHERE id = @p0", txnId)).MessageText);
        Assert.Contains("append-only", (await ExecuteFailingAsync("DELETE FROM audit_logs WHERE id = (SELECT max(id) FROM audit_logs)")).MessageText);
    }

    [Fact]
    public async Task Unbalanced_journal_is_rejected_at_commit()
    {
        var (accountId, _, _) = await SeedAsync();
        var newTxn = Guid.NewGuid();
        var ex = await ExecuteFailingAsync("""
            INSERT INTO ledger_transactions (id, reference, type, description, currency, amount, initiated_by_user_id, created_at)
                VALUES (@p0, 'TXN-TEST-' || substr(md5(random()::text), 1, 8), 'Deposit', 'forged', 'USD', 10, gen_random_uuid(), now());
            INSERT INTO ledger_entries (transaction_id, sequence, account_id, direction, amount, currency, balance_after, created_at)
                VALUES (@p0, 1, @p1, 'Credit', 10, 'USD', 30, now());
            """, newTxn, accountId);
        Assert.Contains("unbalanced", ex.MessageText);
    }

    [Fact]
    public async Task Customer_balance_cannot_go_negative_even_via_direct_sql()
    {
        var (accountId, _, _) = await SeedAsync();
        var ex = await ExecuteFailingAsync("UPDATE accounts SET balance = -0.01 WHERE id = @p0", accountId);
        Assert.Equal("ck_accounts_balance_floor", ex.ConstraintName);
    }
}

global using System.Net;
global using System.Net.Http.Json;
global using System.Text.Json;
global using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DigitalBank.IntegrationTests.Infrastructure;

/// <summary>Thin, test-friendly wrapper around HttpClient with the API's JSON conventions and common workflows.</summary>
public sealed class BankClient(HttpClient http) : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public HttpClient Http => http;
    public string? Email { get; private set; }
    public const string Password = "Cust0mer#Passw0rd";

    public Task<HttpResponseMessage> GetAsync(string url) => http.GetAsync(url);

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null, string? idempotencyKey = null) =>
        SendAsync(HttpMethod.Post, url, body, idempotencyKey);

    public Task<HttpResponseMessage> PutAsync(string url, object body) => SendAsync(HttpMethod.Put, url, body, null);

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body, string? idempotencyKey)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body ?? new { }, options: Json) };
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return http.SendAsync(request);
    }

    public async Task<JsonNode> GetJsonAsync(string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await http.GetAsync(url);
        return await ExpectAsync(response, expected);
    }

    public static async Task<JsonNode> ExpectAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {text}");
        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text)!;
    }

    public static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync())?["code"]?.GetValue<string>();

    // ---------- Workflows ----------

    public async Task<BankClient> RegisterAsync(string? firstName = null)
    {
        Email = $"cust-{Guid.NewGuid():N}@example.com";
        var response = await PostAsync("/api/auth/register", new { email = Email, password = Password, firstName = firstName ?? "Test", lastName = "Customer" });
        await ExpectAsync(response, HttpStatusCode.Created);
        return this;
    }

    public async Task VerifyIdentityAsync(string governmentId = "123-45-6789", string dateOfBirth = "1990-04-12")
    {
        await ExpectAsync(await PutAsync("/api/customers/me", new
        {
            firstName = "Test", lastName = "Customer", phone = "+1 555 0100",
            address = new { line1 = "1 Main St", city = "Springfield", state = "IL", postalCode = "62701", country = "US" },
        }), HttpStatusCode.OK);
        var result = await ExpectAsync(await PostAsync("/api/customers/me/verification", new { dateOfBirth, governmentIdNumber = governmentId }), HttpStatusCode.OK);
        Assert.True(result["verified"]!.GetValue<bool>(), result.ToJsonString());
    }

    public async Task LoginAsync(string email, string password)
    {
        Email = email;
        var response = await PostAsync("/api/auth/login", new { email, password });
        await ExpectAsync(response, HttpStatusCode.NoContent);
    }

    public async Task<Account> OpenAccountAsync(string kind = "Checking")
    {
        var node = await ExpectAsync(await PostAsync("/api/accounts", new { kind }), HttpStatusCode.Created);
        return new Account(Guid.Parse(node["id"]!.GetValue<string>()), node["accountNumber"]!.GetValue<string>());
    }

    public async Task<JsonNode> DepositAsync(Guid accountId, decimal amount, string? key = null) =>
        await ExpectAsync(await PostAsync("/api/transactions/deposits", new { accountId, amount }, key ?? NewKey()), HttpStatusCode.Created);

    public Task<HttpResponseMessage> WithdrawAsync(Guid accountId, decimal amount, string? key = null) =>
        PostAsync("/api/transactions/withdrawals", new { accountId, amount }, key ?? NewKey());

    public Task<HttpResponseMessage> TransferAsync(Guid fromAccountId, string toAccountNumber, decimal amount, string? key = null) =>
        PostAsync("/api/transactions/transfers", new { fromAccountId, toAccountNumber, amount }, key ?? NewKey());

    public async Task<decimal> BalanceAsync(Guid accountId) =>
        (await GetJsonAsync($"/api/accounts/{accountId}"))["balance"]!.GetValue<decimal>();

    public static string NewKey() => "k-" + Guid.NewGuid().ToString("N");

    public static async Task<BankClient> NewVerifiedCustomerAsync(BankApiFactory factory)
    {
        var client = factory.CreateBankClient();
        await client.RegisterAsync();
        await client.VerifyIdentityAsync();
        return client;
    }

    public static async Task<BankClient> NewStaffAsync(BankApiFactory factory, bool admin = false)
    {
        var client = factory.CreateBankClient();
        await client.LoginAsync(admin ? BankApiFactory.AdminEmail : BankApiFactory.EmployeeEmail, BankApiFactory.StaffPassword);
        return client;
    }

    public void Dispose() => http.Dispose();
}

public sealed record Account(Guid Id, string Number);

using DigitalBank.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(BankApiFactory factory)
{
    [Fact]
    public async Task Register_signs_in_as_customer_with_pending_profile()
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        var me = await client.GetJsonAsync("/api/auth/me");
        Assert.Equal(["Customer"], me["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
        var profile = await client.GetJsonAsync("/api/customers/me");
        Assert.Equal("PendingVerification", profile["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Weak_password_is_rejected_with_validation_problem()
    {
        var client = factory.CreateBankClient();
        var response = await client.PostAsync("/api/auth/register", new { email = $"weak-{Guid.NewGuid():N}@example.com", password = "short", firstName = "A", lastName = "B" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", await BankClient.ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Duplicate_registration_does_not_reveal_existing_account()
    {
        var first = await factory.CreateBankClient().RegisterAsync();
        var second = factory.CreateBankClient();
        var response = await second.PostAsync("/api/auth/register", new { email = first.Email, password = BankClient.Password, firstName = "X", lastName = "Y" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_session()
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_401_and_repeated_failures_lock_the_account()
    {
        var owner = await factory.CreateBankClient().RegisterAsync();
        var attacker = factory.CreateBankClient();
        for (var i = 0; i < 4; i++)
        {
            var r = await attacker.PostAsync("/api/auth/login", new { email = owner.Email, password = "Wrong#Password1" });
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            Assert.Equal("invalid_credentials", await BankClient.ErrorCodeAsync(r));
        }
        var fifth = await attacker.PostAsync("/api/auth/login", new { email = owner.Email, password = "Wrong#Password1" });
        Assert.Equal((HttpStatusCode)423, fifth.StatusCode);
        // Even the correct password is refused while locked out.
        Assert.Equal((HttpStatusCode)423, (await attacker.PostAsync("/api/auth/login", new { email = owner.Email, password = BankClient.Password })).StatusCode);
    }

    [Fact]
    public async Task Same_user_can_sign_in_concurrently_from_several_clients()
    {
        // Regression: updating LastLoginAt through UserManager tripped the concurrency stamp (409) under parallel logins.
        var clients = Enumerable.Range(0, 8).Select(_ => factory.CreateBankClient()).ToList();
        var responses = await Task.WhenAll(clients.Select(c => c.PostAsync("/api/auth/login", new { email = BankApiFactory.EmployeeEmail, password = BankApiFactory.StaffPassword })));
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
    }

    [Fact]
    public async Task Unknown_email_login_returns_same_error_as_wrong_password()
    {
        var r = await factory.CreateBankClient().PostAsync("/api/auth/login", new { email = "nobody@example.com", password = "Whatever#123456" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("invalid_credentials", await BankClient.ErrorCodeAsync(r));
    }

    [Fact]
    public async Task Password_reset_via_simulated_email_works_once()
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        var anonymous = factory.CreateBankClient();
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsync("/api/auth/forgot-password", new { email = client.Email })).StatusCode);

        var body = await factory.WithDbAsync(db => db.EmailMessages.Where(m => m.To == client.Email && m.Subject.Contains("Reset"))
            .OrderByDescending(m => m.CreatedAt).Select(m => m.Body).FirstAsync());
        var token = System.Text.RegularExpressions.Regex.Match(body, "token=([A-Za-z0-9_-]+)").Groups[1].Value;
        Assert.NotEmpty(token);

        const string newPassword = "N3w#Password!!";
        var reset = await anonymous.PostAsync("/api/auth/reset-password", new { email = client.Email, token, newPassword });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        var reuse = await anonymous.PostAsync("/api/auth/reset-password", new { email = client.Email, token, newPassword = "An0ther#Password" });
        Assert.Equal("invalid_reset_token", await BankClient.ErrorCodeAsync(reuse));

        await factory.CreateBankClient().LoginAsync(client.Email!, newPassword);
        var oldPassword = await factory.CreateBankClient().PostAsync("/api/auth/login", new { email = client.Email, password = BankClient.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
    }

    [Fact]
    public async Task Forgot_password_for_unknown_email_is_indistinguishable() =>
        Assert.Equal(HttpStatusCode.Accepted, (await factory.CreateBankClient().PostAsync("/api/auth/forgot-password", new { email = "ghost@example.com" })).StatusCode);

    [Fact]
    public async Task State_changing_request_without_antiforgery_token_is_rejected()
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/accounts") { Content = JsonContent.Create(new { kind = "Checking" }) };
        request.Headers.Add("X-XSRF-TOKEN", "forged");
        var response = await client.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("csrf_invalid", await BankClient.ErrorCodeAsync(response));
    }

    [Theory]
    [InlineData("/api/accounts")]
    [InlineData("/api/staff/customers")]
    [InlineData("/api/admin/audit-logs")]
    public async Task Anonymous_requests_are_401(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBankClient().GetAsync(url)).StatusCode);

    [Theory]
    [InlineData("/api/staff/customers")]
    [InlineData("/api/staff/dashboard")]
    [InlineData("/api/admin/audit-logs")]
    public async Task Customers_cannot_reach_staff_or_admin_endpoints(string url)
    {
        var client = await factory.CreateBankClient().RegisterAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Employee_cannot_reach_admin_endpoints()
    {
        var employee = await BankClient.NewStaffAsync(factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/api/admin/audit-logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsync("/api/admin/reconciliation")).StatusCode);
    }

    [Fact]
    public async Task Security_headers_are_present()
    {
        var response = await factory.CreateBankClient().GetAsync("/api/auth/csrf");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }
}

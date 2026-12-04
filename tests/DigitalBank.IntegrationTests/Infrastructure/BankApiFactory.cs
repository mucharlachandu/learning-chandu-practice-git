using DigitalBank.Infrastructure.Email;
using DigitalBank.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace DigitalBank.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real API against a real PostgreSQL database (ADR-010):
/// - If TEST_POSTGRES_CONNECTION is set, a uniquely named database is created on that server for this run and dropped afterwards.
/// - Otherwise a disposable PostgreSQL container is started with Testcontainers (requires Docker; this is what CI uses).
/// </summary>
public sealed class BankApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@test.local";
    public const string EmployeeEmail = "employee@test.local";
    public const string StaffPassword = "Staff#Passw0rd!!";

    private PostgreSqlContainer? _container;
    private string? _serverConnection;
    private string? _databaseName;

    public string ConnectionString { get; private set; } = "";
    public string MailDirectory { get; } = Path.Combine(Path.GetTempPath(), "digitalbank-mail-" + Guid.NewGuid().ToString("N")[..8]);

    public async Task InitializeAsync()
    {
        _serverConnection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (!string.IsNullOrWhiteSpace(_serverConnection))
        {
            _databaseName = "digitalbank_test_" + Guid.NewGuid().ToString("N")[..12];
            await using var conn = new NpgsqlConnection(_serverConnection);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE {_databaseName}", conn);
            await cmd.ExecuteNonQueryAsync();
            ConnectionString = new NpgsqlConnectionStringBuilder(_serverConnection) { Database = _databaseName }.ConnectionString;
        }
        else
        {
            _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await _container.StartAsync();
            ConnectionString = _container.GetConnectionString();
        }
        _ = Server; // boot the host: runs migrations and seeding
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Bank", ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Auth:RequireSecureCookies", "false");
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", "100000");
        builder.UseSetting("RateLimiting:BurstPerClient", "100000");
        builder.UseSetting("Email:PickupDirectory", MailDirectory);
        builder.UseSetting("Email:PollIntervalSeconds", "3600"); // tests deliver the outbox explicitly
        builder.UseSetting("Seed:Admin:Email", AdminEmail);
        builder.UseSetting("Seed:Admin:Password", StaffPassword);
        builder.UseSetting("Seed:Employee:Email", EmployeeEmail);
        builder.UseSetting("Seed:Employee:Password", StaffPassword);
    }

    /// <summary>A browser-like client: keeps cookies and attaches a fresh antiforgery token to unsafe requests.</summary>
    public BankClient CreateBankClient() => new(CreateDefaultClient(new CsrfHandler(), new CookieContainerHandler()));

    public async Task<T> WithDbAsync<T>(Func<BankDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<BankDbContext>());
    }

    public Task<int> DeliverEmailsAsync() => Services.GetRequiredService<EmailOutboxWorker>().DeliverBatchAsync(CancellationToken.None);

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
        if (_databaseName is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(_serverConnection);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_databaseName} WITH (FORCE)", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        if (Directory.Exists(MailDirectory)) Directory.Delete(MailDirectory, recursive: true);
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<BankApiFactory>
{
    public const string Name = "api";
}

/// <summary>Fetches an antiforgery token for every state-changing request, like the SPA does.</summary>
internal sealed class CsrfHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Method != HttpMethod.Get && !request.Headers.Contains("X-XSRF-TOKEN") && !request.Headers.Contains("X-Skip-Csrf"))
        {
            var csrfRequest = new HttpRequestMessage(HttpMethod.Get, new Uri(request.RequestUri!, "/api/auth/csrf"));
            using var response = await base.SendAsync(csrfRequest, ct);
            var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            request.Headers.Add("X-XSRF-TOKEN", body!["token"]);
        }
        request.Headers.Remove("X-Skip-Csrf");
        return await base.SendAsync(request, ct);
    }
}

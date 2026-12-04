using DigitalBank.Application.Common;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Common;
using DigitalBank.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DigitalBank.Infrastructure.Persistence;

/// <summary>Idempotent startup seeding: roles, internal GL accounts per currency, and the configured staff users.</summary>
public sealed class DatabaseSeeder(
    BankDbContext db, RoleManager<IdentityRole<Guid>> roles, UserManager<ApplicationUser> users, IConfiguration config,
    TimeProvider clock, ILogger<DatabaseSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        foreach (var role in Roles.All)
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole<Guid>(role));

        foreach (var currency in Currency.Supported)
            foreach (var (code, name) in SystemAccounts.All)
                if (!await db.Accounts.AnyAsync(a => a.SystemCode == code && a.Currency == currency, ct))
                    db.Accounts.Add(Account.CreateInternal(code, $"{name} ({currency})", currency, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);

        await EnsureStaffAsync("Seed:Admin", Roles.Admin);
        await EnsureStaffAsync("Seed:Employee", Roles.Employee);
    }

    private async Task EnsureStaffAsync(string section, string role)
    {
        var email = config[$"{section}:Email"];
        var password = config[$"{section}:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;
        if (await users.FindByEmailAsync(email) is not null) return;

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(), UserName = email, Email = email, EmailConfirmed = true,
            DisplayName = config[$"{section}:Name"] ?? role, CreatedAt = clock.GetUtcNow(),
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
            throw new InvalidOperationException($"Seeding {role} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        await users.AddToRoleAsync(user, role);
        logger.LogInformation("Seeded {Role} user {Email}", role, email);
    }
}

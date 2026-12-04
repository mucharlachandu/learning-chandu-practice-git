using System.ComponentModel.DataAnnotations;
using DigitalBank.Application.Accounts;
using DigitalBank.Application.Administration;
using DigitalBank.Application.Cards;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Ledger;
using DigitalBank.Application.Loans;
using DigitalBank.Application.Notifications;
using DigitalBank.Infrastructure.Identity;
using DigitalBank.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Api.Endpoints;

public sealed record CreateStaffRequest(
    [property: Required, EmailAddress] string Email,
    [property: Required, StringLength(100, MinimumLength = 2)] string DisplayName,
    [property: Required, StringLength(128, MinimumLength = 12)] string Password,
    [property: Required, RegularExpression("^(Employee|Admin)$")] string Role);

public sealed record SetRolesRequest([property: Required] string[] Roles);

public sealed record UserDto(Guid Id, string Email, string DisplayName, IReadOnlyList<string> Roles, bool LockedOut, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt);

public static class StaffEndpoints
{
    public static void MapStaffEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/staff").WithTags("Staff").RequireAuthorization(Policies.Staff);

        g.MapGet("/customers", ([AsParameters] CustomerSearch s, CustomerService svc, CancellationToken ct) => svc.SearchAsync(s, ct));
        g.MapGet("/customers/{id:guid}", (Guid id, CustomerService svc, CancellationToken ct) => svc.GetAsync(id, ct));
        g.MapPost("/customers/{id:guid}/status", (Guid id, ChangeCustomerStatusRequest r, CustomerService svc, CancellationToken ct) => svc.ChangeStatusAsync(id, r, ct));
        g.MapGet("/customers/{id:guid}/cards", (Guid id, CardService svc, CancellationToken ct) => svc.ListForCustomerAsync(id, ct));

        g.MapGet("/accounts", ([AsParameters] AccountSearch s, AccountService svc, CancellationToken ct) => svc.SearchAsync(s, ct));
        g.MapPost("/accounts/{id:guid}/freeze", (Guid id, AccountStatusRequest r, AccountService svc, CancellationToken ct) => svc.FreezeAsync(id, r.Reason, ct));
        g.MapPost("/accounts/{id:guid}/unfreeze", (Guid id, AccountStatusRequest r, AccountService svc, CancellationToken ct) => svc.UnfreezeAsync(id, r.Reason, ct));

        g.MapGet("/transactions", ([AsParameters] MonitoringFilter f, TransactionQueries q, CancellationToken ct) => q.MonitorAsync(f, ct));
        g.MapPost("/transactions/{id:guid}/reversal", async (Guid id, ReversalRequest r, LedgerService svc, CancellationToken ct) =>
        {
            var receipt = await svc.ReverseAsync(id, r, ct);
            return Results.Created($"/api/transactions/{receipt.Reference}", receipt);
        });

        g.MapGet("/loans", ([AsParameters] LoanSearch s, LoanService svc, CancellationToken ct) => svc.SearchAsync(s, ct));
        g.MapPost("/loans/{id:guid}/approve", (Guid id, ApproveLoanRequest r, LoanService svc, CancellationToken ct) => svc.ApproveAsync(id, r, ct));
        g.MapPost("/loans/{id:guid}/reject", (Guid id, RejectLoanRequest r, LoanService svc, CancellationToken ct) => svc.RejectAsync(id, r, ct));

        g.MapGet("/dashboard", (AdminQueries q, CancellationToken ct) => q.DashboardAsync(ct));
        g.MapGet("/alerts", ([AsParameters] NotificationFilter f, NotificationQueries q, CancellationToken ct) => q.StaffAlertsAsync(f, ct));
        g.MapPost("/alerts/{id:guid}/read", async (Guid id, NotificationQueries q, CancellationToken ct) => { await q.MarkReadAsync(id, true, ct); return Results.NoContent(); });
        g.MapGet("/reports/balances", (AdminQueries q, CancellationToken ct) => q.BalancesByProductAsync(ct));
        g.MapGet("/reports/volume", (DateOnly from, DateOnly to, AdminQueries q, CancellationToken ct) => q.VolumeByTypeAsync(from, to, ct));
    }

    public static void MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/admin").WithTags("Administration").RequireAuthorization(Policies.Admin);

        g.MapPost("/reconciliation", (AdminQueries q, CancellationToken ct) => q.ReconcileAsync(ct));
        g.MapGet("/audit-logs", ([AsParameters] AuditFilter f, AdminQueries q, CancellationToken ct) => q.AuditLogsAsync(f, ct));

        g.MapGet("/users", async ([AsParameters] PageRequest p, string? role, UserManager<ApplicationUser> users, BankDbContext db, CancellationToken ct) =>
        {
            var q = users.Users.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(role))
            {
                var ids = (await users.GetUsersInRoleAsync(role)).Select(u => u.Id).ToList();
                q = q.Where(u => ids.Contains(u.Id));
            }
            var page = await q.OrderByDescending(u => u.CreatedAt).ToPagedAsync(p, ct);
            var items = new List<UserDto>();
            foreach (var u in page.Items) items.Add(await ToDtoAsync(u, users));
            return new PagedResult<UserDto>(items, page.Page, page.PageSize, page.TotalCount);
        });

        g.MapPost("/users", async (CreateStaffRequest r, UserManager<ApplicationUser> users, AuditWriter audit, BankDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = new ApplicationUser
            {
                Id = Guid.CreateVersion7(), UserName = r.Email.Trim().ToLowerInvariant(), Email = r.Email.Trim().ToLowerInvariant(),
                EmailConfirmed = true, DisplayName = r.DisplayName.Trim(), CreatedAt = clock.GetUtcNow(),
            };
            var result = await users.CreateAsync(user, r.Password);
            if (!result.Succeeded)
                throw new RequestValidationException(new Dictionary<string, string[]> { ["user"] = result.Errors.Select(e => e.Description).ToArray() });
            await users.AddToRoleAsync(user, r.Role);
            audit.Record("admin.staff_created", "User", user.Id, new { user.Email, r.Role });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/admin/users/{user.Id}", await ToDtoAsync(user, users));
        });

        g.MapPut("/users/{id:guid}/roles", async (Guid id, SetRolesRequest r, UserManager<ApplicationUser> users, Application.Abstractions.ICurrentUser me,
            AuditWriter audit, BankDbContext db, CancellationToken ct) =>
        {
            if (r.Roles.Any(x => !Roles.All.Contains(x)))
                throw RequestValidationException.For("roles", $"Roles must be among: {string.Join(", ", Roles.All)}.");
            if (id == me.UserId && !r.Roles.Contains(Roles.Admin))
                throw new DigitalBank.Domain.Common.DomainException("validation_failed", "Administrators cannot remove their own Admin role.");
            var user = await users.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("User");
            var current = await users.GetRolesAsync(user);
            await users.RemoveFromRolesAsync(user, current.Except(r.Roles));
            await users.AddToRolesAsync(user, r.Roles.Except(current));
            await users.UpdateSecurityStampAsync(user); // forces re-authentication with new roles
            audit.Record("admin.roles_changed", "User", user.Id, new { from = current, to = r.Roles });
            await db.SaveChangesAsync(ct);
            return await ToDtoAsync(user, users);
        });

        g.MapPost("/users/{id:guid}/lock", (Guid id, UserManager<ApplicationUser> users, Application.Abstractions.ICurrentUser me, AuditWriter audit, BankDbContext db, CancellationToken ct) =>
            SetLockAsync(id, true, users, me, audit, db, ct));
        g.MapPost("/users/{id:guid}/unlock", (Guid id, UserManager<ApplicationUser> users, Application.Abstractions.ICurrentUser me, AuditWriter audit, BankDbContext db, CancellationToken ct) =>
            SetLockAsync(id, false, users, me, audit, db, ct));
    }

    private static async Task<UserDto> SetLockAsync(Guid id, bool locked, UserManager<ApplicationUser> users, Application.Abstractions.ICurrentUser me,
        AuditWriter audit, BankDbContext db, CancellationToken ct)
    {
        if (id == me.UserId) throw new DigitalBank.Domain.Common.DomainException("validation_failed", "You cannot lock your own account.");
        var user = await users.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("User");
        await users.SetLockoutEnabledAsync(user, true);
        await users.SetLockoutEndDateAsync(user, locked ? DateTimeOffset.MaxValue : null);
        if (!locked) await users.ResetAccessFailedCountAsync(user);
        await users.UpdateSecurityStampAsync(user); // ends existing sessions
        audit.Record(locked ? "admin.user_locked" : "admin.user_unlocked", "User", user.Id);
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(user, users);
    }

    private static async Task<UserDto> ToDtoAsync(ApplicationUser u, UserManager<ApplicationUser> users) =>
        new(u.Id, u.Email!, u.DisplayName, (await users.GetRolesAsync(u)).ToList(),
            u.LockoutEnd is { } end && end > DateTimeOffset.UtcNow, u.CreatedAt, u.LastLoginAt);
}

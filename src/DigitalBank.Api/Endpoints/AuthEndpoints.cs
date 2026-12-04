using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Notifications;
using DigitalBank.Infrastructure.Identity;
using DigitalBank.Infrastructure.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Api.Endpoints;

public sealed record RegisterRequest(
    [property: Required, EmailAddress, StringLength(256)] string Email,
    [property: Required, StringLength(128, MinimumLength = 12)] string Password,
    [property: Required, StringLength(60, MinimumLength = 1)] string FirstName,
    [property: Required, StringLength(60, MinimumLength = 1)] string LastName);

public sealed record LoginRequest([property: Required, EmailAddress] string Email, [property: Required] string Password);

public sealed record ForgotPasswordRequest([property: Required, EmailAddress] string Email);

public sealed record ResetPasswordRequest(
    [property: Required, EmailAddress] string Email,
    [property: Required] string Token,
    [property: Required, StringLength(128, MinimumLength = 12)] string NewPassword);

public sealed record ChangePasswordRequest(
    [property: Required] string CurrentPassword,
    [property: Required, StringLength(128, MinimumLength = 12)] string NewPassword);

public sealed record MeResponse(Guid UserId, string Email, string DisplayName, IReadOnlyList<string> Roles, Guid? CustomerId);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        // Issues the antiforgery request token in a JS-readable cookie; the SPA echoes it in X-XSRF-TOKEN.
        auth.MapGet("/csrf", (HttpContext ctx, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(ctx);
            ctx.Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
            {
                HttpOnly = false, SameSite = SameSiteMode.Strict, Secure = ctx.Request.IsHttps, Path = "/",
            });
            return Results.Ok(new { token = tokens.RequestToken });
        });

        auth.MapPost("/register", RegisterAsync).RequireRateLimiting("auth");
        auth.MapPost("/login", LoginAsync).RequireRateLimiting("auth");
        auth.MapPost("/logout", async (SignInManager<ApplicationUser> signIn, AuditWriter audit, BankDbContext db, ICurrentUser user) =>
        {
            audit.Record("auth.logout", "User", user.UserId);
            await db.SaveChangesAsync();
            await signIn.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapPost("/forgot-password", ForgotPasswordAsync).RequireRateLimiting("auth");
        auth.MapPost("/reset-password", ResetPasswordAsync).RequireRateLimiting("auth");
        auth.MapPost("/change-password", ChangePasswordAsync).RequireAuthorization().RequireRateLimiting("auth");
        auth.MapGet("/me", MeAsync).RequireAuthorization();
    }

    private static async Task<IResult> RegisterAsync(RegisterRequest r, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        CustomerService customers, Notifier notifier, BankDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        if (await users.FindByEmailAsync(email) is not null)
        {
            // Do not reveal that the address is registered; tell its owner instead.
            notifier.Email(email, "Registration attempt", "Someone tried to register a new profile with your email address. " +
                "If this was you, sign in or reset your password instead.");
            await db.SaveChangesAsync(ct);
            return Results.Accepted(value: new { message = "If the email can be registered, your profile has been created. Check your inbox." });
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(), UserName = email, Email = email, DisplayName = $"{r.FirstName.Trim()} {r.LastName.Trim()}",
            CreatedAt = clock.GetUtcNow(),
        };
        var created = await users.CreateAsync(user, r.Password);
        if (!created.Succeeded)
            throw new RequestValidationException(new Dictionary<string, string[]> { ["password"] = created.Errors.Select(e => e.Description).ToArray() });
        await users.AddToRoleAsync(user, Roles.Customer);
        await customers.CreateForNewUserAsync(user.Id, r.FirstName, r.LastName, email, ct);
        await tx.CommitAsync(ct);

        await signIn.SignInAsync(user, isPersistent: false);
        return Results.Created("/api/auth/me", new { userId = user.Id });
    }

    private static async Task<IResult> LoginAsync(LoginRequest r, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        AuditWriter audit, BankDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(r.Email.Trim());
        if (user is null)
        {
            audit.Record("auth.login_failed", "User", null, new { reason = "unknown_email" });
            await db.SaveChangesAsync(ct);
            return InvalidCredentials();
        }

        var result = await signIn.PasswordSignInAsync(user, r.Password, isPersistent: false, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            audit.Record("auth.locked_out", "User", user.Id, actorOverride: user.Id);
            await db.SaveChangesAsync(ct);
            return Results.Problem(statusCode: 423, title: "Account locked",
                detail: "Too many failed attempts. Try again later or reset your password.",
                extensions: new Dictionary<string, object?> { ["code"] = "account_locked" });
        }
        if (!result.Succeeded)
        {
            audit.Record("auth.login_failed", "User", user.Id, new { reason = "bad_password" }, actorOverride: user.Id);
            await db.SaveChangesAsync(ct);
            return InvalidCredentials();
        }

        // Direct column update: UserManager.UpdateAsync would check the concurrency stamp and fail when the same user
        // signs in from two places at once.
        var now = clock.GetUtcNow();
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastLoginAt, now), ct);
        audit.Record("auth.login", "User", user.Id, actorOverride: user.Id);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static IResult InvalidCredentials() => Results.Problem(statusCode: 401, title: "Sign-in failed",
        detail: "Email or password is incorrect.", extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" });

    /// <summary>Always 202 so the endpoint cannot be used to discover registered emails.</summary>
    private static async Task<IResult> ForgotPasswordAsync(ForgotPasswordRequest r, UserManager<ApplicationUser> users, Notifier notifier,
        AuditWriter audit, BankDbContext db, IConfiguration config, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(r.Email.Trim());
        if (user is not null)
        {
            var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await users.GeneratePasswordResetTokenAsync(user)));
            var baseUrl = config["App:PublicBaseUrl"]?.TrimEnd('/') ?? "http://localhost:5173";
            var link = $"{baseUrl}/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={token}";
            notifier.Email(user.Email!, "Reset your password",
                $"Use the link below to choose a new password. It expires in 30 minutes and can be used once.\n\n{link}\n\n" +
                "If you did not request this, ignore this message.");
            audit.Record("auth.password_reset_requested", "User", user.Id, actorOverride: user.Id);
            await db.SaveChangesAsync(ct);
        }
        return Results.Accepted(value: new { message = "If the email is registered, a reset link has been sent." });
    }

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest r, UserManager<ApplicationUser> users, Notifier notifier,
        AuditWriter audit, BankDbContext db, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(r.Email.Trim());
        string decoded;
        try { decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(r.Token)); }
        catch (FormatException) { decoded = ""; }
        var result = user is null ? IdentityResult.Failed() : await users.ResetPasswordAsync(user, decoded, r.NewPassword);
        if (!result.Succeeded)
        {
            var passwordErrors = result.Errors.Where(e => e.Code.StartsWith("Password", StringComparison.Ordinal)).Select(e => e.Description).ToArray();
            if (passwordErrors.Length > 0)
                throw new RequestValidationException(new Dictionary<string, string[]> { ["newPassword"] = passwordErrors });
            return Results.Problem(statusCode: 400, title: "Reset failed", detail: "The reset link is invalid or has expired.",
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_reset_token" });
        }
        await users.ResetAccessFailedCountAsync(user!);
        await users.SetLockoutEndDateAsync(user!, null);
        audit.Record("auth.password_reset", "User", user!.Id, actorOverride: user.Id);
        notifier.Email(user.Email!, "Your password was changed", "Your password was reset. If this was not you, contact the bank immediately.");
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangePasswordAsync(ChangePasswordRequest r, UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn, ICurrentUser current, AuditWriter audit, BankDbContext db, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(current.UserId.ToString()) ?? throw new NotFoundException("User");
        var result = await users.ChangePasswordAsync(user, r.CurrentPassword, r.NewPassword);
        if (!result.Succeeded)
            throw new RequestValidationException(new Dictionary<string, string[]> { ["newPassword"] = result.Errors.Select(e => e.Description).ToArray() });
        await signIn.RefreshSignInAsync(user);
        audit.Record("auth.password_changed", "User", user.Id);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<MeResponse> MeAsync(ClaimsPrincipal principal, UserManager<ApplicationUser> users, ICurrentUser current,
        BankDbContext db, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(current.UserId.ToString()) ?? throw new NotFoundException("User");
        var roles = await users.GetRolesAsync(user);
        var customerId = await db.Customers.Where(c => c.UserId == user.Id).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
        return new MeResponse(user.Id, user.Email!, user.DisplayName, roles.ToList(), customerId);
    }
}

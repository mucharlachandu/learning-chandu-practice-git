using System.ComponentModel.DataAnnotations;
using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Common;
using DigitalBank.Application.Notifications;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Customers;

public sealed record AddressDto(
    [property: Required, StringLength(100)] string Line1,
    [property: StringLength(100)] string? Line2,
    [property: Required, StringLength(60)] string City,
    [property: Required, StringLength(60)] string State,
    [property: Required, RegularExpression(@"^[A-Za-z0-9 \-]{3,10}$")] string PostalCode,
    [property: Required, RegularExpression("^[A-Z]{2}$")] string Country);

public sealed record CustomerDto(
    Guid Id, string FirstName, string LastName, string Email, string? Phone, DateOnly? DateOfBirth, AddressDto? Address,
    CustomerStatus Status, KycStatus KycStatus, string? GovernmentIdLast4, DateTimeOffset? KycCheckedAt, DateTimeOffset CreatedAt);

public sealed record UpdateProfileRequest(
    [property: Required, StringLength(60, MinimumLength = 1)] string FirstName,
    [property: Required, StringLength(60, MinimumLength = 1)] string LastName,
    [property: RegularExpression(@"^\+?[0-9 \-()]{7,20}$")] string? Phone,
    AddressDto? Address);

public sealed record VerifyIdentityRequest(
    [property: Required] DateOnly DateOfBirth,
    [property: Required, StringLength(20, MinimumLength = 6)] string GovernmentIdNumber);

public sealed record VerificationResultDto(bool Verified, string? Reason, CustomerDto Customer);

public sealed record ChangeCustomerStatusRequest(
    [property: Required] CustomerStatus Status,
    [property: Required, StringLength(300, MinimumLength = 3)] string Reason);

public sealed record CustomerSearch(string? Query, CustomerStatus? Status, int Page = 1, int PageSize = 20) : PageRequest(Page, PageSize);

public sealed class CustomerService(IBankDbContext db, ICurrentUser user, AuditWriter audit, Notifier notifier, TimeProvider clock)
{
    public async Task<Customer> CreateForNewUserAsync(Guid userId, string firstName, string lastName, string email, CancellationToken ct)
    {
        var customer = Customer.Register(userId, firstName, lastName, email, clock.GetUtcNow());
        db.Customers.Add(customer);
        audit.Record("customer.registered", "Customer", customer.Id, actorOverride: userId);
        notifier.Notify(userId, customer.Email, NotificationCategory.Account, "Welcome",
            $"Hi {customer.FirstName}, your profile has been created. Complete identity verification to open accounts.");
        await db.SaveChangesAsync(ct);
        return customer;
    }

    /// <summary>The caller's customer profile (tracked). Throws 404 when the user has no profile (e.g. staff).</summary>
    public async Task<Customer> GetCurrentAsync(CancellationToken ct) =>
        await db.Customers.SingleOrDefaultAsync(c => c.UserId == user.UserId, ct) ?? throw new NotFoundException("Customer profile");

    public async Task<Guid?> GetCurrentIdAsync(CancellationToken ct) =>
        await db.Customers.Where(c => c.UserId == user.UserId).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);

    public async Task<CustomerDto> GetMineAsync(CancellationToken ct) => ToDto(await GetCurrentAsync(ct));

    public async Task<CustomerDto> UpdateMineAsync(UpdateProfileRequest request, CancellationToken ct)
    {
        var customer = await GetCurrentAsync(ct);
        customer.UpdateContact(request.FirstName, request.LastName, request.Phone, ToAddress(request.Address), clock.GetUtcNow());
        audit.Record("customer.profile_updated", "Customer", customer.Id);
        await db.SaveChangesAsync(ct);
        return ToDto(customer);
    }

    public async Task<VerificationResultDto> VerifyMineAsync(VerifyIdentityRequest request, CancellationToken ct)
    {
        var customer = await GetCurrentAsync(ct);
        var outcome = customer.SubmitIdentityVerification(request.DateOfBirth, request.GovernmentIdNumber, clock.GetUtcNow());
        audit.Record(outcome.Verified ? "customer.kyc_verified" : "customer.kyc_rejected", "Customer", customer.Id,
            new { customer.KycReference, outcome.Reason });
        notifier.Notify(user.UserId, customer.Email, NotificationCategory.Security,
            outcome.Verified ? "Identity verified" : "Identity verification unsuccessful",
            outcome.Verified ? "Your identity has been verified. You can now open accounts." : $"We could not verify your identity: {outcome.Reason}");
        await db.SaveChangesAsync(ct);
        return new VerificationResultDto(outcome.Verified, outcome.Reason, ToDto(customer));
    }

    // ---- Staff ----

    public async Task<PagedResult<CustomerDto>> SearchAsync(CustomerSearch search, CancellationToken ct)
    {
        var query = db.Customers.AsNoTracking();
        if (search.Status is { } status) query = query.Where(c => c.Status == status);
        if (!string.IsNullOrWhiteSpace(search.Query))
        {
            var term = search.Query.Trim().ToLowerInvariant();
            query = query.Where(c => (c.FirstName + " " + c.LastName).ToLower().Contains(term) || c.Email.Contains(term));
        }
        var page = await query.OrderByDescending(c => c.CreatedAt).ToPagedAsync(search, ct);
        return new PagedResult<CustomerDto>(page.Items.Select(ToDto).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<CustomerDto> GetAsync(Guid id, CancellationToken ct) =>
        ToDto(await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Customer"));

    public async Task<CustomerDto> ChangeStatusAsync(Guid id, ChangeCustomerStatusRequest request, CancellationToken ct)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Customer");
        var previous = customer.Status;
        customer.ChangeStatus(request.Status, clock.GetUtcNow());
        audit.Record("customer.status_changed", "Customer", customer.Id, new { from = previous, to = request.Status, request.Reason });
        notifier.Notify(customer.UserId, customer.Email, NotificationCategory.Account, "Profile status changed",
            $"Your customer profile status is now {request.Status}.");
        await db.SaveChangesAsync(ct);
        return ToDto(customer);
    }

    internal static Address? ToAddress(AddressDto? a) =>
        a is null ? null : new Address(a.Line1.Trim(), string.IsNullOrWhiteSpace(a.Line2) ? null : a.Line2.Trim(), a.City.Trim(),
            a.State.Trim(), a.PostalCode.Trim(), a.Country);

    public static CustomerDto ToDto(Customer c) => new(c.Id, c.FirstName, c.LastName, c.Email, c.Phone, c.DateOfBirth,
        c.Address is { } a ? new AddressDto(a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.Country) : null,
        c.Status, c.KycStatus, c.GovernmentIdLast4, c.KycCheckedAt, c.CreatedAt);
}

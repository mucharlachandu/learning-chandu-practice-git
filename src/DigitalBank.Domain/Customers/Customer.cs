using DigitalBank.Domain.Common;

namespace DigitalBank.Domain.Customers;

public enum CustomerStatus { PendingVerification, Active, Suspended, Closed }

public enum KycStatus { NotStarted, Verified, Rejected }

public sealed record Address(string Line1, string? Line2, string City, string State, string PostalCode, string Country);

public sealed class Customer
{
    public const int MinimumAge = 18;

    private Customer() { } // EF Core

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string FirstName { get; private set; } = null!;
    public string LastName { get; private set; } = null!;
    public string Email { get; private set; } = null!;
    public string? Phone { get; private set; }
    public DateOnly? DateOfBirth { get; private set; }
    public Address? Address { get; private set; }
    public CustomerStatus Status { get; private set; }
    public KycStatus KycStatus { get; private set; }

    /// <summary>Only the last four digits of the (synthetic) government id are kept.</summary>
    public string? GovernmentIdLast4 { get; private set; }
    public string? KycReference { get; private set; }
    public DateTimeOffset? KycCheckedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public string FullName => $"{FirstName} {LastName}";

    public static Customer Register(Guid userId, string firstName, string lastName, string email, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        FirstName = firstName.Trim(),
        LastName = lastName.Trim(),
        Email = email.Trim().ToLowerInvariant(),
        Status = CustomerStatus.PendingVerification,
        KycStatus = KycStatus.NotStarted,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void UpdateContact(string firstName, string lastName, string? phone, Address? address, DateTimeOffset now)
    {
        EnsureNotClosed();
        FirstName = firstName.Trim();
        LastName = lastName.Trim();
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        Address = address;
        UpdatedAt = now;
    }

    /// <summary>
    /// Simulated identity verification. Deterministic rules so tests and demos are predictable:
    /// the applicant must be at least 18, have an address, and a government id that does not end in "0000"
    /// (that suffix simulates a failed bureau match).
    /// </summary>
    public KycOutcome SubmitIdentityVerification(DateOnly dateOfBirth, string governmentIdNumber, DateTimeOffset now)
    {
        EnsureNotClosed();
        if (KycStatus == KycStatus.Verified)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, "Identity is already verified.");
        var digits = new string(governmentIdNumber.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length < 6)
            throw new DomainException(ErrorCodes.ValidationFailed, "Government id must contain at least 6 digits.");

        DateOfBirth = dateOfBirth;
        GovernmentIdLast4 = digits[^4..];
        KycCheckedAt = now;
        KycReference = $"KYC-{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        UpdatedAt = now;

        string? reason = null;
        if (AgeOn(DateOnly.FromDateTime(now.UtcDateTime)) < MinimumAge) reason = "Applicant must be at least 18 years old.";
        else if (Address is null) reason = "A residential address is required before verification.";
        else if (digits.EndsWith("0000", StringComparison.Ordinal)) reason = "Identity could not be matched (simulated bureau result).";

        if (reason is null)
        {
            KycStatus = KycStatus.Verified;
            if (Status == CustomerStatus.PendingVerification) Status = CustomerStatus.Active;
            return new KycOutcome(true, null);
        }
        KycStatus = KycStatus.Rejected;
        return new KycOutcome(false, reason);
    }

    public void ChangeStatus(CustomerStatus target, DateTimeOffset now)
    {
        var allowed = (Status, target) switch
        {
            (CustomerStatus.Active, CustomerStatus.Suspended) => true,
            (CustomerStatus.Suspended, CustomerStatus.Active) => KycStatus == KycStatus.Verified,
            (CustomerStatus.PendingVerification, CustomerStatus.Suspended) => true,
            (not CustomerStatus.Closed, CustomerStatus.Closed) => true,
            _ => false,
        };
        if (!allowed)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, $"Cannot change customer status from {Status} to {target}.");
        Status = target;
        UpdatedAt = now;
    }

    public void EnsureActive()
    {
        if (Status != CustomerStatus.Active)
            throw new DomainException(ErrorCodes.CustomerNotActive,
                Status == CustomerStatus.PendingVerification
                    ? "Complete identity verification before using this feature."
                    : $"Customer is {Status}.");
    }

    public int AgeOn(DateOnly date)
    {
        if (DateOfBirth is not { } dob) return 0;
        var age = date.Year - dob.Year;
        if (dob > date.AddYears(-age)) age--;
        return age;
    }

    private void EnsureNotClosed()
    {
        if (Status == CustomerStatus.Closed)
            throw new DomainException(ErrorCodes.InvalidStatusTransition, "Customer is closed.");
    }
}

public sealed record KycOutcome(bool Verified, string? Reason);

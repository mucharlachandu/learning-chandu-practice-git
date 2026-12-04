using DigitalBank.Domain.Common;

namespace DigitalBank.Application.Common;

/// <summary>Resource missing — or belongs to someone else (we return 404, not 403, to avoid revealing existence).</summary>
public sealed class NotFoundException(string resource) : DomainException("not_found", $"{resource} was not found.");

public sealed class ConflictException(string code, string message) : DomainException(code, message);

public sealed class ForbiddenException(string message) : DomainException("forbidden", message);

public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : DomainException(ErrorCodes.ValidationFailed, "One or more validation errors occurred.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;

    public static RequestValidationException For(string field, string message) => new(new Dictionary<string, string[]> { [field] = [message] });
}

using System.ComponentModel.DataAnnotations;
using DigitalBank.Application.Common;

namespace DigitalBank.Api.Infrastructure;

/// <summary>Validates DataAnnotations on every request-body argument before the endpoint runs.</summary>
public sealed class ValidationFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var argument in context.Arguments)
        {
            if (argument is null || argument.GetType().Namespace?.StartsWith("DigitalBank.", StringComparison.Ordinal) != true) continue;
            var results = new List<ValidationResult>();
            if (!Validator.TryValidateObject(argument, new ValidationContext(argument), results, validateAllProperties: true))
            {
                var errors = results
                    .SelectMany(r => (r.MemberNames.Any() ? r.MemberNames : [""]).Select(m => (Member: Camel(m), r.ErrorMessage ?? "Invalid value.")))
                    .GroupBy(x => x.Member).ToDictionary(g => g.Key, g => g.Select(x => x.Item2).ToArray());
                throw new RequestValidationException(errors);
            }
        }
        return await next(context);
    }

    private static string Camel(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s[1..];
}

public static class IdempotencyKey
{
    public const string Header = "Idempotency-Key";

    /// <summary>Reads and validates the mandatory Idempotency-Key header (8–64 chars of [A-Za-z0-9_-]).</summary>
    public static string Require(HttpRequest request)
    {
        var key = request.Headers[Header].ToString();
        if (key.Length is < 8 or > 64 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw RequestValidationException.For(Header, "An Idempotency-Key header of 8-64 characters [A-Za-z0-9_-] is required.");
        return key;
    }
}

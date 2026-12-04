using DigitalBank.Application.Common;
using DigitalBank.Domain.Common;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DigitalBank.Api.Infrastructure;

/// <summary>
/// Converts exceptions into RFC 9457 problem details with a stable <c>code</c> extension.
/// Internal details are logged, never returned to the client.
/// </summary>
public sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problems, ILogger<ProblemDetailsExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, code, title, detail) = exception switch
        {
            RequestValidationException => (400, ErrorCodes.ValidationFailed, "Validation failed", exception.Message),
            NotFoundException e => (404, e.Code, "Not found", e.Message),
            ForbiddenException e => (403, e.Code, "Forbidden", e.Message),
            ConflictException e => (409, e.Code, "Conflict", e.Message),
            DomainException { Code: ErrorCodes.ValidationFailed } e => (400, e.Code, "Validation failed", e.Message),
            DomainException e => (422, e.Code, "Business rule violated", e.Message),
            DbUpdateConcurrencyException => (409, "concurrency_conflict", "Conflict", "The resource was changed by another request. Reload and try again."),
            DbUpdateException { InnerException: PostgresException { SqlState: "23514" or "23000" or "23505" } } =>
                (409, "integrity_violation", "Conflict", "The request conflicts with a data-integrity rule."),
            AntiforgeryValidationException => (400, "csrf_invalid", "Invalid request token", "Refresh the page and try again."),
            BadHttpRequestException e => (e.StatusCode, "bad_request", "Bad request", "The request could not be read."),
            OperationCanceledException when context.RequestAborted.IsCancellationRequested => (499, "cancelled", "Request cancelled", null),
            _ => (500, "internal_error", "Unexpected error", "An unexpected error occurred. Use the trace id when contacting support."),
        };

        if (status >= 500) logger.LogError(exception, "Unhandled exception");
        else if (status == 409 && code == "integrity_violation") logger.LogWarning(exception, "Database integrity rule rejected a write");
        else logger.LogInformation("Request failed with {Status} {Code}: {Message}", status, code, exception.Message);

        context.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Type = $"https://httpstatuses.io/{status}" };
        problem.Extensions["code"] = code;
        if (exception is RequestValidationException v) problem.Extensions["errors"] = v.Errors;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem, Exception = exception });
    }
}

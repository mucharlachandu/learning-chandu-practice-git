using System.Security.Claims;
using DigitalBank.Application.Abstractions;
using Microsoft.AspNetCore.Http;

namespace DigitalBank.Infrastructure.Identity;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser, IRequestContext
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public Guid UserId =>
        Guid.TryParse(Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : throw new InvalidOperationException("No authenticated user.");

    public string? Email => Principal?.FindFirstValue(ClaimTypes.Email);

    public bool IsInRole(string role) => Principal?.IsInRole(role) ?? false;

    public string? CorrelationId => accessor.HttpContext?.TraceIdentifier;

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}

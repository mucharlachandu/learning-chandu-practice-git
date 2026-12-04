using System.Text.Json;
using DigitalBank.Application.Abstractions;
using DigitalBank.Domain.Audit;

namespace DigitalBank.Application.Common;

/// <summary>
/// Adds audit records to the current unit of work, so they commit (or roll back) atomically with the change they describe.
/// </summary>
public sealed class AuditWriter(IBankDbContext db, ICurrentUser user, IRequestContext request, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Record(string action, string entityType, object? entityId, object? details = null, Guid? actorOverride = null)
    {
        Guid? actor = actorOverride;
        if (actor is null) { try { actor = user.UserId; } catch (InvalidOperationException) { actor = null; } }
        db.AuditLogs.Add(AuditLog.Create(actor, action, entityType, entityId?.ToString(),
            details is null ? null : JsonSerializer.Serialize(details, Json),
            request.CorrelationId, request.IpAddress, clock.GetUtcNow()));
    }
}

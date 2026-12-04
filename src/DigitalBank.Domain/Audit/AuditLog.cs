namespace DigitalBank.Domain.Audit;

/// <summary>Append-only audit record. The database rejects updates and deletes on this table.</summary>
public sealed class AuditLog
{
    private AuditLog() { }

    public long Id { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public string Action { get; private set; } = null!;
    public string EntityType { get; private set; } = null!;
    public string? EntityId { get; private set; }
    public string? Details { get; private set; }
    public string? CorrelationId { get; private set; }
    public string? IpAddress { get; private set; }

    public static AuditLog Create(Guid? actor, string action, string entityType, string? entityId, string? details,
        string? correlationId, string? ipAddress, DateTimeOffset now) => new()
    {
        OccurredAt = now, ActorUserId = actor, Action = action, EntityType = entityType, EntityId = entityId,
        Details = details, CorrelationId = correlationId, IpAddress = ipAddress,
    };
}

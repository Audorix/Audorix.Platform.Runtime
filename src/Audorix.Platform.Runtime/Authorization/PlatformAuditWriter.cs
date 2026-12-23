using System.Text.Json;
using Audorix.Platform.Api.Persistence;

namespace Audorix.Platform.Api.Authorization;

public sealed record PlatformAuditEvent(Guid? ActorUserId, Guid? TenantId, string Action, string TargetType,
    string TargetId, string DetailsJson, DateTimeOffset? CreatedUtc = null);

/// <summary>Appends an audit event through host-owned persistence. Writes participate in an existing scoped EF transaction.</summary>
public interface IPlatformAuditWriter
{
    Task WriteAsync(PlatformAuditEvent auditEvent, CancellationToken cancellationToken);

    Task WriteAsync(Guid? actorUserId, Guid? tenantId, string action, string targetType, string targetId,
        object details, CancellationToken cancellationToken) =>
        WriteAsync(new PlatformAuditEvent(actorUserId, tenantId, action, targetType, targetId,
            JsonSerializer.Serialize(details)), cancellationToken);
}

internal sealed class EfPlatformAuditWriter(PlatformDbContext db) : IPlatformAuditWriter
{
    public async Task WriteAsync(PlatformAuditEvent auditEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        if (string.IsNullOrWhiteSpace(auditEvent.Action) || string.IsNullOrWhiteSpace(auditEvent.TargetType) ||
            string.IsNullOrWhiteSpace(auditEvent.TargetId))
            throw new ArgumentException("Audit action, target type, and target ID are required.", nameof(auditEvent));

        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(), ActorUserId = auditEvent.ActorUserId, TenantId = auditEvent.TenantId,
            Action = auditEvent.Action, TargetType = auditEvent.TargetType, TargetId = auditEvent.TargetId,
            DetailsJson = auditEvent.DetailsJson, CreatedUtc = auditEvent.CreatedUtc ?? DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}

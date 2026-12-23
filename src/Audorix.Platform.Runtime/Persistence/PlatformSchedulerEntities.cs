namespace Audorix.Platform.Api.Persistence;

/// <summary>Tenant-aware one-time or fixed-interval schedule. Payloads contain identifiers, never credentials or file contents.</summary>
public sealed class PlatformScheduledJobEntity
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string WorkType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public bool IsRecurring { get; set; }
    public int? IntervalMinutes { get; set; }
    public DateTimeOffset NextRunUtc { get; set; }
    public DateTimeOffset? LastRunUtc { get; set; }
    public bool IsEnabled { get; set; } = true;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One dispatch occurrence for a recurring schedule. Queue state is read from the linked durable work item.</summary>
public sealed class PlatformScheduledJobExecutionEntity
{
    public Guid Id { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid WorkItemId { get; set; }
    public DateTimeOffset ScheduledForUtc { get; set; }
    public DateTimeOffset EnqueuedUtc { get; set; } = DateTimeOffset.UtcNow;
}

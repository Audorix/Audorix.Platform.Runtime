namespace Audorix.Platform.Api.Features;

public sealed class FeaturePolicyEntity
{
    public Guid Id { get; set; }
    public string ScopeKey { get; set; } = "platform";
    public Guid? TenantId { get; set; }
    public string TargetType { get; set; } = "feature";
    public string TargetId { get; set; } = string.Empty;
    public bool? Visible { get; set; }
    public bool? Enabled { get; set; }
    public DateTimeOffset ChangedUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid ChangedByUserId { get; set; }
}

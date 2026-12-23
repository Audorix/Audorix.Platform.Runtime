namespace Audorix.Platform.Api.Persistence;

public sealed class PlatformTenantAuthProviderEntity
{
    public Guid TenantId { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public DateTimeOffset ChangedUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid ChangedByUserId { get; set; }
}

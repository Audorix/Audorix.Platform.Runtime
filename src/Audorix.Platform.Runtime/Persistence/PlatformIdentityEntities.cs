using Microsoft.AspNetCore.Identity;

namespace Audorix.Platform.Api.Persistence;

public sealed class PlatformUser : IdentityUser<Guid>
{
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string DisplayName { get; set; } = string.Empty;
    public string PreferredLanguage { get; set; } = "en";
    public string TimeZoneId { get; set; } = "UTC";
    public string ThemeMode { get; set; } = "system";
    public string? AvatarUrl { get; set; }
    public string? WebsiteUrl { get; set; }
    public string? GitHubUrl { get; set; }
    public string? LinkedInUrl { get; set; }
}

public sealed class PlatformRole : IdentityRole<Guid>
{
    public bool IsProtected { get; set; }
}

public sealed class PlatformTenantEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid CreatedByUserId { get; set; }
}

public sealed class PlatformTenantMembershipEntity
{
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset JoinedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformTenantInvitationEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid? InvitedByUserId { get; set; }
    public Guid? InvitedUserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; }
    public DateTime? AcceptedUtc { get; set; }
    public DateTime? RevokedUtc { get; set; }
}

public sealed class AccessGroupEntity
{
    public Guid Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid? TenantId { get; set; }
    public bool IsProtected { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GroupMembershipEntity
{
    public Guid GroupId { get; set; }
    public Guid UserId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset AddedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GroupRoleAssignmentEntity
{
    public Guid Id { get; set; }
    public Guid GroupId { get; set; }
    public Guid RoleId { get; set; }
    public Guid? TenantId { get; set; }
    public string AssignmentScopeKey { get; set; } = "platform";
    public DateTimeOffset AssignedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RolePermissionGrantEntity
{
    public Guid Id { get; set; }
    public Guid RoleId { get; set; }
    public string PermissionKey { get; set; } = string.Empty;
    public int Effect { get; set; }
    public int ScopeKind { get; set; }
    public Guid? TenantId { get; set; }
    public string? ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public string ScopeKey { get; set; } = string.Empty;
    public DateTimeOffset ChangedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AccessAuditRecord
{
    public Guid Id { get; set; }
    public Guid? ActorUserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string TargetType { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public Guid? TenantId { get; set; }
    public string DetailsJson { get; set; } = "{}";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformNotificationEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string? DeduplicationKey { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? TargetUrl { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadUtc { get; set; }
}

public enum SupportConversationStatus
{
    Open,
    InProgress,
    WaitingForCustomer,
    Closed
}

public sealed class SupportConversationEntity
{
    public Guid Id { get; set; }
    public Guid RequesterUserId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public SupportConversationStatus Status { get; set; } = SupportConversationStatus.Open;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FirstResponseDueUtc { get; set; }
    public DateTimeOffset? ResolutionDueUtc { get; set; }
    public DateTimeOffset? FirstResponseUtc { get; set; }
    public DateTimeOffset? FirstResponseBreachedUtc { get; set; }
    public DateTimeOffset? ResolutionBreachedUtc { get; set; }
}

public sealed class SupportMessageEntity
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid AuthorUserId { get; set; }
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SupportAttachmentEntity
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid StoredObjectId { get; set; }
    public Guid UploadedByUserId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long Length { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformSetupStateEntity
{
    public int Id { get; set; } = 1;
    public bool IsComplete { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
    public Guid? FirstAdministratorUserId { get; set; }
}

public sealed class PlatformSettingEntity
{
    public string Key { get; set; } = string.Empty;
    public string ValueJson { get; set; } = "null";
    public DateTimeOffset ChangedUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid ChangedByUserId { get; set; }
}

public sealed class StoredObjectEntity
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string ObjectKey { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long Length { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string MigrationState { get; set; } = "Current";
    public string? MigrationTargetProviderId { get; set; }
    public string? MigrationTargetObjectKey { get; set; }
    public string? MigrationSourceProviderId { get; set; }
    public string? MigrationSourceObjectKey { get; set; }
    public Guid? MigrationLeaseToken { get; set; }
    public DateTimeOffset? MigrationLeaseExpiresUtc { get; set; }
    public string? MigrationError { get; set; }
    public bool IsDeleting { get; set; }
    public string? FileName { get; set; }
    public string FolderPath { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformObjectStorageMigrationRunEntity
{
    public Guid Id { get; set; }
    public string TargetProviderId { get; set; } = string.Empty;
    public int BatchSize { get; set; } = 10;
    public string State { get; set; } = "Queued";
    public long Moved { get; set; }
    public long CleanupCompleted { get; set; }
    public long Failed { get; set; }
    public long Skipped { get; set; }
    public long Remaining { get; set; }
    public Guid WorkToken { get; set; }
    public Guid? QueueWorkItemId { get; set; }
    public Guid? LastCompletedWorkToken { get; set; }
    public Guid StartedByUserId { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedUtc { get; set; }
}

public sealed class PlatformFileFolderEntity
{
    public Guid TenantId { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public enum PlatformWorkState
{
    Queued,
    Processing,
    Succeeded,
    RetryScheduled,
    DeadLettered,
    Cancelled
}

public sealed class PlatformWorkItemEntity
{
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string WorkType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public PlatformWorkState State { get; set; } = PlatformWorkState.Queued;
    public int Attempt { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public DateTimeOffset EnqueuedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset AvailableUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LeaseExpiresUtc { get; set; }
    public Guid? LeaseToken { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
    public string? LastError { get; set; }
}

public sealed class PlatformAiUsageEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal? EstimatedCost { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformAiBudgetReservationEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public long EstimatedTokens { get; set; }
    public string State { get; set; } = "Reserved";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresUtc { get; set; }
}

public sealed class PlatformBillingEventEntity
{
    public Guid Id { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTimeOffset? EventCreatedUtc { get; set; }
    public DateTimeOffset ReceivedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ProcessedUtc { get; set; }
    public string State { get; set; } = "Queued";
    public string PayloadSha256 { get; set; } = string.Empty;
    public string ProtectedPayload { get; set; } = string.Empty;
}

using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Persistence;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options)
    : IdentityDbContext<PlatformUser, PlatformRole, Guid>(options)
{
    public DbSet<AccessGroupEntity> AccessGroups => Set<AccessGroupEntity>();
    public DbSet<GroupMembershipEntity> GroupMemberships => Set<GroupMembershipEntity>();
    public DbSet<GroupRoleAssignmentEntity> GroupRoleAssignments => Set<GroupRoleAssignmentEntity>();
    public DbSet<RolePermissionGrantEntity> RolePermissionGrants => Set<RolePermissionGrantEntity>();
    public DbSet<AccessAuditRecord> AccessAuditRecords => Set<AccessAuditRecord>();
    public DbSet<PlatformNotificationEntity> PlatformNotifications => Set<PlatformNotificationEntity>();
    public DbSet<SupportConversationEntity> SupportConversations => Set<SupportConversationEntity>();
    public DbSet<SupportMessageEntity> SupportMessages => Set<SupportMessageEntity>();
    public DbSet<SupportAttachmentEntity> SupportAttachments => Set<SupportAttachmentEntity>();
    public DbSet<PlatformSetupStateEntity> PlatformSetupStates => Set<PlatformSetupStateEntity>();
    public DbSet<PlatformSettingEntity> PlatformSettings => Set<PlatformSettingEntity>();
    public DbSet<StoredObjectEntity> StoredObjects => Set<StoredObjectEntity>();
    public DbSet<PlatformObjectStorageMigrationRunEntity> PlatformObjectStorageMigrationRuns => Set<PlatformObjectStorageMigrationRunEntity>();
    public DbSet<PlatformFileFolderEntity> PlatformFileFolders => Set<PlatformFileFolderEntity>();
    public DbSet<PlatformWorkItemEntity> PlatformWorkItems => Set<PlatformWorkItemEntity>();
    public DbSet<PlatformScheduledJobEntity> PlatformScheduledJobs => Set<PlatformScheduledJobEntity>();
    public DbSet<PlatformScheduledJobExecutionEntity> PlatformScheduledJobExecutions => Set<PlatformScheduledJobExecutionEntity>();
    public DbSet<PlatformAiUsageEntity> PlatformAiUsage => Set<PlatformAiUsageEntity>();
    public DbSet<PlatformAiBudgetReservationEntity> PlatformAiBudgetReservations => Set<PlatformAiBudgetReservationEntity>();
    public DbSet<PlatformBillingEventEntity> PlatformBillingEvents => Set<PlatformBillingEventEntity>();
    public DbSet<PlatformTenantEntity> PlatformTenants => Set<PlatformTenantEntity>();
    public DbSet<PlatformTenantMembershipEntity> PlatformTenantMemberships => Set<PlatformTenantMembershipEntity>();
    public DbSet<PlatformTenantInvitationEntity> PlatformTenantInvitations => Set<PlatformTenantInvitationEntity>();
    public DbSet<PlatformTenantAuthProviderEntity> PlatformTenantAuthProviders => Set<PlatformTenantAuthProviderEntity>();
    public DbSet<Audorix.Platform.Api.Features.FeaturePolicyEntity> FeaturePolicies => Set<Audorix.Platform.Api.Features.FeaturePolicyEntity>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<PlatformUser>(entity =>
        {
            entity.ToTable("PlatformUsers");
            entity.Property(user => user.IsActive).IsRequired();
            entity.Property(user => user.CreatedUtc).IsRequired();
            entity.Property(user => user.DisplayName).HasMaxLength(160).IsRequired();
            entity.Property(user => user.PreferredLanguage).HasMaxLength(2).IsRequired();
            entity.Property(user => user.TimeZoneId).HasMaxLength(100).IsRequired();
            entity.Property(user => user.ThemeMode).HasMaxLength(16).IsRequired();
            entity.Property(user => user.AvatarUrl).HasMaxLength(500);
            entity.Property(user => user.WebsiteUrl).HasMaxLength(500);
            entity.Property(user => user.GitHubUrl).HasMaxLength(500);
            entity.Property(user => user.LinkedInUrl).HasMaxLength(500);
        });
        builder.Entity<PlatformRole>(entity =>
        {
            entity.ToTable("PlatformRoles");
            entity.Property(role => role.IsProtected).IsRequired();
        });
        builder.Entity<PlatformTenantEntity>(entity =>
        {
            entity.ToTable("PlatformTenants");
            entity.HasKey(tenant => tenant.Id);
            entity.Property(tenant => tenant.Name).HasMaxLength(160).IsRequired();
            entity.Property(tenant => tenant.Slug).HasMaxLength(80).IsRequired();
            entity.HasIndex(tenant => tenant.Slug).IsUnique();
        });
        builder.Entity<PlatformTenantMembershipEntity>(entity =>
        {
            entity.ToTable("PlatformTenantMemberships");
            entity.HasKey(membership => new { membership.TenantId, membership.UserId });
            entity.HasOne<PlatformTenantEntity>().WithMany().HasForeignKey(membership => membership.TenantId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(membership => membership.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(membership => new { membership.UserId, membership.IsActive });
        });
        builder.Entity<PlatformTenantInvitationEntity>(entity =>
        {
            entity.ToTable("PlatformTenantInvitations");
            entity.HasKey(invitation => invitation.Id);
            entity.Property(invitation => invitation.Email).HasMaxLength(256).IsRequired();
            entity.Property(invitation => invitation.NormalizedEmail).HasMaxLength(256).IsRequired();
            entity.Property(invitation => invitation.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasOne<PlatformTenantEntity>().WithMany().HasForeignKey(invitation => invitation.TenantId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(invitation => invitation.InvitedByUserId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(invitation => invitation.InvitedUserId).OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(invitation => new { invitation.TenantId, invitation.NormalizedEmail })
                .IsUnique().HasFilter("\"AcceptedUtc\" IS NULL AND \"RevokedUtc\" IS NULL");
            entity.HasIndex(invitation => new { invitation.TenantId, invitation.ExpiresUtc });
        });
        builder.Entity<PlatformTenantAuthProviderEntity>(entity =>
        {
            entity.ToTable("PlatformTenantAuthProviders");
            entity.HasKey(item => new { item.TenantId, item.ProviderId });
            entity.Property(item => item.ProviderId).HasMaxLength(40).IsRequired();
            entity.HasOne<PlatformTenantEntity>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(item => item.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(item => new { item.ProviderId, item.IsEnabled });
        });
        builder.Entity<Audorix.Platform.Api.Features.FeaturePolicyEntity>(entity =>
        {
            entity.ToTable("FeaturePolicies");
            entity.HasKey(policy => policy.Id);
            entity.Property(policy => policy.ScopeKey).HasMaxLength(80).IsRequired();
            entity.Property(policy => policy.TargetType).HasMaxLength(16).IsRequired();
            entity.Property(policy => policy.TargetId).HasMaxLength(160).IsRequired();
            entity.HasIndex(policy => new { policy.ScopeKey, policy.TargetType, policy.TargetId }).IsUnique();
            entity.HasIndex(policy => new { policy.TenantId, policy.ChangedUtc });
        });
        builder.Entity<AccessGroupEntity>(entity =>
        {
            entity.ToTable("AccessGroups");
            entity.HasKey(group => group.Id);
            entity.Property(group => group.Key).HasMaxLength(100).IsRequired();
            entity.Property(group => group.Name).HasMaxLength(160).IsRequired();
            entity.HasIndex(group => group.Key).IsUnique().HasFilter("\"TenantId\" IS NULL");
            entity.HasIndex(group => new { group.TenantId, group.Key }).IsUnique().HasFilter("\"TenantId\" IS NOT NULL");
        });
        builder.Entity<GroupMembershipEntity>(entity =>
        {
            entity.ToTable("GroupMemberships");
            entity.HasKey(membership => new { membership.GroupId, membership.UserId });
            entity.HasOne<AccessGroupEntity>().WithMany().HasForeignKey(membership => membership.GroupId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<PlatformUser>().WithMany().HasForeignKey(membership => membership.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<GroupRoleAssignmentEntity>(entity =>
        {
            entity.ToTable("GroupRoleAssignments");
            entity.HasKey(assignment => assignment.Id);
            entity.Property(assignment => assignment.AssignmentScopeKey).HasMaxLength(100).IsRequired();
            entity.HasOne<AccessGroupEntity>().WithMany().HasForeignKey(assignment => assignment.GroupId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<PlatformRole>().WithMany().HasForeignKey(assignment => assignment.RoleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(assignment => new { assignment.GroupId, assignment.RoleId, assignment.AssignmentScopeKey }).IsUnique();
        });
        builder.Entity<RolePermissionGrantEntity>(entity =>
        {
            entity.ToTable("RolePermissionGrants");
            entity.HasKey(grant => grant.Id);
            entity.Property(grant => grant.PermissionKey).HasMaxLength(160).IsRequired();
            entity.Property(grant => grant.ScopeKey).HasMaxLength(500).IsRequired();
            entity.Property(grant => grant.ResourceType).HasMaxLength(100);
            entity.Property(grant => grant.ResourceId).HasMaxLength(200);
            entity.HasOne<PlatformRole>().WithMany().HasForeignKey(grant => grant.RoleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(grant => new { grant.RoleId, grant.PermissionKey, grant.ScopeKey }).IsUnique();
        });
        builder.Entity<AccessAuditRecord>(entity =>
        {
            entity.ToTable("AccessAuditRecords");
            entity.HasKey(record => record.Id);
            entity.Property(record => record.Action).HasMaxLength(120).IsRequired();
            entity.Property(record => record.TargetType).HasMaxLength(120).IsRequired();
            entity.Property(record => record.TargetId).HasMaxLength(200).IsRequired();
            entity.Property(record => record.DetailsJson).HasMaxLength(8000).IsRequired();
            entity.HasIndex(record => record.CreatedUtc);
            entity.HasIndex(record => new { record.TenantId, record.TargetType, record.TargetId });
        });
        builder.Entity<PlatformNotificationEntity>(entity =>
        {
            entity.ToTable("PlatformNotifications");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Kind).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Title).HasMaxLength(180).IsRequired();
            entity.Property(item => item.Body).HasMaxLength(1200).IsRequired();
            entity.Property(item => item.TargetUrl).HasMaxLength(500);
            entity.Property(item => item.DeduplicationKey).HasMaxLength(200);
            entity.HasIndex(item => item.DeduplicationKey).IsUnique();
            entity.HasIndex(item => new { item.UserId, item.CreatedUtc });
            entity.HasIndex(item => new { item.UserId, item.ReadUtc, item.CreatedUtc });
        });
        builder.Entity<SupportConversationEntity>(entity =>
        {
            entity.ToTable("SupportConversations");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Subject).HasMaxLength(180).IsRequired();
            entity.Property(item => item.Status).HasConversion<int>();
            entity.HasIndex(item => new { item.TenantId, item.Status, item.UpdatedUtc });
            entity.HasIndex(item => new { item.TenantId, item.FirstResponseDueUtc, item.FirstResponseUtc, item.FirstResponseBreachedUtc });
            entity.HasIndex(item => new { item.TenantId, item.ResolutionDueUtc, item.Status, item.ResolutionBreachedUtc });
            entity.HasIndex(item => new { item.RequesterUserId, item.UpdatedUtc });
            entity.HasIndex(item => new { item.AssignedToUserId, item.Status, item.UpdatedUtc });
        });
        builder.Entity<SupportMessageEntity>(entity =>
        {
            entity.ToTable("SupportMessages");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Body).HasMaxLength(8000).IsRequired();
            entity.HasIndex(item => new { item.ConversationId, item.CreatedUtc });
        });
        builder.Entity<SupportAttachmentEntity>(entity =>
        {
            entity.ToTable("SupportAttachments");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.FileName).HasMaxLength(180).IsRequired();
            entity.Property(item => item.ContentType).HasMaxLength(200).IsRequired();
            entity.HasOne<SupportConversationEntity>().WithMany().HasForeignKey(item => item.ConversationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(item => new { item.ConversationId, item.CreatedUtc });
            entity.HasIndex(item => item.StoredObjectId).IsUnique();
        });
        builder.Entity<PlatformSetupStateEntity>(entity =>
        {
            entity.ToTable("PlatformSetupState");
            entity.HasKey(state => state.Id);
        });
        builder.Entity<PlatformSettingEntity>(entity =>
        {
            entity.ToTable("PlatformSettings");
            entity.HasKey(setting => setting.Key);
            entity.Property(setting => setting.Key).HasMaxLength(160).IsRequired();
            entity.Property(setting => setting.ValueJson).HasMaxLength(4000).IsRequired();
            entity.HasIndex(setting => setting.ChangedUtc);
        });
        builder.Entity<StoredObjectEntity>(entity =>
        {
            entity.ToTable("StoredObjects");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ProviderId).HasMaxLength(80).IsRequired();
            entity.Property(item => item.ObjectKey).HasMaxLength(500).IsRequired();
            entity.Property(item => item.ContentType).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Sha256).HasMaxLength(64).IsRequired();
            entity.Property(item => item.MigrationState).HasMaxLength(40).IsRequired();
            entity.Property(item => item.MigrationTargetProviderId).HasMaxLength(80);
            entity.Property(item => item.MigrationTargetObjectKey).HasMaxLength(500);
            entity.Property(item => item.MigrationSourceProviderId).HasMaxLength(80);
            entity.Property(item => item.MigrationSourceObjectKey).HasMaxLength(500);
            entity.Property(item => item.MigrationError).HasMaxLength(120);
            entity.Property(item => item.IsDeleting).IsRequired();
            entity.Property(item => item.FileName).HasMaxLength(180);
            entity.Property(item => item.FolderPath).HasMaxLength(1000).IsRequired().HasDefaultValue(string.Empty);
            entity.HasIndex(item => new { item.ProviderId, item.ObjectKey }).IsUnique();
            entity.HasIndex(item => new { item.MigrationState, item.ProviderId, item.CreatedUtc });
            entity.HasIndex(item => new { item.MigrationState, item.MigrationTargetProviderId, item.CreatedUtc });
            entity.HasIndex(item => new { item.TenantId, item.CreatedUtc });
            entity.HasIndex(item => new { item.TenantId, item.FolderPath, item.FileName });
        });
        builder.Entity<PlatformObjectStorageMigrationRunEntity>(entity =>
        {
            entity.ToTable("PlatformObjectStorageMigrationRuns");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.TargetProviderId).HasMaxLength(80).IsRequired();
            entity.Property(item => item.State).HasMaxLength(24).IsRequired();
            entity.Property(item => item.LastError).HasMaxLength(120);
            entity.HasIndex(item => new { item.State, item.UpdatedUtc });
            entity.HasIndex(item => item.CreatedUtc);
            entity.HasIndex(item => item.QueueWorkItemId).IsUnique();
        });
        builder.Entity<PlatformWorkItemEntity>(entity =>
        {
            entity.ToTable("PlatformWorkItems");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.WorkType).HasMaxLength(160).IsRequired();
            entity.Property(item => item.PayloadJson).HasMaxLength(262_144).IsRequired();
            entity.Property(item => item.State).HasConversion<int>();
            entity.Property(item => item.LastError).HasMaxLength(2000);
            entity.Property(item => item.LeaseOwner).HasMaxLength(160);
            entity.HasIndex(item => new { item.State, item.AvailableUtc, item.EnqueuedUtc });
            entity.HasIndex(item => new { item.TenantId, item.EnqueuedUtc });
        });
        builder.Entity<PlatformScheduledJobEntity>(entity =>
        {
            entity.ToTable("PlatformScheduledJobs");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Name).HasMaxLength(160).IsRequired();
            entity.Property(item => item.WorkType).HasMaxLength(160).IsRequired();
            entity.Property(item => item.PayloadJson).HasMaxLength(262_144).IsRequired();
            entity.Property(item => item.IsRecurring).IsRequired();
            entity.Property(item => item.IntervalMinutes);
            entity.Property(item => item.IsEnabled).IsRequired();
            entity.HasIndex(item => new { item.IsEnabled, item.NextRunUtc });
            entity.HasIndex(item => new { item.TenantId, item.CreatedUtc });
        });
        builder.Entity<PlatformScheduledJobExecutionEntity>(entity =>
        {
            entity.ToTable("PlatformScheduledJobExecutions");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.WorkItemId).IsUnique();
            entity.HasIndex(item => new { item.ScheduleId, item.ScheduledForUtc });
        });
        builder.Entity<PlatformFileFolderEntity>(entity =>
        {
            entity.ToTable("PlatformFileFolders");
            entity.HasKey(folder => new { folder.TenantId, folder.ProviderId, folder.Path });
            entity.Property(folder => folder.ProviderId).HasMaxLength(80).IsRequired();
            entity.Property(folder => folder.Path).HasMaxLength(1000).IsRequired();
            entity.HasIndex(folder => new { folder.TenantId, folder.ProviderId, folder.Path }).IsUnique();
        });
        builder.Entity<PlatformAiUsageEntity>(entity =>
        {
            entity.ToTable("PlatformAiUsage");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Provider).HasMaxLength(80).IsRequired();
            entity.Property(item => item.Model).HasMaxLength(160).IsRequired();
            entity.Property(item => item.Purpose).HasMaxLength(80).IsRequired();
            entity.Property(item => item.InputTokens).IsRequired();
            entity.Property(item => item.OutputTokens).IsRequired();
            entity.Property(item => item.EstimatedCost).HasPrecision(18, 8);
            entity.HasIndex(item => new { item.UserId, item.CreatedUtc });
            entity.HasIndex(item => new { item.TenantId, item.CreatedUtc });
            entity.HasIndex(item => new { item.Provider, item.Model, item.CreatedUtc });
        });
        builder.Entity<PlatformAiBudgetReservationEntity>(entity =>
        {
            entity.ToTable("PlatformAiBudgetReservations");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.State).HasMaxLength(20).IsRequired();
            entity.Property(item => item.EstimatedTokens).IsRequired();
            entity.HasIndex(item => new { item.UserId, item.State, item.ExpiresUtc, item.CreatedUtc });
            entity.HasIndex(item => new { item.TenantId, item.State, item.ExpiresUtc, item.CreatedUtc });
        });
        builder.Entity<PlatformBillingEventEntity>(entity =>
        {
            entity.ToTable("PlatformBillingEvents");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ProviderId).HasMaxLength(40).IsRequired();
            entity.Property(item => item.EventId).HasMaxLength(200).IsRequired();
            entity.Property(item => item.EventType).HasMaxLength(200).IsRequired();
            entity.Property(item => item.State).HasMaxLength(24).IsRequired();
            entity.Property(item => item.PayloadSha256).HasMaxLength(64).IsRequired();
            entity.Property(item => item.ProtectedPayload).IsRequired();
            entity.HasIndex(item => new { item.ProviderId, item.EventId }).IsUnique();
            entity.HasIndex(item => new { item.State, item.ReceivedUtc });
        });
    }
}

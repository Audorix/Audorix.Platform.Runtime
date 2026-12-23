using Audorix.Platform.Api.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Persistence;

public interface IAccessControlSnapshotStore
{
    Task<AccessControlSnapshot> ReadAsync(CancellationToken cancellationToken = default);
    Task<AccessControlSnapshot> ReadForUserAsync(string userId, CancellationToken cancellationToken = default);
}

public sealed class EfAccessControlSnapshotStore(PlatformDbContext db) : IAccessControlSnapshotStore
{
    public async Task<AccessControlSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        var userRows = await db.Users.AsNoTracking().ToArrayAsync(cancellationToken);
        var groupRows = await db.AccessGroups.AsNoTracking().ToArrayAsync(cancellationToken);
        var roleRows = await db.Roles.AsNoTracking().ToArrayAsync(cancellationToken);
        var membershipRows = await db.GroupMemberships.AsNoTracking().ToArrayAsync(cancellationToken);
        var groupRoleRows = await db.GroupRoleAssignments.AsNoTracking().ToArrayAsync(cancellationToken);
        var grantRows = await db.RolePermissionGrants.AsNoTracking().ToArrayAsync(cancellationToken);

        return CreateSnapshot(userRows, groupRows, roleRows, membershipRows, groupRoleRows, grantRows);
    }

    public async Task<AccessControlSnapshot> ReadForUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var userGuid))
            return CreateSnapshot([], [], [], [], [], []);

        var userRows = await db.Users.AsNoTracking().Where(user => user.Id == userGuid).ToArrayAsync(cancellationToken);
        if (userRows.Length == 0) return CreateSnapshot([], [], [], [], [], []);
        var membershipRows = await db.GroupMemberships.AsNoTracking()
            .Where(membership => membership.UserId == userGuid && membership.IsActive).ToArrayAsync(cancellationToken);
        var groupIds = membershipRows.Select(membership => membership.GroupId).Distinct().ToArray();
        var groupRows = await db.AccessGroups.AsNoTracking().Where(group => groupIds.Contains(group.Id)).ToArrayAsync(cancellationToken);
        var groupRoleRows = await db.GroupRoleAssignments.AsNoTracking()
            .Where(assignment => groupIds.Contains(assignment.GroupId)).ToArrayAsync(cancellationToken);
        var roleIds = groupRoleRows.Select(assignment => assignment.RoleId).Distinct().ToArray();
        var roleRows = await db.Roles.AsNoTracking().Where(role => roleIds.Contains(role.Id)).ToArrayAsync(cancellationToken);
        var grantRows = await db.RolePermissionGrants.AsNoTracking()
            .Where(grant => roleIds.Contains(grant.RoleId)).ToArrayAsync(cancellationToken);

        return CreateSnapshot(userRows, groupRows, roleRows, membershipRows, groupRoleRows, grantRows);
    }

    private static AccessControlSnapshot CreateSnapshot(
        IReadOnlyCollection<PlatformUser> userRows,
        IReadOnlyCollection<AccessGroupEntity> groupRows,
        IReadOnlyCollection<PlatformRole> roleRows,
        IReadOnlyCollection<GroupMembershipEntity> membershipRows,
        IReadOnlyCollection<GroupRoleAssignmentEntity> groupRoleRows,
        IReadOnlyCollection<RolePermissionGrantEntity> grantRows)
    {

        var users = userRows.Select(user => new AccessUser(user.Id.ToString(), user.IsActive)).ToArray();
        var groups = groupRows.Select(group => new AccessGroup(
            group.Id.ToString(), group.Name, group.TenantId?.ToString(), group.IsProtected)).ToArray();
        var roles = roleRows.Select(role => new AccessRole(role.Id.ToString(), role.Name ?? role.NormalizedName ?? role.Id.ToString(), role.IsProtected)).ToArray();
        var memberships = membershipRows.Select(membership => new GroupMembership(
            membership.UserId.ToString(), membership.GroupId.ToString(), membership.IsActive)).ToArray();
        var groupRoles = groupRoleRows.Select(assignment => new GroupRoleAssignment(
            assignment.GroupId.ToString(), assignment.RoleId.ToString(), assignment.TenantId?.ToString())).ToArray();
        var grants = grantRows.Select(grant => new RolePermissionGrant(
            grant.RoleId.ToString(), grant.PermissionKey, (PermissionEffect)grant.Effect,
            new PermissionScope((PermissionScopeKind)grant.ScopeKind,
                grant.TenantId?.ToString(), grant.ResourceType, grant.ResourceId))).ToArray();

        return new AccessControlSnapshot(users, groups, roles, memberships, groupRoles, grants);
    }
}

using Audorix.Platform.Api.Localization;
using System.Globalization;

namespace Audorix.Platform.Api.Authorization;

public sealed record AccessGroup(string Id, string Name, string? TenantId = null, bool IsProtected = false);
public sealed record AccessRole(string Id, string Name, bool IsProtected = false);
public sealed record AccessUser(string Id, bool IsActive = true);
public sealed record GroupMembership(string UserId, string GroupId, bool IsActive = true);
public sealed record GroupRoleAssignment(string GroupId, string RoleId, string? TenantId = null);

public sealed record PermissionDefinition(
    string Key,
    string NameKey,
    string DescriptionKey,
    bool IsSensitive = false,
    IReadOnlyDictionary<string, string>? LocalizedNames = null,
    IReadOnlyDictionary<string, string>? LocalizedDescriptions = null)
{
    public string GetName(CultureInfo culture) => ResolveLocalizedValue(LocalizedNames, NameKey, culture);
    public string GetDescription(CultureInfo culture) => ResolveLocalizedValue(LocalizedDescriptions, DescriptionKey, culture);

    private static string ResolveLocalizedValue(IReadOnlyDictionary<string, string>? values, string key, CultureInfo culture) =>
        values is not null && values.TryGetValue(culture.TwoLetterISOLanguageName, out var value)
            ? value
            : PlatformCulture.Get(key, culture);
}

public sealed class PermissionCatalog
{
    private readonly IReadOnlyDictionary<string, PermissionDefinition> _permissions;
    public IReadOnlyCollection<PermissionDefinition> Permissions => _permissions.Values.ToArray();

    public PermissionCatalog(IEnumerable<PermissionDefinition> permissions)
    {
        var values = permissions.ToDictionary(permission => permission.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var permission in values.Values)
        {
            if (string.IsNullOrWhiteSpace(permission.Key) || permission.Key.Any(char.IsWhiteSpace))
                throw new InvalidOperationException($"Permission key '{permission.Key}' must be a stable non-empty identifier without whitespace.");
        }
        _permissions = values;
    }

    public bool Contains(string key) => _permissions.ContainsKey(key);

    public static PermissionCatalog CreateDefault(IEnumerable<PermissionDefinition>? additionalPermissions = null) => new(new PermissionDefinition[]
    {
        new("platform.users.view", "permission.users.view.name", "permission.users.view.description"),
        new("platform.users.manage", "permission.users.manage.name", "permission.users.manage.description", true),
        new("platform.profile.view", "permission.profile.view.name", "permission.profile.view.description"),
        new("platform.notifications.view", "permission.notifications.view.name", "permission.notifications.view.description"),
        new("platform.access.manage", "permission.access.manage.name", "permission.access.manage.description", true),
        new("platform.settings.manage", "permission.settings.manage.name", "permission.settings.manage.description", true),
        new("platform.work.manage", "permission.work.manage.name", "permission.work.manage.description", true,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "Manage work queue", ["es"] = "Administrar la cola de trabajos", ["ro"] = "Administrare coada de lucru"
            },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "Inspect queue items and retry dead-lettered work.",
                ["es"] = "Consultar elementos de la cola y reintentar trabajos fallidos definitivamente.",
                ["ro"] = "Consultă elementele din coadă și reîncearcă lucrările eșuate definitiv."
            }),
        new("tenant.access.manage", "permission.tenant.access.manage.name", "permission.tenant.access.manage.description", true),
        new("platform.features.manage", "permission.features.manage.name", "permission.features.manage.description", true),
        new("platform.audit.view", "permission.audit.view.name", "permission.audit.view.description"),
        new("support.conversations.view", "permission.support.view.name", "permission.support.view.description"),
        new("support.conversations.manage", "permission.support.manage.name", "permission.support.manage.description")
    }.Concat(additionalPermissions ?? []));
}

public enum PermissionEffect
{
    Allow,
    Deny
}

public enum PermissionScopeKind
{
    Platform,
    Tenant,
    Resource
}

public sealed record PermissionScope(PermissionScopeKind Kind, string? TenantId = null, string? ResourceType = null, string? ResourceId = null)
{
    public static PermissionScope Platform { get; } = new(PermissionScopeKind.Platform);
    public static PermissionScope Tenant(string tenantId) => new(PermissionScopeKind.Tenant, tenantId);
    public static PermissionScope Resource(string tenantId, string resourceType, string resourceId) => new(PermissionScopeKind.Resource, tenantId, resourceType, resourceId);
}

public sealed record RolePermissionGrant(string RoleId, string PermissionKey, PermissionEffect Effect, PermissionScope Scope);

public sealed record AccessControlSnapshot(
    IReadOnlyCollection<AccessUser> Users,
    IReadOnlyCollection<AccessGroup> Groups,
    IReadOnlyCollection<AccessRole> Roles,
    IReadOnlyCollection<GroupMembership> Memberships,
    IReadOnlyCollection<GroupRoleAssignment> GroupRoles,
    IReadOnlyCollection<RolePermissionGrant> Grants);

public sealed record AccessRequest(
    string UserId,
    string PermissionKey,
    string? TenantId = null,
    string? ResourceType = null,
    string? ResourceId = null);

public sealed record AccessDecision(
    bool Allowed,
    string Reason,
    IReadOnlyCollection<string> MatchedRoleIds,
    IReadOnlyCollection<PermissionScope> MatchedScopes);

/// <summary>
/// Evaluates group-derived role grants. No direct user-to-role relationship exists in this model.
/// Unassigned permissions are denied, and any matching Deny takes precedence over matching Allows.
/// </summary>
public sealed class AccessControlEvaluator
{
    public AccessDecision Evaluate(AccessControlSnapshot snapshot, AccessRequest request)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        if (!snapshot.Users.Any(user => user.IsActive && string.Equals(user.Id, request.UserId, StringComparison.OrdinalIgnoreCase)))
            return new(false, "user-unavailable", Array.Empty<string>(), Array.Empty<PermissionScope>());

        var groupsById = snapshot.Groups.ToDictionary(group => group.Id, StringComparer.OrdinalIgnoreCase);
        var validGroupIds = snapshot.Memberships
            .Where(membership => membership.IsActive && string.Equals(membership.UserId, request.UserId, StringComparison.OrdinalIgnoreCase))
            .Select(membership => membership.GroupId)
            .Where(groupsById.ContainsKey)
            .Where(groupId => IsGroupInScope(groupsById[groupId], request.TenantId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var roleIds = snapshot.GroupRoles
            .Where(assignment => validGroupIds.Contains(assignment.GroupId))
            .Where(assignment => assignment.TenantId is null || string.Equals(assignment.TenantId, request.TenantId, StringComparison.OrdinalIgnoreCase))
            .Select(assignment => assignment.RoleId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var matched = snapshot.Grants
            .Where(grant => roleIds.Contains(grant.RoleId))
            .Where(grant => string.Equals(grant.PermissionKey, request.PermissionKey, StringComparison.OrdinalIgnoreCase))
            .Where(grant => ScopeMatches(grant.Scope, request))
            .ToArray();

        if (matched.Length == 0)
            return new(false, "not-assigned", Array.Empty<string>(), Array.Empty<PermissionScope>());

        var matchedRoles = matched.Select(grant => grant.RoleId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var matchedScopes = matched.Select(grant => grant.Scope).Distinct().ToArray();
        if (matched.Any(grant => grant.Effect == PermissionEffect.Deny))
            return new(false, "explicit-deny", matchedRoles, matchedScopes);

        return new(true, "allowed", matchedRoles, matchedScopes);
    }

    private static bool IsGroupInScope(AccessGroup group, string? tenantId) =>
        group.TenantId is null || string.Equals(group.TenantId, tenantId, StringComparison.OrdinalIgnoreCase);

    private static bool ScopeMatches(PermissionScope scope, AccessRequest request) => scope.Kind switch
    {
        PermissionScopeKind.Platform => true,
        PermissionScopeKind.Tenant => request.TenantId is not null &&
                                      string.Equals(scope.TenantId, request.TenantId, StringComparison.OrdinalIgnoreCase),
        PermissionScopeKind.Resource => request.TenantId is not null && request.ResourceType is not null && request.ResourceId is not null &&
                                        string.Equals(scope.TenantId, request.TenantId, StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(scope.ResourceType, request.ResourceType, StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(scope.ResourceId, request.ResourceId, StringComparison.OrdinalIgnoreCase),
        _ => false
    };

    private static void ValidateRequest(AccessRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UserId)) throw new ArgumentException("A stable user ID is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.PermissionKey)) throw new ArgumentException("A permission key is required.", nameof(request));
        if ((request.ResourceType is null) != (request.ResourceId is null))
            throw new ArgumentException("Resource type and resource ID must be supplied together.", nameof(request));
        if (request.ResourceType is not null && request.TenantId is null)
            throw new ArgumentException("A tenant ID is required for resource-scoped access.", nameof(request));
    }
}

public static class AccessControlSnapshotValidator
{
    public static void Validate(AccessControlSnapshot snapshot, PermissionCatalog permissions)
    {
        EnsureUnique(snapshot.Users.Select(user => user.Id), "user");
        EnsureUnique(snapshot.Groups.Select(group => group.Id), "group");
        EnsureUnique(snapshot.Roles.Select(role => role.Id), "role");

        var userIds = snapshot.Users.Select(user => user.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groupIds = snapshot.Groups.Select(group => group.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roleIds = snapshot.Roles.Select(role => role.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        EnsureUnique(snapshot.Memberships.Select(item => $"{item.UserId}|{item.GroupId}"), "membership");
        EnsureUnique(snapshot.GroupRoles.Select(item => $"{item.GroupId}|{item.RoleId}|{item.TenantId}"), "group role assignment");
        EnsureUnique(snapshot.Grants.Select(item => $"{item.RoleId}|{item.PermissionKey}|{ScopeKey(item.Scope)}"), "permission grant");
        foreach (var membership in snapshot.Memberships)
            if (!userIds.Contains(membership.UserId) || !groupIds.Contains(membership.GroupId))
                throw new InvalidOperationException("Every group membership must reference an existing user and group.");
        foreach (var assignment in snapshot.GroupRoles)
            if (!groupIds.Contains(assignment.GroupId) || !roleIds.Contains(assignment.RoleId))
                throw new InvalidOperationException("Every role assignment must reference an existing group and role.");
        foreach (var grant in snapshot.Grants)
        {
            if (!roleIds.Contains(grant.RoleId)) throw new InvalidOperationException($"Permission grant references unknown role '{grant.RoleId}'.");
            if (!permissions.Contains(grant.PermissionKey)) throw new InvalidOperationException($"Permission grant references unknown permission '{grant.PermissionKey}'.");
            ValidateScope(grant.Scope);
        }
    }

    private static void EnsureUnique(IEnumerable<string> values, string kind)
    {
        var identifiers = values.ToArray();
        if (identifiers.Any(string.IsNullOrWhiteSpace) || identifiers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != identifiers.Length)
            throw new InvalidOperationException($"{kind} IDs must be non-empty and unique.");
    }

    private static void ValidateScope(PermissionScope scope)
    {
        var valid = scope.Kind switch
        {
            PermissionScopeKind.Platform => scope.TenantId is null && scope.ResourceType is null && scope.ResourceId is null,
            PermissionScopeKind.Tenant => !string.IsNullOrWhiteSpace(scope.TenantId) && scope.ResourceType is null && scope.ResourceId is null,
            PermissionScopeKind.Resource => !string.IsNullOrWhiteSpace(scope.TenantId) && !string.IsNullOrWhiteSpace(scope.ResourceType) && !string.IsNullOrWhiteSpace(scope.ResourceId),
            _ => false
        };
        if (!valid) throw new InvalidOperationException("Permission grant has an invalid scope.");
    }

    private static string ScopeKey(PermissionScope scope) =>
        $"{scope.Kind}|{scope.TenantId}|{scope.ResourceType}|{scope.ResourceId}";
}

public sealed class LastAdministratorGuard(AccessControlEvaluator evaluator)
{
    public const string RequiredPermission = "platform.access.manage";

    public void EnsureAdministratorRemains(AccessControlSnapshot currentSnapshot, AccessControlSnapshot proposedSnapshot)
    {
        var currentlyHasAdministrator = HasAdministrator(currentSnapshot);
        if (!currentlyHasAdministrator) return;
        if (!HasAdministrator(proposedSnapshot))
            throw new InvalidOperationException("The change would remove the last active platform administrator.");
    }

    private bool HasAdministrator(AccessControlSnapshot snapshot) => snapshot.Users
            .Where(user => user.IsActive)
            .Any(user => evaluator.Evaluate(snapshot, new AccessRequest(user.Id, RequiredPermission)).Allowed);
}

/// <summary>Produces validated snapshots for access changes. Persistence and audited HTTP commands are supplied by infrastructure layers.</summary>
public sealed class AccessControlEditor(
    PermissionCatalog permissions,
    LastAdministratorGuard administratorGuard)
{
    public AccessControlSnapshot AddMembership(AccessControlSnapshot current, string userId, string groupId) =>
        Apply(current, current with { Memberships = current.Memberships.Append(new GroupMembership(userId, groupId)).ToArray() });

    public AccessControlSnapshot RemoveMembership(AccessControlSnapshot current, string userId, string groupId) =>
        Apply(current, current with
        {
            Memberships = current.Memberships.Where(item => !Same(item.UserId, userId) || !Same(item.GroupId, groupId)).ToArray()
        });

    public AccessControlSnapshot SetUserActive(AccessControlSnapshot current, string userId, bool isActive)
    {
        if (!current.Users.Any(user => Same(user.Id, userId))) throw new InvalidOperationException("The user does not exist.");
        return Apply(current, current with
        {
            Users = current.Users.Select(user => Same(user.Id, userId) ? user with { IsActive = isActive } : user).ToArray()
        });
    }

    public AccessControlSnapshot AssignRoleToGroup(AccessControlSnapshot current, string groupId, string roleId, string? tenantId = null) =>
        Apply(current, current with { GroupRoles = current.GroupRoles.Append(new GroupRoleAssignment(groupId, roleId, tenantId)).ToArray() });

    public AccessControlSnapshot RevokeRoleFromGroup(AccessControlSnapshot current, string groupId, string roleId, string? tenantId = null) =>
        Apply(current, current with
        {
            GroupRoles = current.GroupRoles.Where(item => !Same(item.GroupId, groupId) || !Same(item.RoleId, roleId) || !SameNullable(item.TenantId, tenantId)).ToArray()
        });

    public AccessControlSnapshot SetGrant(AccessControlSnapshot current, string roleId, string permissionKey, PermissionEffect effect, PermissionScope scope)
    {
        var withoutExisting = current.Grants.Where(item => !Same(item.RoleId, roleId) || !Same(item.PermissionKey, permissionKey) || !SameScope(item.Scope, scope)).ToArray();
        return Apply(current, current with { Grants = withoutExisting.Append(new RolePermissionGrant(roleId, permissionKey, effect, scope)).ToArray() });
    }

    public AccessControlSnapshot RemoveGrant(AccessControlSnapshot current, string roleId, string permissionKey, PermissionScope scope) =>
        Apply(current, current with
        {
            Grants = current.Grants.Where(item => !Same(item.RoleId, roleId) || !Same(item.PermissionKey, permissionKey) || !SameScope(item.Scope, scope)).ToArray()
        });

    private AccessControlSnapshot Apply(AccessControlSnapshot current, AccessControlSnapshot proposed)
    {
        AccessControlSnapshotValidator.Validate(proposed, permissions);
        administratorGuard.EnsureAdministratorRemains(current, proposed);
        return proposed;
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    private static bool SameNullable(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    private static bool SameScope(PermissionScope left, PermissionScope right) =>
        left.Kind == right.Kind && SameNullable(left.TenantId, right.TenantId) &&
        SameNullable(left.ResourceType, right.ResourceType) && SameNullable(left.ResourceId, right.ResourceId);
}

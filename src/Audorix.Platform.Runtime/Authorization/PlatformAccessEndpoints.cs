using System.Text.Json;
using System.Text.RegularExpressions;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Authorization;

public static partial class PlatformAccessEndpoints
{
    public static IEndpointRouteBuilder MapPlatformAccessEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/platform/access").RequireAuthorization("platform.access.manage").WithTags("Authorization");

        api.MapGet("/groups", async (PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var groups = await db.AccessGroups.AsNoTracking().OrderBy(group => group.Name).ToArrayAsync(cancellationToken);
            var memberships = await db.GroupMemberships.AsNoTracking().GroupBy(item => item.GroupId)
                .Select(group => new { GroupId = group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.GroupId, item => item.Count, cancellationToken);
            var assignments = await db.GroupRoleAssignments.AsNoTracking().ToArrayAsync(cancellationToken);
            var roles = await db.Roles.AsNoTracking().ToDictionaryAsync(role => role.Id, role => role.Name, cancellationToken);
            return Results.Ok(groups.Select(group => new
            {
                group.Id, group.Key, group.Name, group.TenantId, group.IsProtected,
                MemberCount = memberships.GetValueOrDefault(group.Id),
                Roles = assignments.Where(item => item.GroupId == group.Id)
                    .Select(item => new { item.RoleId, Name = roles.GetValueOrDefault(item.RoleId), item.TenantId })
            }));
        });

        api.MapPost("/groups", async (CreateGroupRequest request, HttpContext context, IAntiforgery antiforgery, PlatformDbContext db) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var key = request?.Key?.Trim() ?? string.Empty;
            var name = request?.Name?.Trim() ?? string.Empty;
            var tenantId = request?.TenantId;
            if (!StableKeyRegex().IsMatch(key) || name.Length == 0)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["group"] = ["Provide a stable key and a non-empty display name."] });
            var exists = await db.AccessGroups.AnyAsync(group => group.Key == key && group.TenantId == tenantId, context.RequestAborted);
            if (exists) return Results.Conflict(new { error = "group-key-exists" });

            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            var entity = new AccessGroupEntity
            {
                Id = Guid.NewGuid(), Key = key, Name = name, TenantId = tenantId
            };
            db.AccessGroups.Add(entity);
            AddAudit(db, context, "access.group.created", "group", entity.Id.ToString(), entity.TenantId,
                new { entity.Key, entity.Name });
            try
            {
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "group-key-exists" });
            }
            return Results.Created($"/api/platform/access/groups/{entity.Id}", new { entity.Id, entity.Key, entity.Name, entity.TenantId });
        });

        api.MapGet("/users", async (PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var users = await db.Users.AsNoTracking().OrderBy(user => user.Email).Select(user => new
            {
                user.Id, user.Email, DisplayName = user.UserName, user.IsActive
            }).ToArrayAsync(cancellationToken);
            return Results.Ok(users);
        });

        api.MapPut("/users/{userId:guid}/active", async (Guid userId, SetPlatformUserActiveRequest request,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, UserManager<PlatformUser> users,
            IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var actorId))
                return Results.Unauthorized();
            if (!request.IsActive && actorId == userId) return Results.Conflict(new { error = "cannot-disable-current-user" });

            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var user = await users.FindByIdAsync(userId.ToString());
                if (user is null) return Results.NotFound();
                var current = await snapshots.ReadAsync(context.RequestAborted);
                _ = editor.SetUserActive(current, userId.ToString(), request.IsActive);
                if (user.IsActive == request.IsActive)
                {
                    await transaction.CommitAsync(context.RequestAborted);
                    return Results.NoContent();
                }

                user.IsActive = request.IsActive;
                var stampResult = await users.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    await transaction.RollbackAsync(context.RequestAborted);
                    return Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Could not update user security state.");
                }
                AddAudit(db, context, request.IsActive ? "access.user.activated" : "access.user.deactivated", "user",
                    userId.ToString("D"), null, new { request.IsActive });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
        });

        api.MapGet("/groups/{groupId:guid}/members", async (Guid groupId, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var members = await db.GroupMemberships.AsNoTracking().Where(item => item.GroupId == groupId)
                .Join(db.Users.AsNoTracking(), membership => membership.UserId, user => user.Id,
                    (membership, user) => new { user.Id, user.Email, DisplayName = user.UserName, membership.IsActive })
                .OrderBy(user => user.Email).ToArrayAsync(cancellationToken);
            return Results.Ok(members);
        });

        api.MapGet("/audit", async (int? take, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var pageSize = Math.Clamp(take ?? 50, 1, 200);
            var events = await db.AccessAuditRecords.AsNoTracking().OrderByDescending(record => record.CreatedUtc)
                .Take(pageSize).Select(record => new
                {
                    record.Id, record.ActorUserId, record.Action, record.TargetType, record.TargetId,
                    record.TenantId, record.DetailsJson, record.CreatedUtc
                }).ToArrayAsync(cancellationToken);
            return Results.Ok(events);
        });

        api.MapGet("/roles", async (PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            var roles = await db.Roles.AsNoTracking().OrderBy(role => role.Name).ToArrayAsync(cancellationToken);
            var grants = await db.RolePermissionGrants.AsNoTracking().ToArrayAsync(cancellationToken);
            return Results.Ok(roles.Select(role => new
            {
                role.Id, role.Name, role.IsProtected,
                Permissions = grants.Where(grant => grant.RoleId == role.Id)
                    .Select(grant => new { grant.PermissionKey, Effect = (PermissionEffect)grant.Effect,
                        Scope = new PermissionScope((PermissionScopeKind)grant.ScopeKind, grant.TenantId?.ToString(), grant.ResourceType, grant.ResourceId) })
            }));
        });

        api.MapPost("/roles", async (CreateRoleRequest request, HttpContext context, IAntiforgery antiforgery, RoleManager<PlatformRole> roles, PlatformDbContext db) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var name = request?.Name?.Trim() ?? string.Empty;
            if (name.Length == 0 || name.Length > 128)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Provide a role name of at most 128 characters."] });
            await using var transaction = await db.Database.BeginTransactionAsync(context.RequestAborted);
            var entity = new PlatformRole { Id = Guid.NewGuid(), Name = name };
            var result = await roles.CreateAsync(entity);
            if (!result.Succeeded)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.ValidationProblem(result.Errors.GroupBy(error => error.Code)
                    .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray()));
            }
            AddAudit(db, context, "access.role.created", "role", entity.Id.ToString(), null, new { entity.Name });
            await db.SaveChangesAsync(context.RequestAborted);
            await transaction.CommitAsync(context.RequestAborted);
            return Results.Created($"/api/platform/access/roles/{entity.Id}", new { entity.Id, entity.Name });
        });

        api.MapPost("/groups/{groupId:guid}/members/{userId:guid}", async (
            Guid groupId, Guid userId, HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
            IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!await db.AccessGroups.AnyAsync(group => group.Id == groupId, context.RequestAborted) ||
                !await db.Users.AnyAsync(user => user.Id == userId, context.RequestAborted))
                return Results.NotFound();

            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var current = await snapshots.ReadAsync(context.RequestAborted);
                _ = editor.AddMembership(current, userId.ToString(), groupId.ToString());
                db.GroupMemberships.Add(new GroupMembershipEntity { GroupId = groupId, UserId = userId });
                AddAudit(db, context, "access.group.member.added", "group", groupId.ToString(), null,
                    new { userId });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "membership-already-exists" });
            }
        });

        api.MapDelete("/groups/{groupId:guid}/members/{userId:guid}", async (
            Guid groupId, Guid userId, HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
            IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var current = await snapshots.ReadAsync(context.RequestAborted);
                var proposed = editor.RemoveMembership(current, userId.ToString(), groupId.ToString());
                if (proposed.Memberships.Count == current.Memberships.Count) return Results.NotFound();
                var entity = await db.GroupMemberships.FindAsync([groupId, userId], context.RequestAborted);
                if (entity is null) return Results.NotFound();
                db.GroupMemberships.Remove(entity);
                AddAudit(db, context, "access.group.member.removed", "group", groupId.ToString(), null, new { userId });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
        });

        api.MapPost("/groups/{groupId:guid}/roles/{roleId:guid}", async (
            Guid groupId, Guid roleId, AssignGroupRoleRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var tenantId = request.TenantId?.ToString();
            var scopeKey = AssignmentScopeKey(request.TenantId);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var current = await snapshots.ReadAsync(context.RequestAborted);
                _ = editor.AssignRoleToGroup(current, groupId.ToString(), roleId.ToString(), tenantId);
                db.GroupRoleAssignments.Add(new GroupRoleAssignmentEntity
                {
                    Id = Guid.NewGuid(), GroupId = groupId, RoleId = roleId, TenantId = request.TenantId, AssignmentScopeKey = scopeKey
                });
                AddAudit(db, context, "access.group.role.assigned", "group", groupId.ToString(), request.TenantId,
                    new { roleId, request.TenantId });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "group-role-already-assigned" });
            }
        });

        api.MapDelete("/groups/{groupId:guid}/roles/{roleId:guid}", async (
            Guid groupId, Guid roleId, HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
            IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var tenantId = Guid.TryParse(context.Request.Query["tenantId"], out var parsedTenant) ? parsedTenant : (Guid?)null;
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var current = await snapshots.ReadAsync(context.RequestAborted);
                var proposed = editor.RevokeRoleFromGroup(current, groupId.ToString(), roleId.ToString(), tenantId?.ToString());
                if (proposed.GroupRoles.Count == current.GroupRoles.Count) return Results.NotFound();
                var scopeKey = AssignmentScopeKey(tenantId);
                var entity = await db.GroupRoleAssignments.SingleOrDefaultAsync(item =>
                    item.GroupId == groupId && item.RoleId == roleId && item.AssignmentScopeKey == scopeKey, context.RequestAborted);
                if (entity is null) return Results.NotFound();
                db.GroupRoleAssignments.Remove(entity);
                AddAudit(db, context, "access.group.role.revoked", "group", groupId.ToString(), tenantId, new { roleId, tenantId });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
        });

        api.MapPut("/roles/{roleId:guid}/permissions/{permissionKey}", async (
            Guid roleId, string permissionKey, SetPermissionGrantRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, PermissionCatalog permissions, IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!permissions.Contains(permissionKey)) return Results.NotFound(new { error = "unknown-permission" });
            if (!Enum.IsDefined(request.ScopeKind) || !Enum.IsDefined(request.Effect)) return Results.BadRequest(new { error = "invalid-scope-or-effect" });
            var scope = new PermissionScope(request.ScopeKind, request.TenantId?.ToString(), request.ResourceType, request.ResourceId);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var current = await snapshots.ReadAsync(context.RequestAborted);
                var proposed = editor.SetGrant(current, roleId.ToString(), permissionKey, request.Effect, scope);
                var dbScopeKey = GrantScopeKey(scope);
                var entity = await db.RolePermissionGrants.SingleOrDefaultAsync(grant =>
                    grant.RoleId == roleId && grant.PermissionKey == permissionKey && grant.ScopeKey == dbScopeKey, context.RequestAborted);
                if (entity is null)
                {
                    entity = new RolePermissionGrantEntity
                    {
                        Id = Guid.NewGuid(), RoleId = roleId, PermissionKey = permissionKey, ScopeKey = dbScopeKey
                    };
                    db.RolePermissionGrants.Add(entity);
                }
                entity.Effect = (int)request.Effect;
                entity.ScopeKind = (int)scope.Kind;
                entity.TenantId = request.TenantId;
                entity.ResourceType = request.ResourceType;
                entity.ResourceId = request.ResourceId;
                entity.ChangedUtc = DateTimeOffset.UtcNow;
                _ = proposed;
                AddAudit(db, context, "access.role.permission.set", "role", roleId.ToString(), request.TenantId,
                    new { permissionKey, request.Effect, request.ScopeKind, request.TenantId, request.ResourceType, request.ResourceId });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
        });

        api.MapDelete("/roles/{roleId:guid}/permissions/{permissionKey}", async (
            Guid roleId, string permissionKey, [FromBody] RemovePermissionGrantRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, IAccessControlSnapshotStore snapshots, AccessControlEditor editor) =>
        {
            if (!await IsCsrfValid(context, antiforgery)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Enum.IsDefined(request.ScopeKind)) return Results.BadRequest(new { error = "invalid-scope" });
            var scope = new PermissionScope(request.ScopeKind, request.TenantId?.ToString(), request.ResourceType, request.ResourceId);
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.RequestAborted);
            try
            {
                var current = await snapshots.ReadAsync(context.RequestAborted);
                var proposed = editor.RemoveGrant(current, roleId.ToString(), permissionKey, scope);
                if (proposed.Grants.Count == current.Grants.Count) return Results.NotFound();
                var scopeKey = GrantScopeKey(scope);
                var entity = await db.RolePermissionGrants.SingleOrDefaultAsync(grant =>
                    grant.RoleId == roleId && grant.PermissionKey == permissionKey && grant.ScopeKey == scopeKey, context.RequestAborted);
                if (entity is null) return Results.NotFound();
                db.RolePermissionGrants.Remove(entity);
                AddAudit(db, context, "access.role.permission.removed", "role", roleId.ToString(), request.TenantId,
                    new { permissionKey, request.ScopeKind, request.TenantId, request.ResourceType, request.ResourceId });
                await db.SaveChangesAsync(context.RequestAborted);
                await transaction.CommitAsync(context.RequestAborted);
                return Results.NoContent();
            }
            catch (InvalidOperationException exception)
            {
                await transaction.RollbackAsync(context.RequestAborted);
                return Results.Conflict(new { error = "access-change-rejected", detail = exception.Message });
            }
        });

        return endpoints;
    }

    private static async Task<bool> IsCsrfValid(HttpContext context, IAntiforgery antiforgery) =>
        await antiforgery.IsRequestValidAsync(context);

    private static void AddAudit(PlatformDbContext db, HttpContext context, string action, string targetType, string targetId, Guid? tenantId, object details)
    {
        var actor = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(),
            ActorUserId = Guid.TryParse(actor, out var actorId) ? actorId : null,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            TenantId = tenantId,
            DetailsJson = JsonSerializer.Serialize(details),
            CreatedUtc = DateTimeOffset.UtcNow
        });
    }

    private static string AssignmentScopeKey(Guid? tenantId) => tenantId is null ? "platform" : $"tenant:{tenantId.Value:N}";

    private static string GrantScopeKey(PermissionScope scope) => scope.Kind switch
    {
        PermissionScopeKind.Platform => "platform",
        PermissionScopeKind.Tenant => $"tenant:{Guid.Parse(scope.TenantId!).ToString("N")}",
        PermissionScopeKind.Resource => $"resource:{Guid.Parse(scope.TenantId!).ToString("N")}:{scope.ResourceType!.ToLowerInvariant()}:{scope.ResourceId!.ToLowerInvariant()}",
        _ => throw new InvalidOperationException("Unsupported permission scope.")
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{1,98}$", RegexOptions.CultureInvariant)]
    private static partial Regex StableKeyRegex();
}

public sealed record CreateGroupRequest(string Key, string Name, Guid? TenantId = null);
public sealed record SetPlatformUserActiveRequest(bool IsActive);
public sealed record CreateRoleRequest(string Name);
public sealed record AssignGroupRoleRequest(Guid? TenantId = null);
public sealed record SetPermissionGrantRequest(PermissionEffect Effect, PermissionScopeKind ScopeKind,
    Guid? TenantId = null, string? ResourceType = null, string? ResourceId = null);
public sealed record RemovePermissionGrantRequest(PermissionScopeKind ScopeKind,
    Guid? TenantId = null, string? ResourceType = null, string? ResourceId = null);

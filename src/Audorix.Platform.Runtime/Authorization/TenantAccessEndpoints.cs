using System.Security.Claims;
using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Audorix.Platform.Api.Settings;
using Microsoft.AspNetCore.Identity;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Authorization;

public static partial class TenantAccessEndpoints
{
    public static IEndpointRouteBuilder MapTenantAccessEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/tenant/access")
            .RequireAuthorization("tenant.access.manage")
            .WithTags("Tenant access");

        api.MapGet("/invitations", async (HttpContext context, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var now = DateTime.UtcNow;
            var invitations = await db.PlatformTenantInvitations.AsNoTracking()
                .Where(item => item.TenantId == tenantId && item.AcceptedUtc == null && item.RevokedUtc == null && item.ExpiresUtc > now)
                .OrderByDescending(item => item.CreatedUtc)
                .Select(item => new { item.Id, item.Email, item.CreatedUtc, item.ExpiresUtc })
                .ToArrayAsync(cancellationToken);
            return Results.Ok(invitations);
        });

        api.MapPost("/invitations", async (CreateTenantInvitationRequest request, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, UserManager<PlatformUser> users,
            PlatformEmailService email, IConfiguration configuration, IHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var address = request?.Email?.Trim() ?? string.Empty;
            if (address.Length is < 3 or > 256 || address.Any(char.IsControl) || !MailAddress.TryCreate(address, out var parsedAddress) ||
                !string.Equals(parsedAddress.Address, address, StringComparison.OrdinalIgnoreCase))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["Enter a valid email address of at most 256 characters."] });
            if (!PlatformPublicUrl.TryGetBaseUri(configuration, environment, out var baseUri))
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Tenant invitations are not configured.");

            var normalizedEmail = users.NormalizeEmail(address);
            var invitedUser = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == normalizedEmail, cancellationToken);
            if (invitedUser is { IsActive: false }) return Results.Conflict(new { error = "invited-account-inactive" });
            if (invitedUser is not null && await db.PlatformTenantMemberships.AnyAsync(item => item.TenantId == tenantId && item.UserId == invitedUser.Id && item.IsActive, cancellationToken))
                return Results.Conflict(new { error = "user-is-already-tenant-member" });

            var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            var tenant = await db.PlatformTenants.AsNoTracking().SingleOrDefaultAsync(item => item.Id == tenantId && item.IsActive, cancellationToken);
            if (tenant is null) return Results.NotFound();

            var now = DateTime.UtcNow;
            var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var invitation = new PlatformTenantInvitationEntity
            {
                Id = Guid.NewGuid(), TenantId = tenantId, InvitedByUserId = actorId, InvitedUserId = invitedUser?.Id,
                Email = invitedUser?.Email ?? address, NormalizedEmail = normalizedEmail ?? address.ToUpperInvariant(),
                TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))),
                CreatedUtc = now, ExpiresUtc = now.AddDays(7)
            };

            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken))
            {
                var priorInvitations = await db.PlatformTenantInvitations.Where(item => item.TenantId == tenantId &&
                    item.NormalizedEmail == invitation.NormalizedEmail && item.AcceptedUtc == null && item.RevokedUtc == null)
                    .ToArrayAsync(cancellationToken);
                foreach (var prior in priorInvitations) prior.RevokedUtc = now;
                db.PlatformTenantInvitations.Add(invitation);
                AddAudit(db, context, "tenant.invitation.created", "tenant-invitation", invitation.Id, tenantId,
                    new { invitedUserId = invitedUser?.Id, invitation.ExpiresUtc, replacedInvitationCount = priorInvitations.Length });
                try { await db.SaveChangesAsync(cancellationToken); }
                catch (DbUpdateException) { return Results.Conflict(new { error = "invitation-conflict" }); }
                await transaction.CommitAsync(cancellationToken);
            }

            var invitationUri = new UriBuilder(baseUri)
            {
                Fragment = $"invite={invitation.Id:D}&token={Uri.EscapeDataString(token)}&email={Uri.EscapeDataString(invitation.Email)}"
            }.Uri;
            var preferredLanguage = invitedUser?.PreferredLanguage ?? request?.Language;
            var language = preferredLanguage switch { "es" => "es", "ro" => "ro", _ => "en" };
            var safeTenantName = tenant.Name.Replace("\r", " ").Replace("\n", " ");
            var subject = language switch
            {
                "es" => $"Invitaci\u00F3n a {safeTenantName}",
                "ro" => $"Invita\u021Bie la {safeTenantName}",
                _ => $"Invitation to {safeTenantName}"
            };
            var expires = invitation.ExpiresUtc.ToString("u", CultureInfo.InvariantCulture);
            var body = language switch
            {
                "es" => $"Has recibido una invitaci\u00F3n para unirte a {safeTenantName}. Abre el enlace para aceptar o crear tu cuenta:\n{invitationUri}\n\nEl enlace caduca el {expires} UTC.",
                "ro" => $"Ai primit o invita\u021Bie pentru a te al\u0103tura la {safeTenantName}. Deschide linkul pentru a accepta sau a crea contul:\n{invitationUri}\n\nLinkul expir\u0103 la {expires} UTC.",
                _ => $"You have been invited to join {safeTenantName}. Open the link to accept or create your account:\n{invitationUri}\n\nThis link expires at {expires} UTC."
            };

            try { await email.SendAsync(invitation.Email, subject, body, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch
            {
                invitation.RevokedUtc = DateTime.UtcNow;
                AddAudit(db, context, "tenant.invitation.delivery-failed", "tenant-invitation", invitation.Id, tenantId,
                    new { invitedUserId = invitedUser?.Id });
                await db.SaveChangesAsync(cancellationToken);
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Invitation email could not be sent.");
            }

            return Results.Created($"/api/tenant/access/invitations/{invitation.Id}",
                new { invitation.Id, invitation.Email, invitation.ExpiresUtc });
        });

        api.MapDelete("/invitations/{invitationId:guid}", async (Guid invitationId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var invitation = await db.PlatformTenantInvitations.SingleOrDefaultAsync(item =>
                item.Id == invitationId && item.TenantId == tenantId && item.AcceptedUtc == null && item.RevokedUtc == null,
                cancellationToken);
            if (invitation is null) return Results.NotFound();
            invitation.RevokedUtc = DateTime.UtcNow;
            AddAudit(db, context, "tenant.invitation.revoked", "tenant-invitation", invitation.Id, tenantId,
                new { invitedUserId = invitation.InvitedUserId });
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

        endpoints.MapPost("/api/tenant/invitations/{invitationId:guid}/accept", async (Guid invitationId,
            AcceptTenantInvitationRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (request is null || request.Token is null || request.Token.Length is < 32 or > 128) return Results.NotFound();
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(item => item.Id == userId && item.IsActive, cancellationToken);
            if (user?.NormalizedEmail is null) return Results.Unauthorized();

            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var invitation = await db.PlatformTenantInvitations.SingleOrDefaultAsync(item => item.Id == invitationId,
                cancellationToken);
            if (invitation is null || invitation.AcceptedUtc is not null || invitation.RevokedUtc is not null ||
                invitation.ExpiresUtc <= DateTime.UtcNow || invitation.InvitedUserId is Guid invitedUserId && invitedUserId != userId ||
                !string.Equals(invitation.NormalizedEmail, user.NormalizedEmail, StringComparison.Ordinal)) return Results.NotFound();
            if (!HasValidInvitationToken(invitation, request.Token))
                return Results.NotFound();

            var membership = await db.PlatformTenantMemberships.SingleOrDefaultAsync(item =>
                item.TenantId == invitation.TenantId && item.UserId == userId, cancellationToken);
            if (membership is null) db.PlatformTenantMemberships.Add(new PlatformTenantMembershipEntity
                { TenantId = invitation.TenantId, UserId = userId, IsActive = true });
            else membership.IsActive = true;
            invitation.InvitedUserId = userId;
            invitation.AcceptedUtc = DateTime.UtcNow;
            AddAudit(db, context, "tenant.invitation.accepted", "tenant-invitation", invitation.Id, invitation.TenantId,
                new { userId });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            var tenantName = await db.PlatformTenants.AsNoTracking().Where(item => item.Id == invitation.TenantId)
                .Select(item => item.Name).SingleOrDefaultAsync(cancellationToken);
            return Results.Ok(new { invitation.TenantId, tenantName });
        }).RequireAuthorization().WithTags("Tenant invitations");

        endpoints.MapPost("/api/tenant/invitations/{invitationId:guid}/register", async (Guid invitationId,
            RegisterTenantInvitationRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, UserManager<PlatformUser> users, SignInManager<PlatformUser> signIn,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (request is null || request.Token is null || request.Token.Length is < 32 or > 128 ||
                string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Trim().Length > 160 ||
                string.IsNullOrWhiteSpace(request.Password) || request.Password.Length > 256)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["registration"] = ["Provide a name and a password that meets the security policy."] });

            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var invitation = await db.PlatformTenantInvitations.SingleOrDefaultAsync(item => item.Id == invitationId,
                cancellationToken);
            if (invitation is null || invitation.InvitedUserId is not null || invitation.AcceptedUtc is not null ||
                invitation.RevokedUtc is not null || invitation.ExpiresUtc <= DateTime.UtcNow ||
                !HasValidInvitationToken(invitation, request.Token)) return Results.NotFound();
            var tenant = await db.PlatformTenants.SingleOrDefaultAsync(item => item.Id == invitation.TenantId && item.IsActive,
                cancellationToken);
            if (tenant is null) return Results.NotFound();

            var existingUser = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == invitation.NormalizedEmail,
                cancellationToken);
            if (existingUser is not null)
                return Results.Conflict(new { error = "invitation-account-already-exists" });

            var language = request.Language switch { "es" => "es", "ro" => "ro", _ => "en" };
            var user = new PlatformUser
            {
                Id = Guid.NewGuid(), UserName = invitation.Email, Email = invitation.Email, EmailConfirmed = true,
                IsActive = true, DisplayName = request.DisplayName.Trim(), PreferredLanguage = language
            };
            var createResult = await users.CreateAsync(user, request.Password);
            if (!createResult.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                if (createResult.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
                    return Results.Conflict(new { error = "invitation-account-already-exists" });
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["password"] = createResult.Errors.Select(error => error.Description).ToArray()
                });
            }

            db.PlatformTenantMemberships.Add(new PlatformTenantMembershipEntity
                { TenantId = invitation.TenantId, UserId = user.Id, IsActive = true });
            invitation.InvitedUserId = user.Id;
            invitation.AcceptedUtc = DateTime.UtcNow;
            AddAudit(db, context, "tenant.invitation.account-registered", "tenant-invitation", invitation.Id,
                invitation.TenantId, new { userId = user.Id });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Results.Conflict(new { error = "invitation-registration-conflict" });
            }

            await signIn.SignInAsync(user, isPersistent: false);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { tenantId = tenant.Id, tenantName = tenant.Name, userId = user.Id, email = user.Email, displayName = user.DisplayName });
        }).RequireRateLimiting("auth-enrollment").WithTags("Tenant invitations");

        api.MapGet("/members", async (HttpContext context, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var members = await db.PlatformTenantMemberships.AsNoTracking()
                .Where(item => item.TenantId == tenantId && item.IsActive)
                .Join(db.Users.AsNoTracking().Where(user => user.IsActive), membership => membership.UserId, user => user.Id,
                    (_, user) => new { user.Id, user.Email, user.DisplayName })
                .OrderBy(user => user.Email).ToArrayAsync(cancellationToken);
            return Results.Ok(members);
        });

        api.MapGet("/groups", async (HttpContext context, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var groups = await db.AccessGroups.AsNoTracking().Where(group => group.TenantId == tenantId)
                .OrderBy(group => group.Name).ToArrayAsync(cancellationToken);
            var groupIds = groups.Select(group => group.Id).ToArray();
            var memberCounts = await db.GroupMemberships.AsNoTracking().Where(item => groupIds.Contains(item.GroupId) && item.IsActive)
                .GroupBy(item => item.GroupId).Select(group => new { GroupId = group.Key, Count = group.Count() })
                .ToDictionaryAsync(item => item.GroupId, item => item.Count, cancellationToken);
            var assignments = await db.GroupRoleAssignments.AsNoTracking()
                .Where(item => groupIds.Contains(item.GroupId) && item.TenantId == tenantId).ToArrayAsync(cancellationToken);
            var roles = await db.Roles.AsNoTracking().ToDictionaryAsync(role => role.Id, role => role.Name, cancellationToken);
            return Results.Ok(groups.Select(group => new
            {
                group.Id, group.Key, group.Name, group.IsProtected,
                MemberCount = memberCounts.GetValueOrDefault(group.Id),
                Roles = assignments.Where(item => item.GroupId == group.Id)
                    .Select(item => new { item.RoleId, Name = roles.GetValueOrDefault(item.RoleId) })
            }));
        });

        api.MapPost("/groups", async (CreateTenantGroupRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var key = request?.Key?.Trim() ?? string.Empty;
            var name = request?.Name?.Trim() ?? string.Empty;
            if (!StableKeyRegex().IsMatch(key) || name.Length is < 1 or > 160)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["group"] = ["Provide a stable key and a name of at most 160 characters."] });
            if (await db.AccessGroups.AnyAsync(group => group.TenantId == tenantId && group.Key == key, cancellationToken))
                return Results.Conflict(new { error = "group-key-already-exists" });

            var group = new AccessGroupEntity { Id = Guid.NewGuid(), Key = key, Name = name, TenantId = tenantId };
            db.AccessGroups.Add(group);
            AddAudit(db, context, "tenant.access.group.created", "group", group.Id, tenantId, new { group.Key, group.Name });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException) { return Results.Conflict(new { error = "group-key-already-exists" }); }
            return Results.Created($"/api/tenant/access/groups/{group.Id}", new { group.Id, group.Key, group.Name });
        });

        api.MapGet("/groups/{groupId:guid}/members", async (Guid groupId, HttpContext context, PlatformDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await db.AccessGroups.AnyAsync(group => group.Id == groupId && group.TenantId == tenantId, cancellationToken))
                return Results.NotFound();
            var members = await db.GroupMemberships.AsNoTracking().Where(item => item.GroupId == groupId && item.IsActive)
                .Join(db.PlatformTenantMemberships.AsNoTracking().Where(item => item.TenantId == tenantId && item.IsActive),
                    membership => membership.UserId, tenantMembership => tenantMembership.UserId, (membership, _) => membership)
                .Join(db.Users.AsNoTracking().Where(user => user.IsActive), membership => membership.UserId, user => user.Id,
                    (_, user) => new { user.Id, user.Email, user.DisplayName })
                .OrderBy(user => user.Email).ToArrayAsync(cancellationToken);
            return Results.Ok(members);
        });

        api.MapPost("/groups/{groupId:guid}/members/{userId:guid}", async (Guid groupId, Guid userId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await db.AccessGroups.AnyAsync(group => group.Id == groupId && group.TenantId == tenantId, cancellationToken)) return Results.NotFound();
            if (!await db.PlatformTenantMemberships.AnyAsync(item => item.TenantId == tenantId && item.UserId == userId && item.IsActive,
                    cancellationToken) || !await db.Users.AnyAsync(user => user.Id == userId && user.IsActive, cancellationToken))
                return Results.NotFound(new { error = "active-tenant-member-not-found" });
            if (await db.GroupMemberships.AnyAsync(item => item.GroupId == groupId && item.UserId == userId, cancellationToken))
                return Results.Conflict(new { error = "group-membership-already-exists" });

            db.GroupMemberships.Add(new GroupMembershipEntity { GroupId = groupId, UserId = userId });
            AddAudit(db, context, "tenant.access.group.member.added", "group", groupId, tenantId, new { userId });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException) { return Results.Conflict(new { error = "group-membership-already-exists" }); }
            return Results.NoContent();
        });

        api.MapDelete("/groups/{groupId:guid}/members/{userId:guid}", async (Guid groupId, Guid userId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, IAccessControlSnapshotStore snapshots,
            AccessControlEvaluator evaluator, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await db.AccessGroups.AnyAsync(group => group.Id == groupId && group.TenantId == tenantId, cancellationToken)) return Results.NotFound();
            var membership = await db.GroupMemberships.SingleOrDefaultAsync(item => item.GroupId == groupId && item.UserId == userId, cancellationToken);
            if (membership is null) return Results.NotFound();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var current = await snapshots.ReadAsync(cancellationToken);
            var proposed = current with { Memberships = current.Memberships.Where(item =>
                !string.Equals(item.GroupId, groupId.ToString(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.UserId, userId.ToString(), StringComparison.OrdinalIgnoreCase)).ToArray() };
            if (await RemovesLastTenantAdministratorAsync(db, evaluator, tenantId, current, proposed, cancellationToken))
                return Results.Conflict(new { error = "last-tenant-administrator" });
            db.GroupMemberships.Remove(membership);
            AddAudit(db, context, "tenant.access.group.member.removed", "group", groupId, tenantId, new { userId });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });

        api.MapPost("/groups/{groupId:guid}/roles/{roleId:guid}", async (Guid groupId, Guid roleId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await db.AccessGroups.AnyAsync(group => group.Id == groupId && group.TenantId == tenantId, cancellationToken) ||
                !await db.Roles.AnyAsync(role => role.Id == roleId, cancellationToken)) return Results.NotFound();
            if (await db.GroupRoleAssignments.AnyAsync(item => item.GroupId == groupId && item.RoleId == roleId && item.TenantId == tenantId, cancellationToken))
                return Results.Conflict(new { error = "group-role-already-assigned" });
            db.GroupRoleAssignments.Add(new GroupRoleAssignmentEntity
            {
                Id = Guid.NewGuid(), GroupId = groupId, RoleId = roleId, TenantId = tenantId,
                AssignmentScopeKey = $"tenant:{tenantId:N}"
            });
            AddAudit(db, context, "tenant.access.group.role.assigned", "group", groupId, tenantId, new { roleId });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException) { return Results.Conflict(new { error = "group-role-already-assigned" }); }
            return Results.NoContent();
        });

        api.MapDelete("/groups/{groupId:guid}/roles/{roleId:guid}", async (Guid groupId, Guid roleId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, IAccessControlSnapshotStore snapshots,
            AccessControlEvaluator evaluator, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await db.AccessGroups.AnyAsync(group => group.Id == groupId && group.TenantId == tenantId, cancellationToken)) return Results.NotFound();
            var assignment = await db.GroupRoleAssignments.SingleOrDefaultAsync(item =>
                item.GroupId == groupId && item.RoleId == roleId && item.TenantId == tenantId, cancellationToken);
            if (assignment is null) return Results.NotFound();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var current = await snapshots.ReadAsync(cancellationToken);
            var proposed = current with { GroupRoles = current.GroupRoles.Where(item =>
                !string.Equals(item.GroupId, groupId.ToString(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.RoleId, roleId.ToString(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.TenantId, tenantId.ToString(), StringComparison.OrdinalIgnoreCase)).ToArray() };
            if (await RemovesLastTenantAdministratorAsync(db, evaluator, tenantId, current, proposed, cancellationToken))
                return Results.Conflict(new { error = "last-tenant-administrator" });
            db.GroupRoleAssignments.Remove(assignment);
            AddAudit(db, context, "tenant.access.group.role.revoked", "group", groupId, tenantId, new { roleId });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });

        api.MapGet("/roles", async (HttpContext context, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var roles = await db.Roles.AsNoTracking().OrderBy(role => role.Name).ToArrayAsync(cancellationToken);
            var grants = await db.RolePermissionGrants.AsNoTracking()
                .Where(grant => grant.ScopeKind == (int)PermissionScopeKind.Tenant && grant.TenantId == tenantId)
                .ToArrayAsync(cancellationToken);
            return Results.Ok(roles.Select(role => new
            {
                role.Id, role.Name,
                Permissions = grants.Where(grant => grant.RoleId == role.Id)
                    .Select(grant => new { grant.PermissionKey, Effect = (PermissionEffect)grant.Effect })
            }));
        });

        api.MapPut("/roles/{roleId:guid}/permissions/{permissionKey}", async (Guid roleId, string permissionKey,
            SetTenantPermissionRequest request, HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
            PermissionCatalog permissions, IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
            CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!permissions.Contains(permissionKey)) return Results.NotFound(new { error = "unknown-permission" });
            if (!Enum.IsDefined(request.Effect)) return Results.BadRequest(new { error = "invalid-effect" });
            if (!await db.Roles.AnyAsync(role => role.Id == roleId, cancellationToken)) return Results.NotFound();

            var scopeKey = $"tenant:{tenantId:N}";
            var grant = await db.RolePermissionGrants.SingleOrDefaultAsync(item => item.RoleId == roleId &&
                item.PermissionKey == permissionKey && item.ScopeKey == scopeKey, cancellationToken);
            if (grant is null)
            {
                grant = new RolePermissionGrantEntity { Id = Guid.NewGuid(), RoleId = roleId, PermissionKey = permissionKey, ScopeKey = scopeKey };
                db.RolePermissionGrants.Add(grant);
            }
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            grant.Effect = (int)request.Effect;
            grant.ScopeKind = (int)PermissionScopeKind.Tenant;
            grant.TenantId = tenantId;
            grant.ResourceType = null;
            grant.ResourceId = null;
            grant.ChangedUtc = DateTimeOffset.UtcNow;
            var current = await snapshots.ReadAsync(cancellationToken);
            var proposedGrants = current.Grants.Where(item =>
                !string.Equals(item.RoleId, roleId.ToString(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.PermissionKey, permissionKey, StringComparison.OrdinalIgnoreCase) ||
                item.Scope.Kind != PermissionScopeKind.Tenant ||
                !string.Equals(item.Scope.TenantId, tenantId.ToString(), StringComparison.OrdinalIgnoreCase))
                .Append(new RolePermissionGrant(roleId.ToString(), permissionKey, request.Effect, PermissionScope.Tenant(tenantId.ToString())))
                .ToArray();
            var proposed = current with { Grants = proposedGrants };
            if (await RemovesLastTenantAdministratorAsync(db, evaluator, tenantId, current, proposed, cancellationToken))
                return Results.Conflict(new { error = "last-tenant-administrator" });
            AddAudit(db, context, "tenant.access.role.permission.set", "role", roleId, tenantId,
                new { permissionKey, request.Effect });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException) { return Results.Conflict(new { error = "permission-grant-conflict" }); }
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });

        api.MapDelete("/roles/{roleId:guid}/permissions/{permissionKey}", async (Guid roleId, string permissionKey,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            var scopeKey = $"tenant:{tenantId:N}";
            var grant = await db.RolePermissionGrants.SingleOrDefaultAsync(item => item.RoleId == roleId &&
                item.PermissionKey == permissionKey && item.ScopeKey == scopeKey, cancellationToken);
            if (grant is null || grant.ScopeKind != (int)PermissionScopeKind.Tenant || grant.TenantId != tenantId) return Results.NotFound();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var current = await snapshots.ReadAsync(cancellationToken);
            var proposed = current with { Grants = current.Grants.Where(item =>
                !string.Equals(item.RoleId, roleId.ToString(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(item.PermissionKey, permissionKey, StringComparison.OrdinalIgnoreCase) ||
                item.Scope.Kind != PermissionScopeKind.Tenant ||
                !string.Equals(item.Scope.TenantId, tenantId.ToString(), StringComparison.OrdinalIgnoreCase)).ToArray() };
            if (await RemovesLastTenantAdministratorAsync(db, evaluator, tenantId, current, proposed, cancellationToken))
                return Results.Conflict(new { error = "last-tenant-administrator" });
            db.RolePermissionGrants.Remove(grant);
            AddAudit(db, context, "tenant.access.role.permission.removed", "role", roleId, tenantId, new { permissionKey });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });

        return endpoints;
    }

    private static bool TryTenantId(HttpContext context, out Guid tenantId) =>
        Guid.TryParse(context.Request.Headers["X-Tenant-Id"].ToString(), out tenantId);

    private static async Task<bool> RemovesLastTenantAdministratorAsync(PlatformDbContext db, AccessControlEvaluator evaluator,
        Guid tenantId, AccessControlSnapshot current, AccessControlSnapshot proposed, CancellationToken cancellationToken)
    {
        var tenantUsers = await db.PlatformTenantMemberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenantId && membership.IsActive)
            .Join(db.Users.AsNoTracking().Where(user => user.IsActive), membership => membership.UserId, user => user.Id,
                (_, user) => user.Id.ToString()).ToArrayAsync(cancellationToken);
        var requestUsers = tenantUsers.Select(userId => new AccessRequest(userId, "tenant.access.manage", tenantId.ToString())).ToArray();
        var hadAdministrator = requestUsers.Any(request => evaluator.Evaluate(current, request).Allowed);
        return hadAdministrator && !requestUsers.Any(request => evaluator.Evaluate(proposed, request).Allowed);
    }

    private static void AddAudit(PlatformDbContext db, HttpContext context, string action, string targetType,
        Guid targetId, Guid tenantId, object details)
    {
        var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(), ActorUserId = Guid.TryParse(actor, out var actorId) ? actorId : null,
            Action = action, TargetType = targetType, TargetId = targetId.ToString(), TenantId = tenantId,
            DetailsJson = JsonSerializer.Serialize(details), CreatedUtc = DateTimeOffset.UtcNow
        });
    }

    private static bool HasValidInvitationToken(PlatformTenantInvitationEntity invitation, string token)
    {
        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        var storedHash = Convert.FromHexString(invitation.TokenHash);
        return storedHash.Length == suppliedHash.Length && CryptographicOperations.FixedTimeEquals(storedHash, suppliedHash);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{1,98}$", RegexOptions.CultureInvariant)]
    private static partial Regex StableKeyRegex();
}

public sealed record CreateTenantGroupRequest(string Key, string Name);
public sealed record SetTenantPermissionRequest(PermissionEffect Effect);
public sealed record CreateTenantInvitationRequest(string Email, string? Language = null);
public sealed record AcceptTenantInvitationRequest(string Token);
public sealed record RegisterTenantInvitationRequest(string Token, string DisplayName, string Password, string? Language = null);

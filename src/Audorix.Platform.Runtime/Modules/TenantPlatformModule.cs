using System.Security.Claims;
using System.Text.Json;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Modules;

public sealed class PlatformTenantContext(PlatformDbContext db)
{
    public async Task<Guid?> ResolveAsync(HttpContext context, Guid userId, CancellationToken cancellationToken)
    {
        var rawTenantId = context.Request.Headers["X-Tenant-Id"].ToString();
        if (string.IsNullOrWhiteSpace(rawTenantId)) return null;
        if (!Guid.TryParse(rawTenantId, out var tenantId)) throw new PlatformTenantAccessException();
        var isMember = await db.PlatformTenantMemberships.AsNoTracking().AnyAsync(membership =>
            membership.TenantId == tenantId && membership.UserId == userId && membership.IsActive &&
            db.PlatformTenants.Any(tenant => tenant.Id == tenantId && tenant.IsActive), cancellationToken);
        if (!isMember) throw new PlatformTenantAccessException();
        return tenantId;
    }
}

public sealed class PlatformTenantAccessException : Exception { }

/// <summary>Checks that a service's explicit tenant agrees with the authenticated request tenant.</summary>
public sealed class PlatformTenantRequestScope(IHttpContextAccessor httpContextAccessor, PlatformTenantContext tenantContext)
{
    public async Task<Guid> RequireTenantIdAsync(CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext;
        if (context?.User.Identity?.IsAuthenticated != true) throw new PlatformTenantAccessException();
        var rawUserId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (!Guid.TryParse(rawUserId, out var userId)) throw new PlatformTenantAccessException();
        return await tenantContext.ResolveAsync(context, userId, cancellationToken) ?? throw new PlatformTenantAccessException();
    }

    public void EnsureBackgroundWorker()
    {
        if (httpContextAccessor.HttpContext is not null) throw new PlatformTenantAccessException();
    }

    public async Task EnsureMatchesAsync(Guid? tenantId, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null) return; // Trusted in-process background work has no HTTP request.

        var rawUserId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (!Guid.TryParse(rawUserId, out var userId))
        {
            if (tenantId is null && context.User.Identity?.IsAuthenticated != true &&
                string.IsNullOrWhiteSpace(context.Request.Headers["X-Tenant-Id"])) return;
            throw new PlatformTenantAccessException();
        }

        var requestTenantId = await tenantContext.ResolveAsync(context, userId, cancellationToken);
        if (requestTenantId != tenantId) throw new PlatformTenantAccessException();
    }
}

internal sealed class TenantPlatformModule : IPlatformModule
{
    public PlatformModuleDescriptor Descriptor { get; } = new("tenants", "Tenants", ["persistence", "identity", "access-control", "settings"]);
    public void RegisterServices(WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<PlatformTenantContext>();
        builder.Services.AddScoped<PlatformTenantRequestScope>();
        builder.Services.AddScoped<PlatformTenantDataScope>();
    }
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPlatformTenantEndpoints();
        endpoints.MapTenantAccessEndpoints();
        endpoints.MapTenantAuthProviderEndpoints();
    }
}

public static class PlatformTenantEndpoints
{
    public static IEndpointRouteBuilder MapPlatformTenantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/platform/tenants/admin")
            .RequireAuthorization("platform.settings.manage").WithTags("Tenants");
        admin.MapGet("", async (PlatformDbContext db, CancellationToken cancellationToken) =>
            Results.Ok(await db.PlatformTenants.AsNoTracking().OrderBy(item => item.Name)
                .Select(item => new { item.Id, item.Name, item.Slug, item.IsActive, item.CreatedUtc }).ToListAsync(cancellationToken)));
        admin.MapPost("", async (CreatePlatformTenantRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var name = request.Name?.Trim() ?? string.Empty;
            var slug = request.Slug?.Trim().ToLowerInvariant() ?? string.Empty;
            if (name.Length is < 2 or > 160 || slug.Length is < 2 or > 80 || slug.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["tenant"] = ["Enter a tenant name and a slug using letters, numbers, and hyphens."] });
            if (await db.PlatformTenants.AnyAsync(item => item.Slug == slug, cancellationToken))
                return Results.Conflict(new { error = "tenant-slug-already-exists" });
            var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            var tenant = new PlatformTenantEntity { Id = Guid.NewGuid(), Name = name, Slug = slug, CreatedByUserId = actorId };
            db.PlatformTenants.Add(tenant);
            db.PlatformTenantMemberships.Add(new PlatformTenantMembershipEntity { TenantId = tenant.Id, UserId = actorId });
            db.AccessAuditRecords.Add(new AccessAuditRecord { Id = Guid.NewGuid(), ActorUserId = actorId,
                Action = "platform.tenant.created", TargetType = "tenant", TargetId = tenant.Id.ToString(), TenantId = tenant.Id,
                DetailsJson = JsonSerializer.Serialize(new { tenant.Name, tenant.Slug }) });
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/platform/tenants/admin/{tenant.Id}", new { tenant.Id, tenant.Name, tenant.Slug, tenant.IsActive, tenant.CreatedUtc });
        });
        admin.MapPost("/{tenantId:guid}/members", async (Guid tenantId, AddPlatformTenantMemberRequest request,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var tenant = await db.PlatformTenants.SingleOrDefaultAsync(item => item.Id == tenantId && item.IsActive, cancellationToken);
            if (tenant is null) return Results.NotFound();
            var user = await db.Users.SingleOrDefaultAsync(item => item.NormalizedEmail == request.Email.Trim().ToUpperInvariant() && item.IsActive, cancellationToken);
            if (user is null) return Results.NotFound(new { error = "active-user-not-found" });
            var membership = await db.PlatformTenantMemberships.SingleOrDefaultAsync(item => item.TenantId == tenantId && item.UserId == user.Id, cancellationToken);
            if (membership is null) db.PlatformTenantMemberships.Add(new PlatformTenantMembershipEntity { TenantId = tenantId, UserId = user.Id });
            else if (!membership.IsActive) membership.IsActive = true;
            var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            db.AccessAuditRecords.Add(new AccessAuditRecord { Id = Guid.NewGuid(), ActorUserId = actorId, TenantId = tenantId,
                Action = "platform.tenant.member.added", TargetType = "tenant-member", TargetId = user.Id.ToString(),
                DetailsJson = JsonSerializer.Serialize(new { user.Id }) });
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new { tenantId, userId = user.Id, user.Email, active = true });
        });
        admin.MapDelete("/{tenantId:guid}/members/{userId:guid}", async (Guid tenantId, Guid userId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var membership = await db.PlatformTenantMemberships.SingleOrDefaultAsync(item => item.TenantId == tenantId && item.UserId == userId, cancellationToken);
            if (membership is null) return Results.NotFound();
            membership.IsActive = false;
            var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (Guid.TryParse(actor, out var actorId))
                db.AccessAuditRecords.Add(new AccessAuditRecord { Id = Guid.NewGuid(), ActorUserId = actorId, TenantId = tenantId,
                    Action = "platform.tenant.member.removed", TargetType = "tenant-member", TargetId = userId.ToString(),
                    DetailsJson = JsonSerializer.Serialize(new { userId }) });
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

        endpoints.MapGet("/api/platform/tenants", async (HttpContext context, PlatformDbContext db, CancellationToken cancellationToken) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var tenants = await db.PlatformTenantMemberships.AsNoTracking().Where(item => item.UserId == userId && item.IsActive)
                .Join(db.PlatformTenants.AsNoTracking().Where(item => item.IsActive), membership => membership.TenantId, tenant => tenant.Id,
                    (_, tenant) => new { tenant.Id, tenant.Name, tenant.Slug })
                .OrderBy(item => item.Name).ToListAsync(cancellationToken);
            return Results.Ok(new { tenants });
        }).RequireAuthorization().WithTags("Tenants");
        endpoints.MapGet("/api/platform/tenants/current", async (HttpContext context, PlatformTenantContext tenantContext,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, CancellationToken cancellationToken) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            try
            {
                var tenantId = await tenantContext.ResolveAsync(context, userId, cancellationToken);
                if (tenantId is null) return Results.Ok(new { tenantId, canManageAccess = false });
                var snapshot = await snapshots.ReadForUserAsync(userId.ToString(), cancellationToken);
                var canManageAccess = evaluator.Evaluate(snapshot, new AccessRequest(userId.ToString(), "tenant.access.manage", tenantId.ToString())).Allowed ||
                                      evaluator.Evaluate(snapshot, new AccessRequest(userId.ToString(), "platform.access.manage")).Allowed;
                return Results.Ok(new { tenantId, canManageAccess });
            }
            catch (PlatformTenantAccessException) { return Results.Forbid(); }
        }).RequireAuthorization().WithTags("Tenants");
        return endpoints;
    }
}

public sealed record CreatePlatformTenantRequest(string Name, string Slug);
public sealed record AddPlatformTenantMemberRequest(string Email);

using System.Security.Claims;
using System.Text.Json;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Modules;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Authorization;

public static class TenantAuthProviderEndpoints
{
    public static IEndpointRouteBuilder MapTenantAuthProviderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/tenant/auth/providers")
            .RequireAuthorization().WithTags("Tenant authentication");
        api.MapGet("", async (HttpContext context, PlatformDbContext db, ExternalAuthenticationCatalog catalog,
            IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator, PlatformTenantContext tenantContext,
            CancellationToken ct) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await CanManageTenantAsync(context, tenantId, snapshots, evaluator, tenantContext, ct)) return Results.Forbid();
            var enabledIds = await db.PlatformTenantAuthProviders.AsNoTracking()
                .Where(item => item.TenantId == tenantId && item.IsEnabled).Select(item => item.ProviderId).ToArrayAsync(ct);
            var providers = catalog.Providers.Select(provider => new
            {
                provider.Id, provider.DisplayName,
                enabled = enabledIds.Contains(provider.Id, StringComparer.OrdinalIgnoreCase)
            });
            return Results.Ok(new { tenantId, providers });
        });

        api.MapPut("/{providerId}", async (string providerId, SetTenantAuthProviderRequest request,
            HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
            ExternalAuthenticationCatalog catalog, IAccessControlSnapshotStore snapshots,
            AccessControlEvaluator evaluator, PlatformTenantContext tenantContext, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            if (!await CanManageTenantAsync(context, tenantId, snapshots, evaluator, tenantContext, ct)) return Results.Forbid();
            if (!catalog.TryGetById(providerId, out var provider)) return Results.NotFound(new { error = "provider-not-configured-by-host" });
            if (!await db.PlatformTenants.AnyAsync(tenant => tenant.Id == tenantId && tenant.IsActive, ct)) return Results.NotFound();

            var row = await db.PlatformTenantAuthProviders.SingleOrDefaultAsync(item => item.TenantId == tenantId && item.ProviderId == provider.Id, ct);
            if (row is null)
            {
                row = new PlatformTenantAuthProviderEntity { TenantId = tenantId, ProviderId = provider.Id };
                db.PlatformTenantAuthProviders.Add(row);
            }
            row.IsEnabled = request.Enabled;
            row.ChangedUtc = DateTimeOffset.UtcNow;
            var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
            row.ChangedByUserId = actorId;
            db.AccessAuditRecords.Add(new AccessAuditRecord
            {
                Id = Guid.NewGuid(), ActorUserId = actorId, TenantId = tenantId,
                Action = "tenant.auth.provider.updated", TargetType = "auth-provider", TargetId = provider.Id,
                DetailsJson = JsonSerializer.Serialize(new { provider.Id, request.Enabled }), CreatedUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { provider.Id, provider.DisplayName, enabled = row.IsEnabled });
        });
        return endpoints;
    }

    private static bool TryTenantId(HttpContext context, out Guid tenantId) =>
        Guid.TryParse(context.Request.Headers["X-Tenant-Id"].ToString(), out tenantId);

    private static async Task<bool> CanManageTenantAsync(HttpContext context, Guid tenantId,
        IAccessControlSnapshotStore snapshots, AccessControlEvaluator evaluator,
        PlatformTenantContext tenantContext, CancellationToken cancellationToken)
    {
        var rawUserId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (!Guid.TryParse(rawUserId, out var userId)) return false;
        var snapshot = await snapshots.ReadForUserAsync(rawUserId, cancellationToken);
        if (evaluator.Evaluate(snapshot, new AccessRequest(rawUserId, "platform.access.manage")).Allowed) return true;
        try
        {
            var requestTenantId = await tenantContext.ResolveAsync(context, userId, cancellationToken);
            return requestTenantId == tenantId && evaluator.Evaluate(snapshot,
                new AccessRequest(rawUserId, "tenant.access.manage", tenantId.ToString())).Allowed;
        }
        catch (PlatformTenantAccessException) { return false; }
    }
}

public sealed record SetTenantAuthProviderRequest(bool Enabled);

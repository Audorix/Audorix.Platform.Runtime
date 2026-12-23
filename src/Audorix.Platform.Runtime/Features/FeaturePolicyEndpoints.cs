using System.Security.Claims;
using System.Text.Json;
using Audorix.Platform.Api.Authorization;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Features;

public static class FeaturePolicyEndpoints
{
    public static IEndpointRouteBuilder MapFeaturePolicyEndpoints(this IEndpointRouteBuilder endpoints,
        ModuleCatalog modules, FeatureCatalog features)
    {
        var platform = endpoints.MapGroup("/api/platform/features/policy")
            .RequireAuthorization("platform.features.manage").WithTags("Feature policy");
        platform.MapGet("", async (PlatformDbContext db, IConfiguration configuration, CancellationToken ct) =>
            Results.Ok(await ListAsync(db, "platform", null, modules, features, configuration, ct)));
        platform.MapGet("/audit", async (PlatformDbContext db, CancellationToken ct) =>
            Results.Ok(await AuditAsync(db, null, ct)));
        platform.MapPut("/{targetType}/{targetId}", async (string targetType, string targetId,
            UpdateFeaturePolicyRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, IConfiguration configuration, CancellationToken ct) =>
            await UpdateAsync(targetType, targetId, request, null, "platform", context, antiforgery, db, modules, features, configuration, ct));

        var tenant = endpoints.MapGroup("/api/tenant/features/policy")
            .RequireAuthorization("tenant.access.manage").WithTags("Tenant feature policy");
        tenant.MapGet("", async (HttpContext context, PlatformDbContext db, ModuleCatalog moduleCatalog,
            FeatureCatalog featureCatalog, IConfiguration configuration, CancellationToken ct) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            return Results.Ok(await ListAsync(db, $"tenant:{tenantId:D}", tenantId, moduleCatalog, featureCatalog, configuration, ct));
        });
        tenant.MapGet("/audit", async (HttpContext context, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            return Results.Ok(await AuditAsync(db, tenantId, ct));
        });
        tenant.MapPut("/{targetType}/{targetId}", async (string targetType, string targetId,
            UpdateFeaturePolicyRequest request, HttpContext context, IAntiforgery antiforgery,
            PlatformDbContext db, ModuleCatalog moduleCatalog, FeatureCatalog featureCatalog, IConfiguration configuration, CancellationToken ct) =>
        {
            if (!TryTenantId(context, out var tenantId)) return Results.BadRequest(new { error = "tenant-context-required" });
            return await UpdateAsync(targetType, targetId, request, tenantId, $"tenant:{tenantId:D}", context,
                antiforgery, db, moduleCatalog, featureCatalog, configuration, ct);
        });
        return endpoints;
    }

    private static async Task<IResult> ListAsync(PlatformDbContext db, string scopeKey, Guid? tenantId,
        ModuleCatalog modules, FeatureCatalog features, IConfiguration configuration, CancellationToken ct)
    {
        var rows = await db.FeaturePolicies.AsNoTracking().Where(item => item.ScopeKey == scopeKey)
            .ToDictionaryAsync(item => $"{item.TargetType}:{item.TargetId}", ct);
        var globalRows = tenantId is null ? rows : await db.FeaturePolicies.AsNoTracking().Where(item => item.ScopeKey == "platform")
            .ToDictionaryAsync(item => $"{item.TargetType}:{item.TargetId}", ct);
        var entries = modules.Modules.Select(module => Entry("module", module.Id,
                configuration.GetValue($"Platform:Modules:{module.Id}:Visible", module.DefaultVisible),
                configuration.GetValue($"Platform:Modules:{module.Id}:Enabled", module.DefaultEnabled), rows, globalRows, tenantId))
            .Concat(features.Features.Select(feature => Entry("feature", feature.Id,
                configuration.GetValue($"Platform:Features:{feature.Id}:Visible", feature.DefaultVisible),
                configuration.GetValue($"Platform:Features:{feature.Id}:Enabled", feature.DefaultEnabled), rows, globalRows, tenantId)))
            .ToArray();
        return Results.Ok(new { scope = tenantId is null ? "platform" : "tenant", tenantId, items = entries });
    }

    private static object Entry(string type, string id, bool defaultVisible, bool defaultEnabled,
        IReadOnlyDictionary<string, FeaturePolicyEntity> rows, IReadOnlyDictionary<string, FeaturePolicyEntity> globalRows, Guid? tenantId)
    {
        var key = $"{type}:{id}";
        rows.TryGetValue($"{type}:{id}", out var row);
        globalRows.TryGetValue(key, out var globalRow);
        var globalVisible = globalRow?.Visible ?? defaultVisible;
        var globalEnabled = globalRow?.Enabled ?? defaultEnabled;
        return new
        {
            targetType = type, targetId = id,
            visible = tenantId is null ? globalVisible : globalVisible && (row?.Visible ?? true),
            enabled = tenantId is null ? globalEnabled : globalEnabled && (row?.Enabled ?? true),
            defaultVisible = tenantId is null ? defaultVisible : globalVisible,
            defaultEnabled = tenantId is null ? defaultEnabled : globalEnabled,
            platformVisible = globalVisible, platformEnabled = globalEnabled,
            policyVisible = row?.Visible, policyEnabled = row?.Enabled,
            isOverridden = row is not null,
            changedUtc = row?.ChangedUtc, row?.ChangedByUserId,
            tenantId
        };
    }

    private static async Task<object> AuditAsync(PlatformDbContext db, Guid? tenantId, CancellationToken ct)
    {
        var query = db.AccessAuditRecords.AsNoTracking()
            .Where(record => record.Action == "feature.policy.updated" && record.TenantId == tenantId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(record => record.CreatedUtc).ThenByDescending(record => record.Id)
            .Take(50).Select(record => new
            {
                record.Id, record.ActorUserId, record.TargetType, record.TargetId,
                record.DetailsJson, record.CreatedUtc
            }).ToArrayAsync(ct);
        return new { total, items };
    }

    private static async Task<IResult> UpdateAsync(string targetType, string targetId, UpdateFeaturePolicyRequest request,
        Guid? tenantId, string scopeKey, HttpContext context, IAntiforgery antiforgery, PlatformDbContext db,
        ModuleCatalog modules, FeatureCatalog features, IConfiguration configuration, CancellationToken ct)
    {
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
        targetType = targetType.ToLowerInvariant();
        if (targetType == "module")
        {
            if (!modules.TryGet(targetId, out var module)) return Results.NotFound();
            targetId = module.Id;
            if (tenantId is not null && ((request.Visible ?? true) && !GlobalValue(db, configuration, "module", targetId, "Visible", module.DefaultVisible) ||
                (request.Enabled ?? true) && !GlobalValue(db, configuration, "module", targetId, "Enabled", module.DefaultEnabled)))
                return Results.Conflict(new { error = "tenant-policy-cannot-enable-or-reveal-global-default-disabled-item" });
        }
        else if (targetType == "feature")
        {
            if (!features.TryGet(targetId, out var feature)) return Results.NotFound();
            targetId = feature.Id;
            if (tenantId is not null && ((request.Visible ?? true) && !GlobalValue(db, configuration, "feature", targetId, "Visible", feature.DefaultVisible) ||
                (request.Enabled ?? true) && !GlobalValue(db, configuration, "feature", targetId, "Enabled", feature.DefaultEnabled)))
                return Results.Conflict(new { error = "tenant-policy-cannot-enable-or-reveal-global-default-disabled-item" });
        }
        else return Results.BadRequest(new { error = "target-type-must-be-module-or-feature" });

        var actor = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(actor, out var actorId)) return Results.Unauthorized();
        var row = await db.FeaturePolicies.SingleOrDefaultAsync(item => item.ScopeKey == scopeKey &&
            item.TargetType == targetType && item.TargetId == targetId, ct);
        var oldState = row is null ? null : new { row.Visible, row.Enabled };
        if (request.Visible is null && request.Enabled is null)
        {
            if (row is not null) db.FeaturePolicies.Remove(row);
        }
        else
        {
            row ??= new FeaturePolicyEntity { Id = Guid.NewGuid(), ScopeKey = scopeKey, TenantId = tenantId, TargetType = targetType, TargetId = targetId };
            row.Visible = request.Visible; row.Enabled = request.Enabled; row.ChangedUtc = DateTimeOffset.UtcNow; row.ChangedByUserId = actorId;
            if (db.Entry(row).State == EntityState.Detached) db.FeaturePolicies.Add(row);
        }
        db.AccessAuditRecords.Add(new AccessAuditRecord
        {
            Id = Guid.NewGuid(), ActorUserId = actorId, Action = "feature.policy.updated", TargetType = targetType,
            TargetId = targetId, TenantId = tenantId,
            DetailsJson = JsonSerializer.Serialize(new { old = oldState, request.Visible, request.Enabled }), CreatedUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static bool TryTenantId(HttpContext context, out Guid tenantId) =>
        Guid.TryParse(context.Request.Headers["X-Tenant-Id"].ToString(), out tenantId);

    private static bool GlobalValue(PlatformDbContext db, IConfiguration configuration, string type, string id, string property, bool fallback)
    {
        var row = db.FeaturePolicies.AsNoTracking().SingleOrDefault(item => item.ScopeKey == "platform" && item.TargetType == type && item.TargetId == id);
        var persisted = property == "Visible" ? row?.Visible : row?.Enabled;
        return persisted ?? configuration.GetValue($"Platform:{(type == "module" ? "Modules" : "Features")}:{id}:{property}", fallback);
    }
}

public sealed record UpdateFeaturePolicyRequest(bool? Visible, bool? Enabled);

using System.Security.Claims;
using Audorix.Platform.Api.Authorization;

namespace Audorix.Platform.Api.Modules;

public enum PlatformEntitlementScope
{
    Host,
    Tenant
}

public enum PlatformEntitlementDenialReason
{
    NotLicensed,
    Expired,
    Invalid,
    Revoked,
    ScopeMismatch,
    ValidationUnavailable
}

/// <summary>A verified entitlement result. Denial details are codes only; never put license secrets here.</summary>
public sealed record PlatformEntitlementDecision(
    bool IsGranted,
    PlatformEntitlementDenialReason? DenialReason = null,
    PlatformEntitlementScope? Scope = null,
    Guid? TenantId = null,
    DateTimeOffset? ExpiresUtc = null,
    IReadOnlyDictionary<string, long>? Limits = null)
{
    public static PlatformEntitlementDecision Deny(PlatformEntitlementDenialReason reason) =>
        new(false, reason);

    public static PlatformEntitlementDecision GrantHost(DateTimeOffset? expiresUtc = null,
        IReadOnlyDictionary<string, long>? limits = null) =>
        new(true, Scope: PlatformEntitlementScope.Host, ExpiresUtc: expiresUtc, Limits: limits);

    public static PlatformEntitlementDecision GrantTenant(Guid tenantId, DateTimeOffset? expiresUtc = null,
        IReadOnlyDictionary<string, long>? limits = null) => tenantId == Guid.Empty
            ? Deny(PlatformEntitlementDenialReason.Invalid)
            : new(true, Scope: PlatformEntitlementScope.Tenant, TenantId: tenantId, ExpiresUtc: expiresUtc, Limits: limits);

    public bool IsGrantedFor(Guid? requestedTenantId, DateTimeOffset nowUtc, out PlatformEntitlementDenialReason? denialReason)
    {
        if (!IsGranted)
        {
            denialReason = DenialReason ?? PlatformEntitlementDenialReason.Invalid;
            return false;
        }

        if (DenialReason is not null || Scope is not (PlatformEntitlementScope.Host or PlatformEntitlementScope.Tenant) ||
            Scope == PlatformEntitlementScope.Host && TenantId is not null)
        {
            denialReason = PlatformEntitlementDenialReason.Invalid;
            return false;
        }

        if (ExpiresUtc is { } expiresUtc && expiresUtc <= nowUtc)
        {
            denialReason = PlatformEntitlementDenialReason.Expired;
            return false;
        }

        if (Scope == PlatformEntitlementScope.Tenant &&
            (requestedTenantId is null || TenantId != requestedTenantId))
        {
            denialReason = PlatformEntitlementDenialReason.ScopeMismatch;
            return false;
        }

        denialReason = null;
        return true;
    }
}

/// <summary>Host-provided entitlement evaluation used by optional Pro extension packages.</summary>
public interface IPlatformEntitlementService
{
    ValueTask<PlatformEntitlementDecision> EvaluateAsync(string entitlementId, Guid? tenantId,
        CancellationToken cancellationToken);
}

/// <summary>Fail-closed fallback. A host must register its license adapter to enable Pro capabilities.</summary>
public sealed class DenyAllPlatformEntitlementService : IPlatformEntitlementService
{
    public ValueTask<PlatformEntitlementDecision> EvaluateAsync(string entitlementId, Guid? tenantId,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(PlatformEntitlementDecision.Deny(PlatformEntitlementDenialReason.NotLicensed));
}

public static class PlatformEntitlementServiceExtensions
{
    public static async ValueTask<bool> IsEntitledForAsync(this IPlatformEntitlementService service,
        string entitlementId, Guid? tenantId, CancellationToken cancellationToken)
    {
        var decision = await service.EvaluateAsync(entitlementId, tenantId, cancellationToken);
        return decision.IsGrantedFor(tenantId, DateTimeOffset.UtcNow, out _);
    }
}

public static class PlatformEntitlementEndpointExtensions
{
    public static RouteGroupBuilder RequirePlatformEntitlement(this RouteGroupBuilder group, string entitlementId)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(entitlementId);
        return group.AddEndpointFilter(async (context, next) =>
        {
            Guid? tenantId = null;
            var rawTenant = context.HttpContext.Request.Headers["X-Tenant-Id"].ToString();
            if (!string.IsNullOrWhiteSpace(rawTenant))
            {
                if (!Guid.TryParse(rawTenant, out var parsedTenant)) return Results.BadRequest(new { error = "invalid-tenant-id" });
                var userIdText = context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) ??
                                 context.HttpContext.User.FindFirstValue("sub");
                if (!Guid.TryParse(userIdText, out var userId)) return Results.Unauthorized();
                var tenantContext = context.HttpContext.RequestServices.GetRequiredService<PlatformTenantContext>();
                tenantId = await tenantContext.ResolveAsync(context.HttpContext, userId, context.HttpContext.RequestAborted);
                if (tenantId != parsedTenant) return Results.Forbid();
            }

            var entitlements = context.HttpContext.RequestServices.GetRequiredService<IPlatformEntitlementService>();
            var decision = await entitlements.EvaluateAsync(entitlementId, tenantId, context.HttpContext.RequestAborted);
            if (!decision.IsGrantedFor(tenantId, DateTimeOffset.UtcNow, out var denialReason))
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "A valid Pro entitlement is required.",
                    extensions: new Dictionary<string, object?>
                    {
                        ["entitlementId"] = entitlementId,
                        ["reasonCode"] = denialReason?.ToString()
                    });
            return await next(context);
        });
    }
}

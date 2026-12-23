using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Modules;
using Microsoft.AspNetCore.Http;

namespace Audorix.Platform.Api.Authorization;

public sealed record PermissionRequirement(string PermissionKey, bool RequiresTenant = false, bool UseTenantContext = false) : IAuthorizationRequirement;

public sealed class PermissionAuthorizationHandler(
    IAccessControlSnapshotStore snapshotStore,
    AccessControlEvaluator evaluator,
    IHttpContextAccessor httpContextAccessor,
    PlatformTenantContext tenantContext)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(userId)) return;

        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext is null) return;

        Guid? tenantId = null;
        if (requirement.RequiresTenant || requirement.UseTenantContext)
        {
            if (!Guid.TryParse(userId, out var userGuid)) return;
            try
            {
                tenantId = await tenantContext.ResolveAsync(httpContext, userGuid, httpContext.RequestAborted);
            }
            catch (PlatformTenantAccessException)
            {
                return;
            }

            if (requirement.RequiresTenant && tenantId is null) return;
        }

        var snapshot = await snapshotStore.ReadForUserAsync(userId, httpContext.RequestAborted);
        var decision = evaluator.Evaluate(snapshot, new AccessRequest(userId, requirement.PermissionKey, tenantId?.ToString()));
        if (decision.Allowed) context.Succeed(requirement);
    }
}

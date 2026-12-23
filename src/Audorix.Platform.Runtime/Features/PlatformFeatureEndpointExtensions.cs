using System.Security.Claims;
using Audorix.Platform.Api.Localization;
using Audorix.Platform.Api.Modules;

namespace Audorix.Platform.Api.Features;

/// <summary>Marks a route group as unavailable when its effective platform or tenant feature policy is disabled.</summary>
public static class PlatformFeatureEndpointExtensions
{
    public static RouteGroupBuilder RequirePlatformFeature(this RouteGroupBuilder group, string featureId)
    {
        if (string.IsNullOrWhiteSpace(featureId) || featureId.Length > 120 || featureId.Any(char.IsControl))
            throw new ArgumentException("A bounded feature catalog ID is required.", nameof(featureId));

        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            Guid? tenantId = null;
            if (!string.IsNullOrWhiteSpace(http.Request.Headers["X-Tenant-Id"]))
            {
                var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? http.User.FindFirstValue("sub");
                if (!Guid.TryParse(userId, out var userGuid)) return Results.Forbid();
                try
                {
                    tenantId = await http.RequestServices.GetRequiredService<PlatformTenantContext>()
                        .ResolveAsync(http, userGuid, http.RequestAborted);
                }
                catch (PlatformTenantAccessException) { return Results.Forbid(); }
            }

            var policy = http.RequestServices.GetRequiredService<FeaturePolicyResolver>();
            var state = await policy.ResolveAsync(featureId, tenantId, http.RequestAborted);
            if (!state.Enabled)
            {
                var culture = PlatformCulture.Resolve(http.Request.Query["culture"], http.Request.Headers.AcceptLanguage);
                return Results.Problem(statusCode: StatusCodes.Status404NotFound,
                    title: PlatformCulture.Get("error.title", culture),
                    detail: PlatformCulture.Get("feature.unavailable", culture),
                    extensions: new Dictionary<string, object?> { ["featureId"] = featureId });
            }
            return await next(context);
        });
        return group;
    }
}

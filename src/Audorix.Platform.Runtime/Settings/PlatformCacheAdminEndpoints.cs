using Audorix.Platform.Api.Authorization;
using Microsoft.AspNetCore.Antiforgery;

namespace Audorix.Platform.Api.Settings;

public static class PlatformCacheAdminEndpoints
{
    public static IEndpointRouteBuilder MapPlatformCacheAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/platform/providers/cache/test", async (HttpContext context, IAntiforgery antiforgery,
            PlatformCacheHealthProbe probe, CancellationToken cancellationToken) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            var started = System.Diagnostics.Stopwatch.StartNew();
            var (ready, state) = await probe.CheckAsync(cancellationToken);
            started.Stop();
            var result = new { state, elapsedMilliseconds = started.ElapsedMilliseconds };
            return ready ? Results.Ok(result) : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The configured cache provider is unavailable.", extensions: new Dictionary<string, object?>
                { ["state"] = state, ["elapsedMilliseconds"] = started.ElapsedMilliseconds });
        }).RequireAuthorization("platform.settings.manage").WithTags("Providers");
        return endpoints;
    }
}

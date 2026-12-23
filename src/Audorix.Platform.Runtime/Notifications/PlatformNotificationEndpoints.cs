using System.Security.Claims;
using Audorix.Platform.Api.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Notifications;

public static class PlatformNotificationEndpoints
{
    public static IEndpointRouteBuilder MapPlatformNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/notifications").RequireAuthorization("platform.notifications.view").WithTags("Notifications");
        api.MapGet("", async (int? page, int? pageSize, HttpContext context, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            context.Response.Headers.CacheControl = "no-store";
            var currentPage = Math.Clamp(page ?? 1, 1, 1_000_000);
            var take = Math.Clamp(pageSize ?? 25, 1, 100);
            var query = db.PlatformNotifications.AsNoTracking().Where(item => item.UserId == userId);
            var total = await query.CountAsync(ct);
            var unread = await query.CountAsync(item => item.ReadUtc == null, ct);
            var items = await query.OrderByDescending(item => item.CreatedUtc).ThenByDescending(item => item.Id)
                .Skip((currentPage - 1) * take).Take(take)
                .Select(item => new { item.Id, item.Kind, item.Title, item.Body, item.TargetUrl, item.CreatedUtc, item.ReadUtc })
                .ToArrayAsync(ct);
            return Results.Ok(new { page = currentPage, pageSize = take, total, unread, items });
        });

        api.MapPost("/{notificationId:guid}/read", async (Guid notificationId, HttpContext context,
            IAntiforgery antiforgery, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var now = DateTimeOffset.UtcNow;
            var changed = await db.PlatformNotifications.Where(item => item.Id == notificationId && item.UserId == userId && item.ReadUtc == null)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.ReadUtc, now), ct);
            if (changed == 0 && !await db.PlatformNotifications.AnyAsync(item => item.Id == notificationId && item.UserId == userId, ct))
                return Results.NotFound();
            return Results.Ok(new { notificationId, readUtc = now });
        });

        api.MapPost("/read-all", async (HttpContext context, IAntiforgery antiforgery, PlatformDbContext db, CancellationToken ct) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest(new { error = "csrf-validation-failed" });
            if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Unauthorized();
            var now = DateTimeOffset.UtcNow;
            var count = await db.PlatformNotifications.Where(item => item.UserId == userId && item.ReadUtc == null)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.ReadUtc, now), ct);
            return Results.Ok(new { updated = count });
        });
        return endpoints;
    }
}

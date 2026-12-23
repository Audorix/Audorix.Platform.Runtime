using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Notifications;

/// <summary>In-process notification writer for platform and product modules.</summary>
public sealed class PlatformNotificationService(PlatformDbContext db)
{
    public async Task<Guid> CreateAsync(Guid userId, string kind, string title, string body, string? targetUrl,
        CancellationToken cancellationToken, string? deduplicationKey = null)
    {
        if (userId == Guid.Empty) throw new ArgumentException("A notification recipient is required.", nameof(userId));
        if (!await db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.IsActive, cancellationToken))
            throw new InvalidOperationException("The notification recipient is unavailable.");
        if (string.IsNullOrWhiteSpace(kind) || kind.Length > 80) throw new ArgumentException("Notification kind is invalid.", nameof(kind));
        if (string.IsNullOrWhiteSpace(title) || title.Length > 180) throw new ArgumentException("Notification title is invalid.", nameof(title));
        if (string.IsNullOrWhiteSpace(body) || body.Length > 1200) throw new ArgumentException("Notification body is invalid.", nameof(body));
        if (targetUrl is not null && (targetUrl.Length > 500 || !targetUrl.StartsWith('/') || targetUrl.StartsWith("//", StringComparison.Ordinal)))
            throw new ArgumentException("Notification target must be a same-site path.", nameof(targetUrl));
        if (deduplicationKey is { Length: > 200 } || deduplicationKey?.Any(char.IsControl) == true)
            throw new ArgumentException("Notification deduplication key is invalid.", nameof(deduplicationKey));
        if (!string.IsNullOrWhiteSpace(deduplicationKey))
        {
            var existingId = await db.PlatformNotifications.AsNoTracking()
                .Where(item => item.DeduplicationKey == deduplicationKey)
                .Select(item => (Guid?)item.Id).SingleOrDefaultAsync(cancellationToken);
            if (existingId.HasValue) return existingId.Value;
        }

        var item = new PlatformNotificationEntity
        {
            Id = Guid.NewGuid(), UserId = userId, DeduplicationKey = deduplicationKey,
            Kind = kind, Title = title, Body = body, TargetUrl = targetUrl
        };
        db.PlatformNotifications.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return item.Id;
    }
}

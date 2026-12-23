using Audorix.Platform.Api.Persistence;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Support;

public sealed record PlatformSupportSlaOptions(int FirstResponseMinutes, int ResolutionMinutes);

/// <summary>Marks overdue conversations once; the conditional update is the cross-instance claim.</summary>
public sealed class PlatformSupportSlaWorker(IServiceScopeFactory scopeFactory, ILogger<PlatformSupportSlaWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Support SLA scan failed with {FailureType}; it will retry.", exception.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
        }
    }

    private async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var now = DateTimeOffset.UtcNow;
        var firstResponseIds = db.Database.IsSqlite()
            ? await FindSqliteOverdueIdsAsync(db, firstResponse: true, now, cancellationToken)
            : await db.SupportConversations.AsNoTracking()
                .Where(item => item.FirstResponseDueUtc <= now && item.FirstResponseUtc == null && item.FirstResponseBreachedUtc == null)
                .OrderBy(item => item.FirstResponseDueUtc).Take(100).Select(item => item.Id).ToArrayAsync(cancellationToken);
        foreach (var id in firstResponseIds)
            await MarkBreachAsync(db, id, firstResponse: true, now, cancellationToken);

        var resolutionIds = db.Database.IsSqlite()
            ? await FindSqliteOverdueIdsAsync(db, firstResponse: false, now, cancellationToken)
            : await db.SupportConversations.AsNoTracking()
                .Where(item => item.ResolutionDueUtc <= now && item.Status != SupportConversationStatus.Closed && item.ResolutionBreachedUtc == null)
                .OrderBy(item => item.ResolutionDueUtc).Take(100).Select(item => item.Id).ToArrayAsync(cancellationToken);
        foreach (var id in resolutionIds)
            await MarkBreachAsync(db, id, firstResponse: false, now, cancellationToken);
    }

    private static Task<Guid[]> FindSqliteOverdueIdsAsync(PlatformDbContext db, bool firstResponse,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var nowIso = now.ToString("O", CultureInfo.InvariantCulture);
        return firstResponse
            ? db.Database.SqlQuery<Guid>($"""
                SELECT "Id" AS "Value" FROM "SupportConversations"
                WHERE "FirstResponseDueUtc" IS NOT NULL
                  AND julianday("FirstResponseDueUtc") <= julianday({nowIso})
                  AND "FirstResponseUtc" IS NULL AND "FirstResponseBreachedUtc" IS NULL
                ORDER BY julianday("FirstResponseDueUtc") LIMIT 100
                """).ToArrayAsync(cancellationToken)
            : db.Database.SqlQuery<Guid>($"""
                SELECT "Id" AS "Value" FROM "SupportConversations"
                WHERE "ResolutionDueUtc" IS NOT NULL
                  AND julianday("ResolutionDueUtc") <= julianday({nowIso})
                  AND "Status" <> {(int)SupportConversationStatus.Closed}
                  AND "ResolutionBreachedUtc" IS NULL
                ORDER BY julianday("ResolutionDueUtc") LIMIT 100
                """).ToArrayAsync(cancellationToken);
    }

    private static async Task MarkBreachAsync(PlatformDbContext db, Guid id, bool firstResponse, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        int changed;
        if (db.Database.IsSqlite())
        {
            var nowIso = now.ToString("O", CultureInfo.InvariantCulture);
            changed = firstResponse
                ? await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE "SupportConversations" SET "FirstResponseBreachedUtc" = {nowIso}
                    WHERE "Id" = {id} AND "FirstResponseUtc" IS NULL AND "FirstResponseBreachedUtc" IS NULL
                      AND "FirstResponseDueUtc" IS NOT NULL
                      AND julianday("FirstResponseDueUtc") <= julianday({nowIso})
                    """, cancellationToken)
                : await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE "SupportConversations" SET "ResolutionBreachedUtc" = {nowIso}
                    WHERE "Id" = {id} AND "Status" <> {(int)SupportConversationStatus.Closed}
                      AND "ResolutionBreachedUtc" IS NULL AND "ResolutionDueUtc" IS NOT NULL
                      AND julianday("ResolutionDueUtc") <= julianday({nowIso})
                    """, cancellationToken);
        }
        else
        {
            var query = db.SupportConversations.Where(item => item.Id == id);
            query = firstResponse
                ? query.Where(item => item.FirstResponseUtc == null && item.FirstResponseBreachedUtc == null && item.FirstResponseDueUtc <= now)
                : query.Where(item => item.Status != SupportConversationStatus.Closed && item.ResolutionBreachedUtc == null && item.ResolutionDueUtc <= now);
            changed = firstResponse
                ? await query.ExecuteUpdateAsync(update => update.SetProperty(item => item.FirstResponseBreachedUtc, now), cancellationToken)
                : await query.ExecuteUpdateAsync(update => update.SetProperty(item => item.ResolutionBreachedUtc, now), cancellationToken);
        }
        if (changed == 1)
        {
            var row = await db.SupportConversations.AsNoTracking().Where(item => item.Id == id)
                .Select(item => new { item.AssignedToUserId, item.Subject }).SingleAsync(cancellationToken);
            if (row.AssignedToUserId is { } assignee)
            {
                db.PlatformNotifications.Add(new PlatformNotificationEntity
                {
                    Id = Guid.NewGuid(), UserId = assignee,
                    Kind = firstResponse ? "support.sla.first-response" : "support.sla.resolution",
                    Title = firstResponse ? "Support response SLA breached" : "Support resolution SLA breached",
                    Body = $"SLA breached for: {row.Subject}", TargetUrl = $"/?view=support&conversationId={id:D}", CreatedUtc = now
                });
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }
}

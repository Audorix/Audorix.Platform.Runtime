using System.Security.Cryptography;
using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Storage;

public sealed record PlatformObjectStorageMigrationStatus(
    string DefaultProviderId,
    IReadOnlyDictionary<string, long> ObjectsByProvider,
    IReadOnlyDictionary<string, long> ObjectsByMigrationState,
    IReadOnlyList<string> RegisteredProviders);

public sealed record PlatformObjectStorageMigrationBatchResult(
    string TargetProviderId,
    int Requested,
    int Moved,
    int CleanupCompleted,
    int Failed,
    int Skipped,
    long Remaining,
    PlatformObjectStorageMigrationStatus Status);

/// <summary>Copies managed objects between providers without changing their IDs or tenant metadata.</summary>
public sealed class PlatformObjectStorageMigrationService(PlatformDbContext db, PlatformObjectStorageProviderRegistry providers)
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(30);

    public async Task<PlatformObjectStorageMigrationStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var providerCounts = await db.StoredObjects.AsNoTracking()
            .GroupBy(item => item.ProviderId)
            .Select(group => new { ProviderId = group.Key, Count = group.LongCount() })
            .ToDictionaryAsync(item => item.ProviderId, item => item.Count, cancellationToken);
        var stateCounts = await db.StoredObjects.AsNoTracking()
            .GroupBy(item => item.MigrationState)
            .Select(group => new { State = group.Key, Count = group.LongCount() })
            .ToDictionaryAsync(item => item.State, item => item.Count, cancellationToken);
        return new PlatformObjectStorageMigrationStatus(providers.DefaultProviderId, providerCounts, stateCounts,
            providers.Providers.Select(provider => provider.ProviderId).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public async Task<PlatformObjectStorageMigrationBatchResult> RunBatchAsync(string targetProviderId, int batchSize,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(targetProviderId) || !providers.TryResolve(targetProviderId.Trim(), out var target))
            throw new ArgumentException("Target provider is not registered.", nameof(targetProviderId));
        if (batchSize is < 1 or > 25) throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be from 1 through 25.");

        var conflictingCleanup = await db.StoredObjects.AsNoTracking().AnyAsync(item =>
            item.MigrationState == "CleanupPending" && item.MigrationTargetProviderId != target.ProviderId, cancellationToken);
        if (conflictingCleanup)
            throw new InvalidOperationException("Finish or resolve the existing provider migration before selecting a different target.");

        var ids = await db.StoredObjects.AsNoTracking()
            .Where(item => !item.IsDeleting &&
                ((item.MigrationState == "Current" && item.ProviderId != target.ProviderId) ||
                 ((item.MigrationState == "Copying" || item.MigrationState == "CleanupPending") && item.MigrationTargetProviderId == target.ProviderId)))
            .OrderBy(item => item.CreatedUtc).ThenBy(item => item.Id)
            .Select(item => item.Id).Take(batchSize).ToArrayAsync(cancellationToken);

        var moved = 0;
        var cleanupCompleted = 0;
        var failed = 0;
        var skipped = 0;
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await MigrateOneAsync(id, target, cancellationToken);
            switch (result)
            {
                case ItemResult.Moved: moved++; break;
                case ItemResult.CleanupCompleted: cleanupCompleted++; break;
                case ItemResult.Failed: failed++; break;
                default: skipped++; break;
            }
        }

        var remaining = await db.StoredObjects.AsNoTracking().LongCountAsync(item => !item.IsDeleting &&
            ((item.MigrationState == "Current" && item.ProviderId != target.ProviderId) ||
             ((item.MigrationState == "Copying" || item.MigrationState == "CleanupPending") && item.MigrationTargetProviderId == target.ProviderId)), cancellationToken);
        return new PlatformObjectStorageMigrationBatchResult(target.ProviderId, ids.Length, moved, cleanupCompleted,
            failed, skipped, remaining, await GetStatusAsync(cancellationToken));
    }

    private async Task<ItemResult> MigrateOneAsync(Guid objectId, IPlatformObjectStorage target, CancellationToken cancellationToken)
    {
        var snapshot = await db.StoredObjects.AsNoTracking().SingleOrDefaultAsync(item => item.Id == objectId, cancellationToken);
        if (snapshot is null || snapshot.IsDeleting) return ItemResult.Skipped;
        var now = DateTimeOffset.UtcNow;
        var leaseToken = Guid.NewGuid();
        var stageObjectKey = $"migration/{snapshot.TenantId?.ToString("N") ?? "platform"}/{snapshot.Id:N}/{leaseToken:N}";
        var canClaim = snapshot.MigrationState == "Current"
            ? snapshot.ProviderId != target.ProviderId
            : snapshot.MigrationState is "Copying" or "CleanupPending" && snapshot.MigrationTargetProviderId == target.ProviderId;
        if (!canClaim || (snapshot.MigrationLeaseExpiresUtc is { } expiry && expiry > now)) return ItemResult.Skipped;

        var claimed = await db.StoredObjects.Where(item => item.Id == objectId && !item.IsDeleting &&
                (item.MigrationLeaseExpiresUtc == null || item.MigrationLeaseExpiresUtc <= now) &&
                ((item.MigrationState == "Current" && item.ProviderId != target.ProviderId) ||
                 ((item.MigrationState == "Copying" || item.MigrationState == "CleanupPending") && item.MigrationTargetProviderId == target.ProviderId)))
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.MigrationState, item => item.MigrationState == "Current" ? "Copying" : item.MigrationState)
                .SetProperty(item => item.MigrationTargetProviderId, item => item.MigrationState == "Current" ? target.ProviderId : item.MigrationTargetProviderId)
                .SetProperty(item => item.MigrationTargetObjectKey, item => item.MigrationState == "Current" ? stageObjectKey : item.MigrationTargetObjectKey)
                .SetProperty(item => item.MigrationSourceProviderId, item => item.MigrationState == "Current" ? item.ProviderId : item.MigrationSourceProviderId)
                .SetProperty(item => item.MigrationSourceObjectKey, item => item.MigrationState == "Current" ? item.ObjectKey : item.MigrationSourceObjectKey)
                .SetProperty(item => item.MigrationLeaseToken, leaseToken)
                .SetProperty(item => item.MigrationLeaseExpiresUtc, now + LeaseDuration)
                .SetProperty(item => item.MigrationError, (string?)null), cancellationToken);
        if (claimed != 1) return ItemResult.Skipped;

        var current = await db.StoredObjects.AsNoTracking().SingleAsync(item => item.Id == objectId, cancellationToken);
        if (current.MigrationState == "CleanupPending")
            return await FinishCleanupAsync(current, leaseToken, cancellationToken);

        try
        {
            if (string.IsNullOrWhiteSpace(current.MigrationSourceProviderId) || string.IsNullOrWhiteSpace(current.MigrationSourceObjectKey) ||
                string.IsNullOrWhiteSpace(current.MigrationTargetObjectKey))
                throw new InvalidOperationException("migration-state-incomplete");

            var source = providers.Resolve(current.MigrationSourceProviderId);
            if (snapshot.MigrationState == "Copying" && current.MigrationTargetObjectKey is { } previousStageKey &&
                !string.Equals(previousStageKey, stageObjectKey, StringComparison.Ordinal))
            {
                await target.DeleteAsync(previousStageKey, cancellationToken);
                var stageUpdated = await db.StoredObjects.Where(item => item.Id == objectId && item.MigrationState == "Copying" &&
                        item.MigrationLeaseToken == leaseToken && !item.IsDeleting)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.MigrationTargetObjectKey, stageObjectKey), cancellationToken);
                if (stageUpdated != 1) return ItemResult.Skipped;
                current.MigrationTargetObjectKey = stageObjectKey;
            }
            await target.DeleteAsync(current.MigrationTargetObjectKey, cancellationToken);
            await using var content = await source.OpenReadAsync(current.MigrationSourceObjectKey, cancellationToken);
            var written = await target.PutAsync(current.MigrationTargetObjectKey, content, cancellationToken);
            if (written.Length != current.Length || !CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(written.Sha256), Convert.FromHexString(current.Sha256)))
            {
                await target.DeleteAsync(current.MigrationTargetObjectKey, CancellationToken.None);
                throw new InvalidDataException("migration-content-verification-failed");
            }

            var switched = await db.StoredObjects.Where(item => item.Id == objectId && item.MigrationState == "Copying" &&
                    item.MigrationLeaseToken == leaseToken && !item.IsDeleting)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.ProviderId, target.ProviderId)
                    .SetProperty(item => item.ObjectKey, current.MigrationTargetObjectKey)
                    .SetProperty(item => item.MigrationState, "CleanupPending")
                    .SetProperty(item => item.MigrationError, (string?)null)
                    .SetProperty(item => item.MigrationLeaseExpiresUtc, DateTimeOffset.UtcNow + LeaseDuration), cancellationToken);
            if (switched != 1)
            {
                await target.DeleteAsync(current.MigrationTargetObjectKey, CancellationToken.None);
                return ItemResult.Skipped;
            }

            var afterSwitch = await db.StoredObjects.AsNoTracking().SingleAsync(item => item.Id == objectId, cancellationToken);
            var cleanup = await FinishCleanupAsync(afterSwitch, leaseToken, cancellationToken);
            return cleanup == ItemResult.CleanupCompleted ? ItemResult.Moved : cleanup;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await ReleaseLeaseAsync(objectId, leaseToken, null, CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            await ReleaseLeaseAsync(objectId, leaseToken, exception.GetType().Name, CancellationToken.None);
            return ItemResult.Failed;
        }
    }

    private async Task<ItemResult> FinishCleanupAsync(StoredObjectEntity current, Guid leaseToken, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(current.MigrationSourceProviderId) || string.IsNullOrWhiteSpace(current.MigrationSourceObjectKey))
                throw new InvalidOperationException("migration-source-missing");
            await providers.Resolve(current.MigrationSourceProviderId).DeleteAsync(current.MigrationSourceObjectKey, cancellationToken);
            var completed = await db.StoredObjects.Where(item => item.Id == current.Id && item.MigrationState == "CleanupPending" &&
                    item.MigrationLeaseToken == leaseToken && !item.IsDeleting)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.MigrationState, "Current")
                    .SetProperty(item => item.MigrationTargetProviderId, (string?)null)
                    .SetProperty(item => item.MigrationTargetObjectKey, (string?)null)
                    .SetProperty(item => item.MigrationSourceProviderId, (string?)null)
                    .SetProperty(item => item.MigrationSourceObjectKey, (string?)null)
                    .SetProperty(item => item.MigrationLeaseToken, (Guid?)null)
                    .SetProperty(item => item.MigrationLeaseExpiresUtc, (DateTimeOffset?)null)
                    .SetProperty(item => item.MigrationError, (string?)null), cancellationToken);
            return completed == 1 ? ItemResult.CleanupCompleted : ItemResult.Skipped;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await ReleaseLeaseAsync(current.Id, leaseToken, null, CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            await ReleaseLeaseAsync(current.Id, leaseToken, exception.GetType().Name, CancellationToken.None);
            return ItemResult.Failed;
        }
    }

    private Task ReleaseLeaseAsync(Guid objectId, Guid leaseToken, string? error, CancellationToken cancellationToken) =>
        db.StoredObjects.Where(item => item.Id == objectId && item.MigrationLeaseToken == leaseToken)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.MigrationLeaseToken, (Guid?)null)
                .SetProperty(item => item.MigrationLeaseExpiresUtc, (DateTimeOffset?)null)
                .SetProperty(item => item.MigrationError, error), cancellationToken);

    private enum ItemResult { Moved, CleanupCompleted, Failed, Skipped }
}

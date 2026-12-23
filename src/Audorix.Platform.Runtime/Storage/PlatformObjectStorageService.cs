using Audorix.Platform.Api.Persistence;
using Audorix.Platform.Api.Modules;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Storage;

public sealed class PlatformObjectStorageService(PlatformDbContext db, PlatformObjectStorageProviderRegistry providers,
    PlatformTenantRequestScope tenantScope)
{
    public async Task<StoredObjectEntity> StoreAsync(Guid? tenantId, Guid objectId, string contentType,
        Stream content, CancellationToken cancellationToken, string? fileName = null, string folderPath = "", string? providerId = null)
    {
        await tenantScope.EnsureMatchesAsync(tenantId, cancellationToken);
        ArgumentNullException.ThrowIfNull(content);
        if (objectId == Guid.Empty) throw new ArgumentException("A stable object ID is required.", nameof(objectId));
        if (string.IsNullOrWhiteSpace(contentType) || contentType.Length > 200)
            throw new ArgumentException("A valid content type is required.", nameof(contentType));
        if (fileName is { Length: > 180 } || fileName?.Any(char.IsControl) == true)
            throw new ArgumentException("A valid file name of at most 180 characters is required.", nameof(fileName));
        if (folderPath.Length > 1000 || folderPath.StartsWith('/') || folderPath.Contains('\\') ||
            folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(segment => segment is "." or ".." || segment.Any(char.IsControl)))
            throw new ArgumentException("A valid logical folder path is required.", nameof(folderPath));
        var provider = providerId is null ? providers.Default : providers.Resolve(providerId);
        var key = $"objects/{(tenantId?.ToString("N") ?? "platform")}/{objectId:N}";
        var write = await provider.PutAsync(key, content, cancellationToken);
        var stored = new StoredObjectEntity
        {
            Id = objectId, TenantId = tenantId, ProviderId = provider.ProviderId, ObjectKey = key,
            ContentType = contentType, Length = write.Length, Sha256 = write.Sha256, MigrationState = "Current",
            FileName = fileName, FolderPath = folderPath.Trim('/')
        };
        try
        {
            db.StoredObjects.Add(stored);
            await db.SaveChangesAsync(cancellationToken);
            return stored;
        }
        catch
        {
            await provider.DeleteAsync(key, CancellationToken.None);
            throw;
        }
    }

    public async Task<Stream?> OpenReadAsync(Guid? tenantId, Guid objectId, CancellationToken cancellationToken)
    {
        await tenantScope.EnsureMatchesAsync(tenantId, cancellationToken);
        var stored = await db.StoredObjects.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == objectId && item.TenantId == tenantId && !item.IsDeleting, cancellationToken);
        if (stored is null) return null;
        return await providers.Resolve(stored.ProviderId).OpenReadAsync(stored.ObjectKey, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid? tenantId, Guid objectId, CancellationToken cancellationToken)
    {
        await tenantScope.EnsureMatchesAsync(tenantId, cancellationToken);
        if (objectId == Guid.Empty) throw new ArgumentException("A stable object ID is required.", nameof(objectId));

        var stored = await db.StoredObjects.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == objectId && item.TenantId == tenantId, cancellationToken);
        if (stored is null) return false;
        var provider = providers.Resolve(stored.ProviderId);

        // Claim the exact provider/key snapshot. A concurrent provider migration changes
        // these values or its state and must win or lose atomically with this deletion.
        var claimed = await db.StoredObjects
            .Where(item => item.Id == objectId && item.TenantId == tenantId &&
                item.ProviderId == stored.ProviderId && item.ObjectKey == stored.ObjectKey &&
                item.MigrationState == stored.MigrationState && item.MigrationLeaseToken == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.IsDeleting, true), cancellationToken);
        if (claimed != 1) return false;

        // A migration can leave a staged destination while copying or an old source after
        // cutover. Remove both physical copies so the retryable tombstone covers either state.
        if (stored.MigrationState == "Copying" && stored.MigrationTargetProviderId is { } targetProviderId &&
            stored.MigrationTargetObjectKey is { } targetObjectKey)
            await providers.Resolve(targetProviderId).DeleteAsync(targetObjectKey, cancellationToken);
        if (stored.MigrationState == "CleanupPending" && stored.MigrationSourceProviderId is { } sourceProviderId &&
            stored.MigrationSourceObjectKey is { } sourceObjectKey)
            await providers.Resolve(sourceProviderId).DeleteAsync(sourceObjectKey, cancellationToken);

        await provider.DeleteAsync(stored.ObjectKey, cancellationToken);

        await db.StoredObjects
            .Where(item => item.Id == objectId && item.TenantId == tenantId && item.IsDeleting)
            .ExecuteDeleteAsync(cancellationToken);
        return true;
    }

}

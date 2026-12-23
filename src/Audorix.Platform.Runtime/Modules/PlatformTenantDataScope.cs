namespace Audorix.Platform.Api.Modules;

/// <summary>Implemented by product-owned rows that must belong to exactly one tenant.</summary>
public interface IPlatformTenantOwnedEntity
{
    Guid TenantId { get; set; }
}

/// <summary>
/// Builds tenant-filtered EF queries and validates tenant ownership for writes using the authenticated request scope.
/// Product modules keep their own DbSets, entities, and migrations.
/// </summary>
public sealed class PlatformTenantDataScope(PlatformTenantRequestScope requestScope)
{
    public async Task<IQueryable<TEntity>> QueryAsync<TEntity>(IQueryable<TEntity> source, CancellationToken cancellationToken)
        where TEntity : class, IPlatformTenantOwnedEntity
    {
        ArgumentNullException.ThrowIfNull(source);
        var tenantId = await requestScope.RequireTenantIdAsync(cancellationToken);
        return source.Where(entity => entity.TenantId == tenantId);
    }

    public async Task<Guid> AssignCurrentTenantAsync<TEntity>(TEntity entity, CancellationToken cancellationToken)
        where TEntity : class, IPlatformTenantOwnedEntity
    {
        ArgumentNullException.ThrowIfNull(entity);
        var tenantId = await requestScope.RequireTenantIdAsync(cancellationToken);
        entity.TenantId = tenantId;
        return tenantId;
    }

    public async Task EnsureCurrentTenantAsync<TEntity>(TEntity entity, CancellationToken cancellationToken)
        where TEntity : class, IPlatformTenantOwnedEntity
    {
        ArgumentNullException.ThrowIfNull(entity);
        var tenantId = await requestScope.RequireTenantIdAsync(cancellationToken);
        if (entity.TenantId != tenantId) throw new PlatformTenantAccessException();
    }

    public async Task EnsureCurrentTenantAsync(Guid entityTenantId, CancellationToken cancellationToken)
    {
        var tenantId = await requestScope.RequireTenantIdAsync(cancellationToken);
        if (entityTenantId != tenantId) throw new PlatformTenantAccessException();
    }
}

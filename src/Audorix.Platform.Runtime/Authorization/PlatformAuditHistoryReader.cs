using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Authorization;

/// <summary>Public query filter for audit history. Tenant authorization must be resolved by the host before calling the reader.</summary>
public sealed record PlatformAuditHistoryFilter(Guid? TenantId, string? Action = null, string? TargetType = null, string? Search = null);

public sealed record PlatformAuditHistoryItem(Guid Id, Guid? ActorUserId, string Action, string TargetType, string TargetId,
    Guid? TenantId, string DetailsJson, DateTimeOffset CreatedUtc);

public sealed record PlatformAuditHistoryPage(int Page, int PageSize, long Total, IReadOnlyList<PlatformAuditHistoryItem> Items);

/// <summary>Reads tenant-scoped audit history without exposing Runtime's EF entities to optional modules.</summary>
public interface IPlatformAuditHistoryReader
{
    Task<PlatformAuditHistoryPage> SearchAsync(PlatformAuditHistoryFilter filter, int page, int pageSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PlatformAuditHistoryItem>> ExportAsync(PlatformAuditHistoryFilter filter, int maximumRows,
        CancellationToken cancellationToken);
}

internal sealed class EfPlatformAuditHistoryReader(PlatformDbContext db) : IPlatformAuditHistoryReader
{
    public async Task<PlatformAuditHistoryPage> SearchAsync(PlatformAuditHistoryFilter filter, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = ApplyFilter(db.AccessAuditRecords.AsNoTracking(), filter);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.OrderByDescending(record => record.CreatedUtc).ThenByDescending(record => record.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(record => new PlatformAuditHistoryItem(record.Id, record.ActorUserId, record.Action, record.TargetType,
                record.TargetId, record.TenantId, record.DetailsJson, record.CreatedUtc))
            .ToArrayAsync(cancellationToken);
        return new PlatformAuditHistoryPage(page, pageSize, total, items);
    }

    public async Task<IReadOnlyList<PlatformAuditHistoryItem>> ExportAsync(PlatformAuditHistoryFilter filter, int maximumRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        maximumRows = Math.Clamp(maximumRows, 1, 10_000);
        return await ApplyFilter(db.AccessAuditRecords.AsNoTracking(), filter)
            .OrderByDescending(record => record.CreatedUtc).ThenByDescending(record => record.Id)
            .Take(maximumRows)
            .Select(record => new PlatformAuditHistoryItem(record.Id, record.ActorUserId, record.Action, record.TargetType,
                record.TargetId, record.TenantId, record.DetailsJson, record.CreatedUtc))
            .ToArrayAsync(cancellationToken);
    }

    private static IQueryable<AccessAuditRecord> ApplyFilter(IQueryable<AccessAuditRecord> query,
        PlatformAuditHistoryFilter filter)
    {
        query = query.Where(record => record.TenantId == filter.TenantId);
        if (!string.IsNullOrWhiteSpace(filter.Action)) query = query.Where(record => record.Action == filter.Action.Trim());
        if (!string.IsNullOrWhiteSpace(filter.TargetType)) query = query.Where(record => record.TargetType == filter.TargetType.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(record => record.Action.Contains(term) || record.TargetType.Contains(term) || record.TargetId.Contains(term));
        }
        return query;
    }
}

public static class PlatformAuditHistoryRegistration
{
    public static IServiceCollection AddPlatformAuditHistoryReader(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IPlatformAuditHistoryReader, EfPlatformAuditHistoryReader>();
        return services;
    }
}

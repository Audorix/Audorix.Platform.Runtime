using Microsoft.Extensions.DependencyInjection;

namespace Audorix.Platform.Api.Modules;

/// <summary>One module-owned schema migration callback. Each module should use a distinct EF history table.</summary>
public sealed record PlatformModuleMigration(string ModuleId, string MigrationId,
    Func<IServiceProvider, CancellationToken, Task> ApplyAsync);

public static class PlatformModuleMigrationRegistration
{
    /// <summary>Registers a module migration for startup execution after the Runtime schema has been migrated.</summary>
    public static IServiceCollection AddPlatformModuleMigration(this IServiceCollection services, string moduleId,
        string migrationId, Func<IServiceProvider, CancellationToken, Task> applyAsync)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(applyAsync);
        if (string.IsNullOrWhiteSpace(moduleId) || moduleId.Length > 120 ||
            moduleId.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')))
            throw new ArgumentException("A module migration requires a valid module ID.", nameof(moduleId));
        if (string.IsNullOrWhiteSpace(migrationId) || migrationId.Length > 160 || migrationId.Any(char.IsControl))
            throw new ArgumentException("A module migration requires a stable, bounded migration ID.", nameof(migrationId));

        services.AddSingleton(new PlatformModuleMigration(moduleId, migrationId, applyAsync));
        return services;
    }
}

/// <summary>Applies installed-module migrations in dependency order, after the Runtime database migration.</summary>
public static class PlatformModuleMigrationCoordinator
{
    public static async Task MigrateInstalledModulesAsync(IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var modules = services.GetRequiredService<IReadOnlyList<IPlatformModule>>();
        var migrations = services.GetServices<PlatformModuleMigration>().ToArray();
        var installedModuleIds = modules.Select(module => module.Descriptor.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = migrations.FirstOrDefault(migration => !installedModuleIds.Contains(migration.ModuleId));
        if (unknown is not null)
            throw new InvalidOperationException($"Module migration '{unknown.MigrationId}' belongs to '{unknown.ModuleId}', which is not installed.");

        var duplicate = migrations.GroupBy(migration => (migration.ModuleId, migration.MigrationId),
                new ModuleMigrationKeyComparer())
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Module migration '{duplicate.Key.MigrationId}' is registered more than once for '{duplicate.Key.ModuleId}'.");

        foreach (var module in modules)
        {
            foreach (var migration in migrations.Where(item =>
                         string.Equals(item.ModuleId, module.Descriptor.Id, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(item => item.MigrationId, StringComparer.Ordinal))
            {
                await using var scope = services.CreateAsyncScope();
                try
                {
                    await migration.ApplyAsync(scope.ServiceProvider, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw new InvalidOperationException(
                        $"Module migration '{migration.MigrationId}' for '{migration.ModuleId}' failed. Startup was stopped to avoid serving an incompatible schema.",
                        exception);
                }
            }
        }
    }

    private sealed class ModuleMigrationKeyComparer : IEqualityComparer<(string ModuleId, string MigrationId)>
    {
        public bool Equals((string ModuleId, string MigrationId) x, (string ModuleId, string MigrationId) y) =>
            string.Equals(x.ModuleId, y.ModuleId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.MigrationId, y.MigrationId, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string ModuleId, string MigrationId) value) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(value.ModuleId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(value.MigrationId));
    }
}

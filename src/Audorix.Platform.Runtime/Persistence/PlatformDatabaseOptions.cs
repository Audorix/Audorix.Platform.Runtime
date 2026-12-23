using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace Audorix.Platform.Api.Persistence;

/// <summary>Resolved shared database connection for in-process modules that own separate EF contexts.</summary>
public sealed record PlatformDatabaseOptions(string Provider, string ConnectionString)
{
    public static PlatformDatabaseOptions Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var provider = configuration["Platform:Database:Provider"];
        var connectionString = configuration.GetConnectionString("PlatformDatabase");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("Configure ConnectionStrings:PlatformDatabase for PostgreSQL before starting outside Development.");
            if (provider is not null && !provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A PostgreSQL provider was selected without ConnectionStrings:PlatformDatabase.");
            provider = "Sqlite";
            var dataDirectory = Path.Combine(environment.ContentRootPath, "App_Data");
            Directory.CreateDirectory(dataDirectory);
            connectionString = $"Data Source={Path.Combine(dataDirectory, "platform-development.db")}";
        }

        provider ??= "PostgreSQL";
        if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase) && !environment.IsDevelopment())
            throw new InvalidOperationException("SQLite is supported only in Development; configure PostgreSQL for other environments.");
        if (!provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase) && !provider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Unsupported platform database provider '{provider}'. Supported providers are PostgreSQL and SQLite (Development only).");
        return new PlatformDatabaseOptions(provider, connectionString);
    }

    public void Configure(DbContextOptionsBuilder options, string? migrationsHistoryTable = null)
    {
        if (Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            options.UseSqlite(ConnectionString, sqlite =>
            {
                if (migrationsHistoryTable is not null) sqlite.MigrationsHistoryTable(migrationsHistoryTable);
            });
        else
            options.UseNpgsql(ConnectionString, postgres =>
            {
                if (migrationsHistoryTable is null)
                    postgres.MigrationsAssembly("Audorix.Platform.Runtime.PostgreSql");
                if (migrationsHistoryTable is not null) postgres.MigrationsHistoryTable(migrationsHistoryTable);
            });
    }

    /// <summary>Configures an EF context over the scoped shared connection used by platform modules.</summary>
    public void Configure(DbContextOptionsBuilder options, DbConnection connection, string? migrationsHistoryTable = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            options.UseSqlite(connection, sqlite =>
            {
                if (migrationsHistoryTable is not null) sqlite.MigrationsHistoryTable(migrationsHistoryTable);
            });
        else
            options.UseNpgsql(connection, postgres =>
            {
                if (migrationsHistoryTable is null)
                    postgres.MigrationsAssembly("Audorix.Platform.Runtime.PostgreSql");
                if (migrationsHistoryTable is not null) postgres.MigrationsHistoryTable(migrationsHistoryTable);
            });
    }

    public DbConnection CreateConnection() => Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase)
        ? new SqliteConnection(ConnectionString)
        : new NpgsqlConnection(ConnectionString);
}

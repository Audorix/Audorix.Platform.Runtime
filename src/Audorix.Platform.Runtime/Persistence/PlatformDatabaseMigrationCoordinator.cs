using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Audorix.Platform.Api.Persistence;

/// <summary>Serializes startup migrations across API nodes sharing the same PostgreSQL database.</summary>
public static class PlatformDatabaseMigrationCoordinator
{
    private const string PostgreSqlLockSql = "SELECT pg_advisory_lock(1096102991, 1380536369)";
    private const string PostgreSqlUnlockSql = "SELECT pg_advisory_unlock(1096102991, 1380536369)";
    private static readonly SemaphoreSlim SqliteProcessLock = new(1, 1);

    public static async Task MigrateAsync(DbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (db.Database.IsNpgsql())
        {
            await MigratePostgreSqlAsync(db, cancellationToken);
            return;
        }
        if (db.Database.IsSqlite())
        {
            await SqliteProcessLock.WaitAsync(cancellationToken);
            try { await db.Database.MigrateAsync(cancellationToken); }
            finally { SqliteProcessLock.Release(); }
            return;
        }
        throw new InvalidOperationException("No startup migration coordinator is registered for this database provider.");
    }

    private static async Task MigratePostgreSqlAsync(DbContext db, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != System.Data.ConnectionState.Open;
        if (wasClosed) await connection.OpenAsync(cancellationToken);
        var lockAcquired = false;
        try
        {
            await ExecuteAsync(connection, PostgreSqlLockSql, cancellationToken);
            lockAcquired = true;
            await db.Database.MigrateAsync(cancellationToken);
        }
        finally
        {
            try
            {
                if (lockAcquired) await ExecuteAsync(connection, PostgreSqlUnlockSql, CancellationToken.None);
            }
            finally
            {
                if (wasClosed) await connection.CloseAsync();
            }
        }
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

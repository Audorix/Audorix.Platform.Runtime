# Database provider and startup migration policy

## Supported paths

- PostgreSQL is the production platform provider.
- SQLite is supported for Development only.
- A third provider is not supported until the full migration history, Identity constraints, tenant isolation, transaction races, leased queue claims, storage metadata, quota reservations, and pagination have provider-specific acceptance coverage.

## Generated host migrations

The generated host calls `PlatformDatabaseMigrationCoordinator.MigrateAsync` for platform and product contexts. PostgreSQL startup uses one shared advisory lock, so API nodes wait for the first node to finish applying migrations before continuing. Development SQLite uses a process-wide semaphore; SQLite remains a single-development-host path.

Runtime uses provider-specific migration histories. SQLite development uses the migrations in `Audorix.Platform.Runtime`; PostgreSQL production uses the initial baseline in `Audorix.Platform.Runtime.PostgreSql`. Generated products reference both packages at the same release version. Module and product contexts continue using their own migration assemblies and history tables; Runtime's PostgreSQL assembly selection applies only to the base `PlatformDbContext`.

Keep the SQLite design-time factory and migration chain for local development. To add or change a PostgreSQL Runtime migration, use the PostgreSQL migration project and its `PostgreSqlDesignFactory`:

```powershell
dotnet ef migrations add <MigrationName> --project src/Audorix.Platform.Runtime.PostgreSql/Audorix.Platform.Runtime.PostgreSql.csproj --startup-project src/Audorix.Platform.Runtime.PostgreSql/Audorix.Platform.Runtime.PostgreSql.csproj --context PlatformDbContext --output-dir Persistence/Migrations
```

Do not scaffold PostgreSQL DDL from the SQLite snapshot. Review provider-specific SQL and index filters before extending the provider list. The initial PostgreSQL baseline was qualified on an isolated local PostgreSQL database with Runtime and installed-module migrations.

## Operational ownership

Runtime migrations run at host startup. Deployments should use the same release and connection configuration on all nodes. The advisory lock serializes schema updates; it does not make incompatible application versions safe to run simultaneously during a rolling deployment. Use backward-compatible additive migrations for releases that require mixed-version operation.

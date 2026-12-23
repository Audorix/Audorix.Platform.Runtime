# Audit 91: PostgreSQL Runtime migrations

Date: 2026-12-03

## Finding

The Runtime migration history had been scaffolded with SQLite provider metadata. Applying those migrations to PostgreSQL created text/integer columns where the active Npgsql model requires UUID/timestamp types. The model/snapshot mismatch also caused EF Core's pending-model warning during startup.

## Implementation

- Added the `Audorix.Platform.Runtime.PostgreSql` package with a PostgreSQL design-time factory, initial Runtime baseline migration, and Npgsql model snapshot.
- Kept the SQLite design-time factory and migration history in `Audorix.Platform.Runtime` for Development.
- Restored the current SQLite model snapshot after discarding the temporary provider-alignment migration; the clean SQLite Runtime migration sequence remains free of PostgreSQL-specific DDL.
- Removed hard-coded SQLite column store types from the provider-neutral Runtime migration operations so SQLite continues using SQLite mappings and PostgreSQL uses native mappings in the separate baseline.
- Configured the base `PlatformDbContext` to select the PostgreSQL migration assembly when using Npgsql. Module/product contexts retain their own migration assemblies and migration-history tables.
- Added the PostgreSQL package to generated product references and aligned release/consumer tooling with both Runtime packages.

## Verification

- Built Runtime, PostgreSQL migrations, and the generated ProductName API project successfully.
- Started a fresh generated host against a unique SQLite Development database after regenerating the provider-specific SQLite snapshot; both health endpoints returned HTTP 200.
- Started a fresh generated host against a uniquely named local PostgreSQL qualification database. Runtime, File Explorer Community, Scheduler Community, and Product migrations applied successfully.
- `GET /health/live` and `GET /health/ready` both returned HTTP 200; readiness reported database `ready`.
- Confirmed `PlatformTenants.Id`, `PlatformUsers.Id`, `PlatformWorkItems.Id`, and `SchedulerSchedules.Id` use PostgreSQL `uuid` columns.
- Stopped the host and removed only the disposable qualification databases. The configured user database was not changed.

## Operational requirement

PostgreSQL generated products must install `Audorix.Platform.Runtime.PostgreSql` alongside Runtime at the same version. Continue using the default Runtime migrations for SQLite Development. See [provider migration policy](../architecture/database-provider-portability.md).

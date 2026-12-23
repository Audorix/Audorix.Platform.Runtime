# Audorix.Platform.Runtime.PostgreSql

This package contains the PostgreSQL-specific EF Core migration baseline and model snapshot for `Audorix.Platform.Runtime`.

Generated products that run on PostgreSQL must reference this package alongside `Audorix.Platform.Runtime` at the same release version. The host selects these migrations for the base platform context. Product and installable module contexts keep their own migration assemblies and history tables.

SQLite Development continues using the migrations shipped in `Audorix.Platform.Runtime`; this package does not replace or alter that migration chain.

See the template's [database provider and startup migration policy](../../docs/architecture/database-provider-portability.md) for migration authoring and deployment guidance.

## License

Copyright 2026 Audorix.

Licensed under the Apache License, Version 2.0. See LICENSE.

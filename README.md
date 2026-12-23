# Audorix Platform Runtime

Shared .NET 10 runtime and public contracts for Audorix SaaS modular-monolith hosts. This repository builds two aligned NuGet packages:

- `Audorix.Platform.Runtime`: shared module host, tenant and authorization contracts, persistence, storage, Jobs, notifications, audit, licensing, and platform APIs.
- `Audorix.Platform.Runtime.PostgreSql`: PostgreSQL-specific migrations for the Runtime context.

## Build and package

```powershell
dotnet build Audorix.Platform.Runtime.slnx -c Release
dotnet pack src/Audorix.Platform.Runtime/Audorix.Platform.Runtime.csproj -c Release
dotnet pack src/Audorix.Platform.Runtime.PostgreSql/Audorix.Platform.Runtime.PostgreSql.csproj -c Release
```

Keep both packages on the same version. Hosts using PostgreSQL reference both packages; SQLite Development uses the migration chain shipped by `Audorix.Platform.Runtime`.

The Community modules and SaaS template consume these packages by version. This source is licensed under Apache-2.0. Public NuGet package publication is still pending. See `docs/architecture/database-provider-portability.md` for migration policy.

## License

Copyright 2026 Audorix.

Licensed under the Apache License, Version 2.0. See LICENSE.

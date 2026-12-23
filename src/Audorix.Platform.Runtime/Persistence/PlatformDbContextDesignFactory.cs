using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Audorix.Platform.Api.Persistence;

/// <summary>Uses SQLite to scaffold provider-neutral migration operations; production runs PostgreSQL.</summary>
public sealed class PlatformDbContextDesignFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<PlatformDbContext>();
        if (args.Any(argument => argument.Equals("--provider=PostgreSQL", StringComparison.OrdinalIgnoreCase)))
            optionsBuilder.UseNpgsql(
                "Host=localhost;Database=platform-design;Username=design-time;Password=design-time",
                postgres => postgres.MigrationsAssembly("Audorix.Platform.Runtime.PostgreSql"));
        else
            optionsBuilder.UseSqlite("Data Source=platform-design.db");
        return new PlatformDbContext(optionsBuilder.Options);
    }
}

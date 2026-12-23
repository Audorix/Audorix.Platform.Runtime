using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Audorix.Platform.Api.Persistence.PostgreSqlMigrations;

public sealed class PostgreSqlDesignFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=platform-design;Username=design-time;Password=design-time",
                postgres => postgres.MigrationsAssembly(typeof(PostgreSqlDesignFactory).Assembly.GetName().Name))
            .Options;
        return new PlatformDbContext(options);
    }
}

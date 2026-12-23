using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

[DbContext(typeof(PlatformDbContext))]
[Migration("20261130234000_StoredObjectMigrationState")]
public sealed class StoredObjectMigrationState : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "MigrationTargetProviderId", table: "StoredObjects", type: null, maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "MigrationTargetObjectKey", table: "StoredObjects", type: null, maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<string>(name: "MigrationSourceProviderId", table: "StoredObjects", type: null, maxLength: 80, nullable: true);
        migrationBuilder.AddColumn<string>(name: "MigrationSourceObjectKey", table: "StoredObjects", type: null, maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<Guid>(name: "MigrationLeaseToken", table: "StoredObjects", type: null, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "MigrationLeaseExpiresUtc", table: "StoredObjects", type: null, nullable: true);
        migrationBuilder.AddColumn<string>(name: "MigrationError", table: "StoredObjects", type: null, maxLength: 120, nullable: true);
        migrationBuilder.CreateIndex(name: "IX_StoredObjects_MigrationState_ProviderId_CreatedUtc", table: "StoredObjects",
            columns: new[] { "MigrationState", "ProviderId", "CreatedUtc" });
        migrationBuilder.CreateIndex(name: "IX_StoredObjects_MigrationState_MigrationTargetProviderId_CreatedUtc", table: "StoredObjects",
            columns: new[] { "MigrationState", "MigrationTargetProviderId", "CreatedUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_StoredObjects_MigrationState_ProviderId_CreatedUtc", table: "StoredObjects");
        migrationBuilder.DropIndex(name: "IX_StoredObjects_MigrationState_MigrationTargetProviderId_CreatedUtc", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationTargetProviderId", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationTargetObjectKey", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationSourceProviderId", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationSourceObjectKey", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationLeaseToken", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationLeaseExpiresUtc", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "MigrationError", table: "StoredObjects");
    }
}

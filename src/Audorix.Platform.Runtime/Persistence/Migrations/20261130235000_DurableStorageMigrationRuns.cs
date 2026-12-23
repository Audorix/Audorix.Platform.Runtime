using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

public partial class DurableStorageMigrationRuns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlatformObjectStorageMigrationRuns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: null, nullable: false),
                TargetProviderId = table.Column<string>(type: null, maxLength: 80, nullable: false),
                BatchSize = table.Column<int>(type: null, nullable: false),
                State = table.Column<string>(type: null, maxLength: 24, nullable: false),
                Moved = table.Column<long>(type: null, nullable: false),
                CleanupCompleted = table.Column<long>(type: null, nullable: false),
                Failed = table.Column<long>(type: null, nullable: false),
                Skipped = table.Column<long>(type: null, nullable: false),
                Remaining = table.Column<long>(type: null, nullable: false),
                WorkToken = table.Column<Guid>(type: null, nullable: false),
                LastCompletedWorkToken = table.Column<Guid>(type: null, nullable: true),
                StartedByUserId = table.Column<Guid>(type: null, nullable: false),
                LastError = table.Column<string>(type: null, maxLength: 120, nullable: true),
                CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                UpdatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                CompletedUtc = table.Column<DateTimeOffset>(type: null, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_PlatformObjectStorageMigrationRuns", item => item.Id));

        migrationBuilder.CreateIndex(name: "IX_PlatformObjectStorageMigrationRuns_CreatedUtc",
            table: "PlatformObjectStorageMigrationRuns", column: "CreatedUtc");
        migrationBuilder.CreateIndex(name: "IX_PlatformObjectStorageMigrationRuns_State_UpdatedUtc",
            table: "PlatformObjectStorageMigrationRuns", columns: new[] { "State", "UpdatedUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "PlatformObjectStorageMigrationRuns");
}

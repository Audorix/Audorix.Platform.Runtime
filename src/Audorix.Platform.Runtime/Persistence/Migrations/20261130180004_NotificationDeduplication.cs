using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

public partial class NotificationDeduplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "DeduplicationKey", table: "PlatformNotifications", type: null,
            maxLength: 200, nullable: true);
        migrationBuilder.CreateIndex(name: "IX_PlatformNotifications_DeduplicationKey", table: "PlatformNotifications",
            column: "DeduplicationKey", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_PlatformNotifications_DeduplicationKey", table: "PlatformNotifications");
        migrationBuilder.DropColumn(name: "DeduplicationKey", table: "PlatformNotifications");
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

public partial class SupportSlaTracking : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(name: "FirstResponseDueUtc", table: "SupportConversations", type: null, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "ResolutionDueUtc", table: "SupportConversations", type: null, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "FirstResponseUtc", table: "SupportConversations", type: null, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "FirstResponseBreachedUtc", table: "SupportConversations", type: null, nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "ResolutionBreachedUtc", table: "SupportConversations", type: null, nullable: true);
        migrationBuilder.CreateIndex(name: "IX_SupportConversations_TenantId_FirstResponseDueUtc_FirstResponseUtc_FirstResponseBreachedUtc",
            table: "SupportConversations", columns: new[] { "TenantId", "FirstResponseDueUtc", "FirstResponseUtc", "FirstResponseBreachedUtc" });
        migrationBuilder.CreateIndex(name: "IX_SupportConversations_TenantId_ResolutionDueUtc_Status_ResolutionBreachedUtc",
            table: "SupportConversations", columns: new[] { "TenantId", "ResolutionDueUtc", "Status", "ResolutionBreachedUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_SupportConversations_TenantId_FirstResponseDueUtc_FirstResponseUtc_FirstResponseBreachedUtc", table: "SupportConversations");
        migrationBuilder.DropIndex(name: "IX_SupportConversations_TenantId_ResolutionDueUtc_Status_ResolutionBreachedUtc", table: "SupportConversations");
        migrationBuilder.DropColumn(name: "FirstResponseDueUtc", table: "SupportConversations");
        migrationBuilder.DropColumn(name: "ResolutionDueUtc", table: "SupportConversations");
        migrationBuilder.DropColumn(name: "FirstResponseUtc", table: "SupportConversations");
        migrationBuilder.DropColumn(name: "FirstResponseBreachedUtc", table: "SupportConversations");
        migrationBuilder.DropColumn(name: "ResolutionBreachedUtc", table: "SupportConversations");
    }
}

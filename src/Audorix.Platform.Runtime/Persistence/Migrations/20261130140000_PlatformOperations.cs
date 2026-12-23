using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

public partial class PlatformOperations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("PlatformNotifications", table => new
        {
            Id = table.Column<Guid>(type: null, nullable: false),
            UserId = table.Column<Guid>(type: null, nullable: false),
            Kind = table.Column<string>(type: null, maxLength: 80, nullable: false),
            Title = table.Column<string>(type: null, maxLength: 180, nullable: false),
            Body = table.Column<string>(type: null, maxLength: 1200, nullable: false),
            TargetUrl = table.Column<string>(type: null, maxLength: 500, nullable: true),
            CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
            ReadUtc = table.Column<DateTimeOffset>(type: null, nullable: true)
        }, constraints: table => table.PrimaryKey("PK_PlatformNotifications", x => x.Id));
        migrationBuilder.CreateIndex("IX_PlatformNotifications_UserId_CreatedUtc", "PlatformNotifications", new[] { "UserId", "CreatedUtc" });
        migrationBuilder.CreateIndex("IX_PlatformNotifications_UserId_ReadUtc_CreatedUtc", "PlatformNotifications", new[] { "UserId", "ReadUtc", "CreatedUtc" });

        migrationBuilder.CreateTable("SupportConversations", table => new
        {
            Id = table.Column<Guid>(type: null, nullable: false),
            RequesterUserId = table.Column<Guid>(type: null, nullable: false),
            TenantId = table.Column<Guid>(type: null, nullable: true),
            AssignedToUserId = table.Column<Guid>(type: null, nullable: true),
            Subject = table.Column<string>(type: null, maxLength: 180, nullable: false),
            Status = table.Column<int>(type: null, nullable: false),
            CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
            UpdatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
        }, constraints: table => table.PrimaryKey("PK_SupportConversations", x => x.Id));
        migrationBuilder.CreateIndex("IX_SupportConversations_TenantId_Status_UpdatedUtc", "SupportConversations", new[] { "TenantId", "Status", "UpdatedUtc" });
        migrationBuilder.CreateIndex("IX_SupportConversations_RequesterUserId_UpdatedUtc", "SupportConversations", new[] { "RequesterUserId", "UpdatedUtc" });
        migrationBuilder.CreateIndex("IX_SupportConversations_AssignedToUserId_Status_UpdatedUtc", "SupportConversations", new[] { "AssignedToUserId", "Status", "UpdatedUtc" });

        migrationBuilder.CreateTable("SupportMessages", table => new
        {
            Id = table.Column<Guid>(type: null, nullable: false),
            ConversationId = table.Column<Guid>(type: null, nullable: false),
            AuthorUserId = table.Column<Guid>(type: null, nullable: false),
            Body = table.Column<string>(type: null, maxLength: 8000, nullable: false),
            CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
        }, constraints: table => table.PrimaryKey("PK_SupportMessages", x => x.Id));
        migrationBuilder.CreateIndex("IX_SupportMessages_ConversationId_CreatedUtc", "SupportMessages", new[] { "ConversationId", "CreatedUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("SupportMessages");
        migrationBuilder.DropTable("SupportConversations");
        migrationBuilder.DropTable("PlatformNotifications");
    }
}

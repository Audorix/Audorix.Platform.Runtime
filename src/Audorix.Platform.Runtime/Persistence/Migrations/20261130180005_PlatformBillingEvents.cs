using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

public partial class PlatformBillingEvents : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlatformBillingEvents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: null, nullable: false),
                ProviderId = table.Column<string>(type: null, maxLength: 40, nullable: false),
                EventId = table.Column<string>(type: null, maxLength: 200, nullable: false),
                EventType = table.Column<string>(type: null, maxLength: 200, nullable: false),
                EventCreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: true),
                ReceivedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                ProcessedUtc = table.Column<DateTimeOffset>(type: null, nullable: true),
                State = table.Column<string>(type: null, maxLength: 24, nullable: false),
                PayloadSha256 = table.Column<string>(type: null, maxLength: 64, nullable: false),
                ProtectedPayload = table.Column<string>(type: null, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_PlatformBillingEvents", item => item.Id));

        migrationBuilder.CreateIndex(name: "IX_PlatformBillingEvents_ProviderId_EventId",
            table: "PlatformBillingEvents", columns: new[] { "ProviderId", "EventId" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_PlatformBillingEvents_State_ReceivedUtc",
            table: "PlatformBillingEvents", columns: new[] { "State", "ReceivedUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "PlatformBillingEvents");
}

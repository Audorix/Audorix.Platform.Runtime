using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    public partial class PlatformAiBudgetReservations : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformAiBudgetReservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: null, nullable: false),
                    UserId = table.Column<Guid>(type: null, nullable: false),
                    TenantId = table.Column<Guid>(type: null, nullable: true),
                    EstimatedTokens = table.Column<long>(type: null, nullable: false),
                    State = table.Column<string>(type: null, maxLength: 20, nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                    ExpiresUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_PlatformAiBudgetReservations", item => item.Id));

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAiBudgetReservations_TenantId_State_ExpiresUtc_CreatedUtc",
                table: "PlatformAiBudgetReservations",
                columns: new[] { "TenantId", "State", "ExpiresUtc", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAiBudgetReservations_UserId_State_ExpiresUtc_CreatedUtc",
                table: "PlatformAiBudgetReservations",
                columns: new[] { "UserId", "State", "ExpiresUtc", "CreatedUtc" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "PlatformAiBudgetReservations");
        }
    }
}

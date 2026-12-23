using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformAiUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformAiUsage",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: null, nullable: false),
                    UserId = table.Column<Guid>(type: null, nullable: false),
                    TenantId = table.Column<Guid>(type: null, nullable: true),
                    Provider = table.Column<string>(type: null, maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: null, maxLength: 160, nullable: false),
                    Purpose = table.Column<string>(type: null, maxLength: 80, nullable: false),
                    InputTokens = table.Column<int>(type: null, nullable: false),
                    OutputTokens = table.Column<int>(type: null, nullable: false),
                    EstimatedCost = table.Column<decimal>(type: null, precision: 18, scale: 8, nullable: true),
                    CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAiUsage", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAiUsage_Provider_Model_CreatedUtc",
                table: "PlatformAiUsage",
                columns: new[] { "Provider", "Model", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAiUsage_TenantId_CreatedUtc",
                table: "PlatformAiUsage",
                columns: new[] { "TenantId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAiUsage_UserId_CreatedUtc",
                table: "PlatformAiUsage",
                columns: new[] { "UserId", "CreatedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformAiUsage");
        }
    }
}

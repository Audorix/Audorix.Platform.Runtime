using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformFileFolders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformFileFolders",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: null, nullable: false),
                    ProviderId = table.Column<string>(type: null, maxLength: 80, nullable: false),
                    Path = table.Column<string>(type: null, maxLength: 1000, nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformFileFolders", x => new { x.TenantId, x.ProviderId, x.Path });
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformFileFolders_TenantId_ProviderId_Path",
                table: "PlatformFileFolders",
                columns: new[] { "TenantId", "ProviderId", "Path" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformFileFolders");
        }
    }
}

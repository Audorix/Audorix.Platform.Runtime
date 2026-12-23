using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlatformTenants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformTenants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: null, nullable: false),
                    Name = table.Column<string>(type: null, maxLength: 160, nullable: false),
                    Slug = table.Column<string>(type: null, maxLength: 80, nullable: false),
                    IsActive = table.Column<bool>(type: null, nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: null, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformTenants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlatformTenantMemberships",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: null, nullable: false),
                    UserId = table.Column<Guid>(type: null, nullable: false),
                    IsActive = table.Column<bool>(type: null, nullable: false),
                    JoinedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformTenantMemberships", x => new { x.TenantId, x.UserId });
                    table.ForeignKey(
                        name: "FK_PlatformTenantMemberships_PlatformTenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "PlatformTenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlatformTenantMemberships_PlatformUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "PlatformUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformTenantMemberships_UserId_IsActive",
                table: "PlatformTenantMemberships",
                columns: new[] { "UserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformTenants_Slug",
                table: "PlatformTenants",
                column: "Slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformTenantMemberships");

            migrationBuilder.DropTable(
                name: "PlatformTenants");
        }
    }
}

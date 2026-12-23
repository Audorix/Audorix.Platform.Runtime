using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformTenantInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: null, nullable: false),
                    TenantId = table.Column<Guid>(type: null, nullable: false),
                    InvitedByUserId = table.Column<Guid>(type: null, nullable: true),
                    InvitedUserId = table.Column<Guid>(type: null, nullable: false),
                    Email = table.Column<string>(type: null, maxLength: 256, nullable: false),
                    NormalizedEmail = table.Column<string>(type: null, maxLength: 256, nullable: false),
                    TokenHash = table.Column<string>(type: null, maxLength: 64, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: null, nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: null, nullable: false),
                    AcceptedUtc = table.Column<DateTime>(type: null, nullable: true),
                    RevokedUtc = table.Column<DateTime>(type: null, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformTenantInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlatformTenantInvitations_PlatformTenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "PlatformTenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlatformTenantInvitations_PlatformUsers_InvitedByUserId",
                        column: x => x.InvitedByUserId,
                        principalTable: "PlatformUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PlatformTenantInvitations_PlatformUsers_InvitedUserId",
                        column: x => x.InvitedUserId,
                        principalTable: "PlatformUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformTenantInvitations_InvitedByUserId",
                table: "PlatformTenantInvitations",
                column: "InvitedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformTenantInvitations_InvitedUserId",
                table: "PlatformTenantInvitations",
                column: "InvitedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformTenantInvitations_TenantId_ExpiresUtc",
                table: "PlatformTenantInvitations",
                columns: new[] { "TenantId", "ExpiresUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformTenantInvitations_TenantId_NormalizedEmail",
                table: "PlatformTenantInvitations",
                columns: new[] { "TenantId", "NormalizedEmail" },
                unique: true,
                filter: "\"AcceptedUtc\" IS NULL AND \"RevokedUtc\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformTenantInvitations");
        }
    }
}

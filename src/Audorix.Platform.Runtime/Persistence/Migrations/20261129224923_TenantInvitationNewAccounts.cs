using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantInvitationNewAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PlatformTenantInvitations_PlatformUsers_InvitedUserId",
                table: "PlatformTenantInvitations");

            migrationBuilder.AlterColumn<Guid>(
                name: "InvitedUserId",
                table: "PlatformTenantInvitations",
                type: null,
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: null);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformTenantInvitations_PlatformUsers_InvitedUserId",
                table: "PlatformTenantInvitations",
                column: "InvitedUserId",
                principalTable: "PlatformUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM \"PlatformTenantInvitations\" WHERE \"InvitedUserId\" IS NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformTenantInvitations_PlatformUsers_InvitedUserId",
                table: "PlatformTenantInvitations");

            migrationBuilder.AlterColumn<Guid>(
                name: "InvitedUserId",
                table: "PlatformTenantInvitations",
                type: null,
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: null,
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformTenantInvitations_PlatformUsers_InvitedUserId",
                table: "PlatformTenantInvitations",
                column: "InvitedUserId",
                principalTable: "PlatformUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}

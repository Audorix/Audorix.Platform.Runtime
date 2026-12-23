using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProtectedSetupProfileSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvatarUrl",
                table: "PlatformUsers",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "PlatformUsers",
                maxLength: 160,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "GitHubUrl",
                table: "PlatformUsers",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LinkedInUrl",
                table: "PlatformUsers",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreferredLanguage",
                table: "PlatformUsers",
                maxLength: 2,
                nullable: false,
                defaultValue: "en");

            migrationBuilder.AddColumn<string>(
                name: "ThemeMode",
                table: "PlatformUsers",
                maxLength: 16,
                nullable: false,
                defaultValue: "system");

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "PlatformUsers",
                maxLength: 100,
                nullable: false,
                defaultValue: "UTC");

            migrationBuilder.AddColumn<string>(
                name: "WebsiteUrl",
                table: "PlatformUsers",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PlatformSettings",
                columns: table => new
                {
                    Key = table.Column<string>(maxLength: 160, nullable: false),
                    ValueJson = table.Column<string>(maxLength: 4000, nullable: false),
                    ChangedUtc = table.Column<DateTimeOffset>(nullable: false),
                    ChangedByUserId = table.Column<Guid>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformSettings", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "PlatformSetupState",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false),
                    IsComplete = table.Column<bool>(nullable: false),
                    CompletedUtc = table.Column<DateTimeOffset>(nullable: true),
                    FirstAdministratorUserId = table.Column<Guid>(nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformSetupState", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformSettings_ChangedUtc",
                table: "PlatformSettings",
                column: "ChangedUtc");

            migrationBuilder.Sql("UPDATE \"PlatformUsers\" SET \"DisplayName\" = COALESCE(NULLIF(\"Email\", ''), NULLIF(\"UserName\", '')) WHERE \"DisplayName\" = '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformSettings");

            migrationBuilder.DropTable(
                name: "PlatformSetupState");

            migrationBuilder.DropColumn(
                name: "AvatarUrl",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "DisplayName",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "GitHubUrl",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "LinkedInUrl",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "PreferredLanguage",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "ThemeMode",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "PlatformUsers");

            migrationBuilder.DropColumn(
                name: "WebsiteUrl",
                table: "PlatformUsers");
        }
    }
}

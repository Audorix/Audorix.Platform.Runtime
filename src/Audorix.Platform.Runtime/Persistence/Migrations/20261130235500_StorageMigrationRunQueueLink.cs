using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StorageMigrationRunQueueLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "QueueWorkItemId",
                table: "PlatformObjectStorageMigrationRuns",
                type: null,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlatformObjectStorageMigrationRuns_QueueWorkItemId",
                table: "PlatformObjectStorageMigrationRuns",
                column: "QueueWorkItemId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PlatformObjectStorageMigrationRuns_QueueWorkItemId",
                table: "PlatformObjectStorageMigrationRuns");

            migrationBuilder.DropColumn(
                name: "QueueWorkItemId",
                table: "PlatformObjectStorageMigrationRuns");
        }
    }
}

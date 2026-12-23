using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DurableWorkAndStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformWorkItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(nullable: false),
                    TenantId = table.Column<Guid>(nullable: true),
                    WorkType = table.Column<string>(maxLength: 160, nullable: false),
                    PayloadJson = table.Column<string>(maxLength: 262144, nullable: false),
                    State = table.Column<int>(nullable: false),
                    Attempt = table.Column<int>(nullable: false),
                    MaxAttempts = table.Column<int>(nullable: false),
                    EnqueuedUtc = table.Column<DateTimeOffset>(nullable: false),
                    AvailableUtc = table.Column<DateTimeOffset>(nullable: false),
                    LeaseExpiresUtc = table.Column<DateTimeOffset>(nullable: true),
                    LeaseToken = table.Column<Guid>(nullable: true),
                    LeaseOwner = table.Column<string>(maxLength: 160, nullable: true),
                    CompletedUtc = table.Column<DateTimeOffset>(nullable: true),
                    LastError = table.Column<string>(maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformWorkItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoredObjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(nullable: false),
                    TenantId = table.Column<Guid>(nullable: true),
                    ProviderId = table.Column<string>(maxLength: 80, nullable: false),
                    ObjectKey = table.Column<string>(maxLength: 500, nullable: false),
                    ContentType = table.Column<string>(maxLength: 200, nullable: false),
                    Length = table.Column<long>(nullable: false),
                    Sha256 = table.Column<string>(maxLength: 64, nullable: false),
                    MigrationState = table.Column<string>(maxLength: 40, nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoredObjects", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformWorkItems_State_AvailableUtc_EnqueuedUtc",
                table: "PlatformWorkItems",
                columns: new[] { "State", "AvailableUtc", "EnqueuedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformWorkItems_TenantId_EnqueuedUtc",
                table: "PlatformWorkItems",
                columns: new[] { "TenantId", "EnqueuedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_StoredObjects_ProviderId_ObjectKey",
                table: "StoredObjects",
                columns: new[] { "ProviderId", "ObjectKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StoredObjects_TenantId_CreatedUtc",
                table: "StoredObjects",
                columns: new[] { "TenantId", "CreatedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformWorkItems");

            migrationBuilder.DropTable(
                name: "StoredObjects");
        }
    }
}

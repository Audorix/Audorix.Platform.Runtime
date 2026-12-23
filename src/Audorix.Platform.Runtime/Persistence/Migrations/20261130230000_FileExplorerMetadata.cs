using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

public partial class FileExplorerMetadata : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "FileName", table: "StoredObjects", type: null, maxLength: 180, nullable: true);
        migrationBuilder.AddColumn<string>(name: "FolderPath", table: "StoredObjects", type: null, maxLength: 1000,
            nullable: false, defaultValue: string.Empty);
        migrationBuilder.CreateIndex(name: "IX_StoredObjects_TenantId_FolderPath_FileName", table: "StoredObjects",
            columns: new[] { "TenantId", "FolderPath", "FileName" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_StoredObjects_TenantId_FolderPath_FileName", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "FileName", table: "StoredObjects");
        migrationBuilder.DropColumn(name: "FolderPath", table: "StoredObjects");
    }
}

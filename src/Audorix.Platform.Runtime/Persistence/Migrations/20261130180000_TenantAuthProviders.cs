using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

[DbContext(typeof(PlatformDbContext))]
[Migration("20261130180000_TenantAuthProviders")]
public partial class TenantAuthProviders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name: "PlatformTenantAuthProviders", columns: table => new
        {
            TenantId = table.Column<Guid>(type: null, nullable: false),
            ProviderId = table.Column<string>(type: null, maxLength: 40, nullable: false),
            IsEnabled = table.Column<bool>(type: null, nullable: false),
            ChangedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
            ChangedByUserId = table.Column<Guid>(type: null, nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_PlatformTenantAuthProviders", row => new { row.TenantId, row.ProviderId });
            table.ForeignKey("FK_PlatformTenantAuthProviders_PlatformTenants_TenantId", row => row.TenantId,
                "PlatformTenants", "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey("FK_PlatformTenantAuthProviders_PlatformUsers_ChangedByUserId", row => row.ChangedByUserId,
                "PlatformUsers", "Id", onDelete: ReferentialAction.Restrict);
        });
        migrationBuilder.CreateIndex("IX_PlatformTenantAuthProviders_ProviderId_IsEnabled", "PlatformTenantAuthProviders",
            new[] { "ProviderId", "IsEnabled" });
        migrationBuilder.CreateIndex("IX_PlatformTenantAuthProviders_ChangedByUserId", "PlatformTenantAuthProviders", "ChangedByUserId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("PlatformTenantAuthProviders");
}

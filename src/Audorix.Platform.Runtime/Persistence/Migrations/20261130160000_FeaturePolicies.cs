using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

[DbContext(typeof(PlatformDbContext))]
[Migration("20261130160000_FeaturePolicies")]
public partial class FeaturePolicies : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("FeaturePolicies", table => new
        {
            Id = table.Column<Guid>(type: null, nullable: false),
            ScopeKey = table.Column<string>(type: null, maxLength: 80, nullable: false),
            TenantId = table.Column<Guid>(type: null, nullable: true),
            TargetType = table.Column<string>(type: null, maxLength: 16, nullable: false),
            TargetId = table.Column<string>(type: null, maxLength: 160, nullable: false),
            Visible = table.Column<bool>(type: null, nullable: true),
            Enabled = table.Column<bool>(type: null, nullable: true),
            ChangedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
            ChangedByUserId = table.Column<Guid>(type: null, nullable: false)
        }, constraints: table => table.PrimaryKey("PK_FeaturePolicies", x => x.Id));
        migrationBuilder.CreateIndex("IX_FeaturePolicies_ScopeKey_TargetType_TargetId", "FeaturePolicies",
            new[] { "ScopeKey", "TargetType", "TargetId" }, unique: true);
        migrationBuilder.CreateIndex("IX_FeaturePolicies_TenantId_ChangedUtc", "FeaturePolicies", new[] { "TenantId", "ChangedUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("FeaturePolicies");
}

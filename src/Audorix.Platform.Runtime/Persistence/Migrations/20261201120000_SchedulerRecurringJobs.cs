using Audorix.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations;

[DbContext(typeof(PlatformDbContext))]
[Migration("20261201120000_SchedulerRecurringJobs")]
public sealed class SchedulerRecurringJobs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PlatformScheduledJobs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: null, nullable: false),
                TenantId = table.Column<Guid>(type: null, nullable: true),
                Name = table.Column<string>(type: null, maxLength: 160, nullable: false),
                WorkType = table.Column<string>(type: null, maxLength: 160, nullable: false),
                PayloadJson = table.Column<string>(type: null, maxLength: 262144, nullable: false),
                IsRecurring = table.Column<bool>(type: null, nullable: false),
                IntervalMinutes = table.Column<int>(type: null, nullable: true),
                NextRunUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                LastRunUtc = table.Column<DateTimeOffset>(type: null, nullable: true),
                IsEnabled = table.Column<bool>(type: null, nullable: false),
                CreatedByUserId = table.Column<Guid>(type: null, nullable: false),
                CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                UpdatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_PlatformScheduledJobs", item => item.Id));

        migrationBuilder.CreateTable(
            name: "PlatformScheduledJobExecutions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: null, nullable: false),
                ScheduleId = table.Column<Guid>(type: null, nullable: false),
                WorkItemId = table.Column<Guid>(type: null, nullable: false),
                ScheduledForUtc = table.Column<DateTimeOffset>(type: null, nullable: false),
                EnqueuedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_PlatformScheduledJobExecutions", item => item.Id));

        migrationBuilder.CreateIndex("IX_PlatformScheduledJobs_IsEnabled_NextRunUtc", "PlatformScheduledJobs",
            new[] { "IsEnabled", "NextRunUtc" });
        migrationBuilder.CreateIndex("IX_PlatformScheduledJobs_TenantId_CreatedUtc", "PlatformScheduledJobs",
            new[] { "TenantId", "CreatedUtc" });
        migrationBuilder.CreateIndex("IX_PlatformScheduledJobExecutions_WorkItemId", "PlatformScheduledJobExecutions",
            "WorkItemId", unique: true);
        migrationBuilder.CreateIndex("IX_PlatformScheduledJobExecutions_ScheduleId_ScheduledForUtc", "PlatformScheduledJobExecutions",
            new[] { "ScheduleId", "ScheduledForUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "PlatformScheduledJobExecutions");
        migrationBuilder.DropTable(name: "PlatformScheduledJobs");
    }
}

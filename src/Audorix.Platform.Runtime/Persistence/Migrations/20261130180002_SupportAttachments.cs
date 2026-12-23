using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Audorix.Platform.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SupportAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupportAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: null, nullable: false),
                    ConversationId = table.Column<Guid>(type: null, nullable: false),
                    StoredObjectId = table.Column<Guid>(type: null, nullable: false),
                    UploadedByUserId = table.Column<Guid>(type: null, nullable: false),
                    FileName = table.Column<string>(type: null, maxLength: 180, nullable: false),
                    ContentType = table.Column<string>(type: null, maxLength: 200, nullable: false),
                    Length = table.Column<long>(type: null, nullable: false),
                    CreatedUtc = table.Column<DateTimeOffset>(type: null, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupportAttachments_SupportConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "SupportConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupportAttachments_ConversationId_CreatedUtc",
                table: "SupportAttachments",
                columns: new[] { "ConversationId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportAttachments_StoredObjectId",
                table: "SupportAttachments",
                column: "StoredObjectId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SupportAttachments");
        }
    }
}


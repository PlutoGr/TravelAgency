using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Media.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChatAttachmentBound : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ChatAttached",
                table: "MediaFiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ChatAttached",
                table: "MediaFiles");
        }
    }
}

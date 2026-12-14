using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChatPresenceStaffFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_staff",
                table: "chat_presence",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_staff",
                table: "chat_presence");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSystemMessageEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "event_data",
                table: "chat_messages",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "event_type",
                table: "chat_messages",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "event_data",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "event_type",
                table: "chat_messages");
        }
    }
}

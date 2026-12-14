using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChatConversationModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Старые чаты заявок тестовые: сообщения удаляются без переноса.
            migrationBuilder.Sql("DELETE FROM chat_messages;");

            migrationBuilder.AlterColumn<Guid>(
                name: "booking_id",
                table: "chat_messages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<int>(
                name: "channel",
                table: "chat_messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "client_message_id",
                table: "chat_messages",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "conversation_id",
                table: "chat_messages",
                type: "uuid",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "event_key",
                table: "chat_messages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "external_message_id",
                table: "chat_messages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "kind",
                table: "chat_messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "seq",
                table: "chat_messages",
                type: "bigint",
                nullable: false);

            migrationBuilder.CreateTable(
                name: "chat_conversations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_id = table.Column<Guid>(type: "uuid", nullable: false),
                    client_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    last_seq = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    last_message_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    client_read_seq = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    client_read_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    client_read_by = table.Column<Guid>(type: "uuid", nullable: true),
                    agency_read_seq = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    agency_read_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    agency_read_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_conversations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "chat_presence",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_presence", x => x.user_id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_chat_messages_client_message",
                table: "chat_messages",
                columns: new[] { "conversation_id", "sender_id", "client_message_id" },
                unique: true,
                filter: "client_message_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_chat_messages_conversation_seq",
                table: "chat_messages",
                columns: new[] { "conversation_id", "seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_chat_messages_event_key",
                table: "chat_messages",
                column: "event_key",
                unique: true,
                filter: "event_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_chat_conversations_client_id",
                table: "chat_conversations",
                column: "client_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_chat_messages_conversation_id",
                table: "chat_messages",
                column: "conversation_id",
                principalTable: "chat_conversations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM chat_messages;");

            migrationBuilder.DropForeignKey(
                name: "fk_chat_messages_conversation_id",
                table: "chat_messages");

            migrationBuilder.DropTable(
                name: "chat_conversations");

            migrationBuilder.DropTable(
                name: "chat_presence");

            migrationBuilder.DropIndex(
                name: "ux_chat_messages_client_message",
                table: "chat_messages");

            migrationBuilder.DropIndex(
                name: "ux_chat_messages_conversation_seq",
                table: "chat_messages");

            migrationBuilder.DropIndex(
                name: "ux_chat_messages_event_key",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "channel",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "client_message_id",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "conversation_id",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "event_key",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "external_message_id",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "seq",
                table: "chat_messages");

            migrationBuilder.AlterColumn<Guid>(
                name: "booking_id",
                table: "chat_messages",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}

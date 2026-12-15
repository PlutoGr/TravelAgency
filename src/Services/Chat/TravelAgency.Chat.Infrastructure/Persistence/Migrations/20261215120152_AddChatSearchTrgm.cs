using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChatSearchTrgm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION chat_message_search_document(message_text text, message_attachments jsonb)
                RETURNS text
                LANGUAGE plpgsql
                IMMUTABLE
                PARALLEL SAFE
                AS $$
                DECLARE
                    names text;
                BEGIN
                    IF message_attachments IS NOT NULL AND jsonb_typeof(message_attachments) = 'array' THEN
                        SELECT string_agg(item ->> 'fileName', E'\n' ORDER BY ordinality)
                        INTO names
                        FROM jsonb_array_elements(message_attachments) WITH ORDINALITY AS entry(item, ordinality);
                    END IF;

                    RETURN coalesce(message_text, '') || E'\n' || coalesce(names, '');
                END;
                $$;
                """);

            migrationBuilder.AddColumn<string>(
                name: "search_document",
                table: "chat_messages",
                type: "text",
                nullable: true,
                computedColumnSql: "chat_message_search_document(text, attachments)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_human_text_trgm",
                table: "chat_messages",
                column: "text",
                filter: "kind = 0")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_chat_messages_search_document_trgm",
                table: "chat_messages",
                column: "search_document")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_chat_conversations_client_name_trgm",
                table: "chat_conversations",
                column: "client_name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_chat_messages_human_text_trgm",
                table: "chat_messages");

            migrationBuilder.DropIndex(
                name: "ix_chat_messages_search_document_trgm",
                table: "chat_messages");

            migrationBuilder.DropIndex(
                name: "ix_chat_conversations_client_name_trgm",
                table: "chat_conversations");

            migrationBuilder.DropColumn(
                name: "search_document",
                table: "chat_messages");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.Sql(
                """
                DROP FUNCTION IF EXISTS chat_message_search_document(text, jsonb);
                """);
        }
    }
}

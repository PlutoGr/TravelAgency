using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSearchSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "search_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    query_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    query = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    progress = table.Column<int>(type: "integer", nullable: false),
                    source_states = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_search_sessions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "search_offers",
                columns: table => new
                {
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    merge_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    fold_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    hotel_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operator_id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_rub = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    public_json = table.Column<string>(type: "jsonb", nullable: false),
                    staff_json = table.Column<string>(type: "jsonb", nullable: false),
                    actualized_json = table.Column<string>(type: "jsonb", nullable: true),
                    actualized_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_search_offers", x => x.offer_id);
                    table.ForeignKey(
                        name: "FK_search_offers_search_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "search_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_search_offers_session_id_fold_key",
                table: "search_offers",
                columns: new[] { "session_id", "fold_key" });

            migrationBuilder.CreateIndex(
                name: "IX_search_offers_session_id_merge_key",
                table: "search_offers",
                columns: new[] { "session_id", "merge_key" });

            migrationBuilder.CreateIndex(
                name: "IX_search_offers_session_id_price_rub",
                table: "search_offers",
                columns: new[] { "session_id", "price_rub" });

            migrationBuilder.CreateIndex(
                name: "IX_search_sessions_expires_at",
                table: "search_sessions",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_search_sessions_query_key",
                table: "search_sessions",
                column: "query_key");

            migrationBuilder.Sql("""
                ALTER TABLE search_offers SET UNLOGGED;
                ALTER TABLE search_sessions SET UNLOGGED;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "search_offers");

            migrationBuilder.DropTable(
                name: "search_sessions");
        }
    }
}

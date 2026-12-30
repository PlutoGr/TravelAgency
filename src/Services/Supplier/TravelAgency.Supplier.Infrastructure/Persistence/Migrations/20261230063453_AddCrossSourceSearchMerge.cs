using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCrossSourceSearchMerge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "next_offer_seq",
                table: "search_sessions",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "arrival_seq",
                table: "search_offers",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.Sql("""
                DELETE FROM search_offers AS o
                USING (
                    SELECT offer_id,
                           ROW_NUMBER() OVER (
                               PARTITION BY session_id, merge_key, source_id
                               ORDER BY price_rub, received_at DESC, offer_id) AS n
                    FROM search_offers
                ) AS d
                WHERE o.offer_id = d.offer_id AND d.n > 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_search_offers_session_id_arrival_seq",
                table: "search_offers",
                columns: new[] { "session_id", "arrival_seq" });

            migrationBuilder.CreateIndex(
                name: "IX_search_offers_session_id_merge_key_source_id",
                table: "search_offers",
                columns: new[] { "session_id", "merge_key", "source_id" },
                unique: true);

            migrationBuilder.Sql("""
                WITH ordered AS (
                    SELECT offer_id,
                           ROW_NUMBER() OVER (PARTITION BY session_id ORDER BY received_at, offer_id) AS seq
                    FROM search_offers
                )
                UPDATE search_offers AS o
                SET arrival_seq = ordered.seq
                FROM ordered
                WHERE o.offer_id = ordered.offer_id;

                UPDATE search_sessions AS s
                SET next_offer_seq = COALESCE((
                    SELECT MAX(o.arrival_seq) FROM search_offers AS o WHERE o.session_id = s.id
                ), 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_search_offers_session_id_arrival_seq",
                table: "search_offers");

            migrationBuilder.DropIndex(
                name: "IX_search_offers_session_id_merge_key_source_id",
                table: "search_offers");

            migrationBuilder.DropColumn(
                name: "next_offer_seq",
                table: "search_sessions");

            migrationBuilder.DropColumn(
                name: "arrival_seq",
                table: "search_offers");
        }
    }
}

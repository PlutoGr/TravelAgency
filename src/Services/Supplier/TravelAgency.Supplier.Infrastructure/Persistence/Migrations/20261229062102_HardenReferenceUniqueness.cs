using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenReferenceUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_resorts_country_id_name",
                table: "resorts");

            migrationBuilder.DropIndex(
                name: "IX_operators_name",
                table: "operators");

            migrationBuilder.DropIndex(
                name: "IX_departure_cities_name",
                table: "departure_cities");

            migrationBuilder.DropIndex(
                name: "IX_countries_name",
                table: "countries");

            migrationBuilder.CreateIndex(
                name: "IX_resorts_country_id_name",
                table: "resorts",
                columns: new[] { "country_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_operators_name",
                table: "operators",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_departure_cities_name",
                table: "departure_cities",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_countries_name",
                table: "countries",
                column: "name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_resorts_country_id_name",
                table: "resorts");

            migrationBuilder.DropIndex(
                name: "IX_operators_name",
                table: "operators");

            migrationBuilder.DropIndex(
                name: "IX_departure_cities_name",
                table: "departure_cities");

            migrationBuilder.DropIndex(
                name: "IX_countries_name",
                table: "countries");

            migrationBuilder.CreateIndex(
                name: "IX_resorts_country_id_name",
                table: "resorts",
                columns: new[] { "country_id", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_operators_name",
                table: "operators",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_departure_cities_name",
                table: "departure_cities",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_countries_name",
                table: "countries",
                column: "name");
        }
    }
}

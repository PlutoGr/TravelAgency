using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CaseInsensitiveDictionaryNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX "IX_countries_name_lower" ON countries (lower(name));
                CREATE UNIQUE INDEX "IX_departure_cities_name_lower" ON departure_cities (lower(name));
                CREATE UNIQUE INDEX "IX_operators_name_lower" ON operators (lower(name));
                CREATE UNIQUE INDEX "IX_resorts_country_id_name_lower" ON resorts (country_id, lower(name));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS "IX_countries_name_lower";
                DROP INDEX IF EXISTS "IX_departure_cities_name_lower";
                DROP INDEX IF EXISTS "IX_operators_name_lower";
                DROP INDEX IF EXISTS "IX_resorts_country_id_name_lower";
                """);
        }
    }
}

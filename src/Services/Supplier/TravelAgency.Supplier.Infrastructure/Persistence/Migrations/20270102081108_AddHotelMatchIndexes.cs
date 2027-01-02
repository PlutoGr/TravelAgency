using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHotelMatchIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_hotels_country_id_latitude_longitude",
                table: "hotels",
                columns: new[] { "country_id", "latitude", "longitude" },
                filter: "latitude IS NOT NULL AND longitude IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_hotels_country_id_latitude_longitude",
                table: "hotels");
        }
    }
}

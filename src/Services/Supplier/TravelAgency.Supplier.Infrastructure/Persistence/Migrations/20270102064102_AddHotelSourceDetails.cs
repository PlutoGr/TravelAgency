using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHotelSourceDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "hotel_mappings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "details_latitude",
                table: "hotel_mappings",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "details_longitude",
                table: "hotel_mappings",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "room_types",
                table: "hotel_mappings",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "hotel_mapping_photos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    hotel_mapping_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    media_file_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_hotel_mapping_photos", x => x.id);
                    table.ForeignKey(
                        name: "FK_hotel_mapping_photos_hotel_mappings_hotel_mapping_id",
                        column: x => x.hotel_mapping_id,
                        principalTable: "hotel_mappings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_hotel_mapping_photos_hotel_mapping_id_position",
                table: "hotel_mapping_photos",
                columns: new[] { "hotel_mapping_id", "position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "hotel_mapping_photos");

            migrationBuilder.DropColumn(
                name: "description",
                table: "hotel_mappings");

            migrationBuilder.DropColumn(
                name: "details_latitude",
                table: "hotel_mappings");

            migrationBuilder.DropColumn(
                name: "details_longitude",
                table: "hotel_mappings");

            migrationBuilder.DropColumn(
                name: "room_types",
                table: "hotel_mappings");
        }
    }
}

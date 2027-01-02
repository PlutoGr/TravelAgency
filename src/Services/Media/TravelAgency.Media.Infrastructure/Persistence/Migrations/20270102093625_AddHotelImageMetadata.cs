using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Media.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHotelImageMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Attribution",
                table: "MediaFiles",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentHash",
                table: "MediaFiles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "License",
                table: "MediaFiles",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "MediaFiles",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaFiles_ContentHash",
                table: "MediaFiles",
                column: "ContentHash",
                unique: true,
                filter: "\"Purpose\" = 'hotel-image' AND \"Status\" = 'Active' AND \"ContentHash\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MediaFiles_ContentHash",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "Attribution",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "ContentHash",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "License",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "MediaFiles");
        }
    }
}

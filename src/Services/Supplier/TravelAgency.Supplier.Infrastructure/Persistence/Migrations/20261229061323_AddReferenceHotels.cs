using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReferenceHotels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "countries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_countries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "departure_cities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_departure_cities", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "operators",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operators", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "source_dictionary_map",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_dictionary_map", x => x.id);
                    table.ForeignKey(
                        name: "FK_source_dictionary_map_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "resorts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    country_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resorts", x => x.id);
                    table.ForeignKey(
                        name: "FK_resorts_countries_country_id",
                        column: x => x.country_id,
                        principalTable: "countries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "hotels",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    country_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resort_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stars = table.Column<int>(type: "integer", nullable: true),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_hotels", x => x.id);
                    table.ForeignKey(
                        name: "FK_hotels_countries_country_id",
                        column: x => x.country_id,
                        principalTable: "countries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_hotels_resorts_resort_id",
                        column: x => x.resort_id,
                        principalTable: "resorts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "hotel_mappings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_hotel_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    hotel_id = table.Column<Guid>(type: "uuid", nullable: true),
                    candidate_hotel_id = table.Column<Guid>(type: "uuid", nullable: true),
                    score = table.Column<double>(type: "double precision", nullable: true),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    raw = table.Column<string>(type: "jsonb", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_hotel_mappings", x => x.id);
                    table.ForeignKey(
                        name: "FK_hotel_mappings_hotels_hotel_id",
                        column: x => x.hotel_id,
                        principalTable: "hotels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_hotel_mappings_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "meal_types",
                columns: new[] { "id", "code", "name" },
                values: new object[] { new Guid("a1111111-1111-4111-8111-111111111107"), "OTHER", "другое" });

            migrationBuilder.CreateIndex(
                name: "IX_countries_name",
                table: "countries",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_departure_cities_name",
                table: "departure_cities",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_hotel_mappings_hotel_id",
                table: "hotel_mappings",
                column: "hotel_id");

            migrationBuilder.CreateIndex(
                name: "IX_hotel_mappings_source_id_source_hotel_code",
                table: "hotel_mappings",
                columns: new[] { "source_id", "source_hotel_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_hotel_mappings_state",
                table: "hotel_mappings",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "IX_hotels_country_id",
                table: "hotels",
                column: "country_id");

            migrationBuilder.CreateIndex(
                name: "IX_hotels_normalized_name",
                table: "hotels",
                column: "normalized_name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_hotels_resort_id",
                table: "hotels",
                column: "resort_id");

            migrationBuilder.CreateIndex(
                name: "IX_operators_name",
                table: "operators",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "IX_resorts_country_id_name",
                table: "resorts",
                columns: new[] { "country_id", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_source_dictionary_map_source_id_kind_source_code",
                table: "source_dictionary_map",
                columns: new[] { "source_id", "kind", "source_code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "departure_cities");

            migrationBuilder.DropTable(
                name: "hotel_mappings");

            migrationBuilder.DropTable(
                name: "operators");

            migrationBuilder.DropTable(
                name: "source_dictionary_map");

            migrationBuilder.DropTable(
                name: "hotels");

            migrationBuilder.DropTable(
                name: "resorts");

            migrationBuilder.DropTable(
                name: "countries");

            migrationBuilder.DeleteData(
                table: "meal_types",
                keyColumn: "id",
                keyValue: new Guid("a1111111-1111-4111-8111-111111111107"));
        }
    }
}

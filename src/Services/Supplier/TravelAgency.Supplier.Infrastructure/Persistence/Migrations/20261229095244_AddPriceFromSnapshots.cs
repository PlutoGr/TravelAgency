using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPriceFromSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "price_from",
                columns: table => new
                {
                    hotel_id = table.Column<Guid>(type: "uuid", nullable: false),
                    departure_city_id = table.Column<Guid>(type: "uuid", nullable: false),
                    week_start = table.Column<DateOnly>(type: "date", nullable: false),
                    nights_bucket = table.Column<int>(type: "integer", nullable: false),
                    price_rub = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    meal_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    operator_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_ref = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_price_from", x => new { x.hotel_id, x.departure_city_id, x.week_start, x.nights_bucket });
                    table.ForeignKey(
                        name: "FK_price_from_departure_cities_departure_city_id",
                        column: x => x.departure_city_id,
                        principalTable: "departure_cities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_price_from_hotels_hotel_id",
                        column: x => x.hotel_id,
                        principalTable: "hotels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_price_from_operators_operator_id",
                        column: x => x.operator_id,
                        principalTable: "operators",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_price_from_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "showcase_directions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    country_id = table.Column<Guid>(type: "uuid", nullable: false),
                    departure_city_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resort_id = table.Column<Guid>(type: "uuid", nullable: true),
                    departure_from = table.Column<DateOnly>(type: "date", nullable: false),
                    departure_to = table.Column<DateOnly>(type: "date", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    origin = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_showcase_directions", x => x.id);
                    table.ForeignKey(
                        name: "FK_showcase_directions_countries_country_id",
                        column: x => x.country_id,
                        principalTable: "countries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_showcase_directions_departure_cities_departure_city_id",
                        column: x => x.departure_city_id,
                        principalTable: "departure_cities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_showcase_directions_resorts_resort_id",
                        column: x => x.resort_id,
                        principalTable: "resorts",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_showcase_directions_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "showcase_direction_days",
                columns: table => new
                {
                    direction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    requests_used = table.Column<int>(type: "integer", nullable: false),
                    waiting = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_showcase_direction_days", x => new { x.direction_id, x.source_id, x.day });
                    table.ForeignKey(
                        name: "FK_showcase_direction_days_showcase_directions_direction_id",
                        column: x => x.direction_id,
                        principalTable: "showcase_directions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_showcase_direction_days_sources_source_id",
                        column: x => x.source_id,
                        principalTable: "sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_price_from_departure_city_id_week_start",
                table: "price_from",
                columns: new[] { "departure_city_id", "week_start" });

            migrationBuilder.CreateIndex(
                name: "IX_price_from_expires_at",
                table: "price_from",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_price_from_operator_id",
                table: "price_from",
                column: "operator_id");

            migrationBuilder.CreateIndex(
                name: "IX_price_from_source_id",
                table: "price_from",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_direction_days_source_id",
                table: "showcase_direction_days",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_directions_country_id",
                table: "showcase_directions",
                column: "country_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_directions_departure_city_id",
                table: "showcase_directions",
                column: "departure_city_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_directions_position",
                table: "showcase_directions",
                column: "position");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_directions_resort_id",
                table: "showcase_directions",
                column: "resort_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_directions_source_id_country_id_departure_city_id_~",
                table: "showcase_directions",
                columns: new[] { "source_id", "country_id", "departure_city_id", "resort_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "price_from");

            migrationBuilder.DropTable(
                name: "showcase_direction_days");

            migrationBuilder.DropTable(
                name: "showcase_directions");
        }
    }
}

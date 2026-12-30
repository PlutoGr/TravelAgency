using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShowcaseDirectionStaff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "showcase_direction_log",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    direction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    details = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_showcase_direction_log", x => x.id);
                    table.ForeignKey(
                        name: "FK_showcase_direction_log_showcase_directions_direction_id",
                        column: x => x.direction_id,
                        principalTable: "showcase_directions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "showcase_direction_suggestions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    direction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    country_id = table.Column<Guid>(type: "uuid", nullable: false),
                    departure_city_id = table.Column<Guid>(type: "uuid", nullable: false),
                    resort_id = table.Column<Guid>(type: "uuid", nullable: true),
                    departure_from = table.Column<DateOnly>(type: "date", nullable: true),
                    departure_to = table.Column<DateOnly>(type: "date", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    estimated_requests_per_day = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_showcase_direction_suggestions", x => x.id);
                    table.ForeignKey(
                        name: "FK_showcase_direction_suggestions_showcase_directions_directio~",
                        column: x => x.direction_id,
                        principalTable: "showcase_directions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_showcase_direction_log_at",
                table: "showcase_direction_log",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_direction_log_direction_id",
                table: "showcase_direction_log",
                column: "direction_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_direction_suggestions_direction_id",
                table: "showcase_direction_suggestions",
                column: "direction_id");

            migrationBuilder.CreateIndex(
                name: "IX_showcase_direction_suggestions_state",
                table: "showcase_direction_suggestions",
                column: "state");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "showcase_direction_log");

            migrationBuilder.DropTable(
                name: "showcase_direction_suggestions");
        }
    }
}

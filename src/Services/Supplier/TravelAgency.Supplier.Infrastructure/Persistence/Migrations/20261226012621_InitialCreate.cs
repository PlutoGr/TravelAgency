using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm;");

            migrationBuilder.CreateTable(
                name: "meal_types",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_meal_types", x => x.id);
                });

            migrationBuilder.InsertData(
                table: "meal_types",
                columns: new[] { "id", "code", "name" },
                values: new object[,]
                {
                    { new Guid("a1111111-1111-4111-8111-111111111101"), "RO", "Без питания" },
                    { new Guid("a1111111-1111-4111-8111-111111111102"), "BB", "Завтрак" },
                    { new Guid("a1111111-1111-4111-8111-111111111103"), "HB", "Полупансион" },
                    { new Guid("a1111111-1111-4111-8111-111111111104"), "FB", "Полный пансион" },
                    { new Guid("a1111111-1111-4111-8111-111111111105"), "AI", "Всё включено" },
                    { new Guid("a1111111-1111-4111-8111-111111111106"), "UAI", "Ультра всё включено" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_meal_types_code",
                table: "meal_types",
                column: "code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "meal_types");

            migrationBuilder.Sql("DROP EXTENSION IF EXISTS pg_trgm;");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;
using TravelAgency.Identity.Infrastructure.Persistence;

#nullable disable

namespace TravelAgency.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GrantShowcaseRight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(ShowcaseGrantMigrationSql.GrantShowcase);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(ShowcaseGrantMigrationSql.RevokeShowcase);
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserAdminRightsAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GrantedRightsJson",
                table: "UserAdminAudit",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RevokedRightsJson",
                table: "UserAdminAudit",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GrantedRightsJson",
                table: "UserAdminAudit");

            migrationBuilder.DropColumn(
                name: "RevokedRightsJson",
                table: "UserAdminAudit");
        }
    }
}

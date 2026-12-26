using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Supplier.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LimitOneRunningJobPerSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_runs_source_id",
                table: "runs");

            migrationBuilder.CreateIndex(
                name: "IX_runs_source_id_job_kind_running",
                table: "runs",
                columns: new[] { "source_id", "job_kind" },
                unique: true,
                filter: "status = 'running'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_runs_source_id_job_kind_running",
                table: "runs");

            migrationBuilder.CreateIndex(
                name: "IX_runs_source_id",
                table: "runs",
                column: "source_id");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Media.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChatAttachmentScan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ChatClientId",
                table: "MediaFiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastScanAttemptAt",
                table: "MediaFiles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScanAttemptCount",
                table: "MediaFiles",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ScanStatus",
                table: "MediaFiles",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ChatClientId",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "LastScanAttemptAt",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "ScanAttemptCount",
                table: "MediaFiles");

            migrationBuilder.DropColumn(
                name: "ScanStatus",
                table: "MediaFiles");
        }
    }
}

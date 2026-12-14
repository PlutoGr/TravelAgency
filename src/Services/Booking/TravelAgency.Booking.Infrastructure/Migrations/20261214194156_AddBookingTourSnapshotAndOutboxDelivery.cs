using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TravelAgency.Booking.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingTourSnapshotAndOutboxDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "OutboxMessages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "LastError",
                table: "OutboxMessages",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                table: "OutboxMessages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TourDurationDaysSnapshot",
                table: "Bookings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TourTitleSnapshot",
                table: "Bookings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            // Прежние «заявка создана» уже не ждут карточку: задним числом их не создаём.
            migrationBuilder.Sql(
                """
                UPDATE "OutboxMessages"
                SET "Status" = 1
                WHERE "EventType" = 'BookingCreated' AND "Status" = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "LastError",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "TourDurationDaysSnapshot",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "TourTitleSnapshot",
                table: "Bookings");
        }
    }
}

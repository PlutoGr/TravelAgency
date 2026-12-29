using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Infrastructure.Persistence.Configurations;

public class BookingOfferSnapshotConfiguration : IEntityTypeConfiguration<BookingOfferSnapshot>
{
    public void Configure(EntityTypeBuilder<BookingOfferSnapshot> builder)
    {
        builder.ToTable("booking_offer_snapshots");
        builder.HasKey(s => s.BookingId);
        builder.Property(s => s.BookingId).HasColumnName("booking_id").ValueGeneratedNever();
        builder.Property(s => s.SchemaVersion).HasColumnName("schema_version").IsRequired();
        builder.Property(s => s.PublicJson).HasColumnName("public_json").IsRequired();
        builder.Property(s => s.StaffJson).HasColumnName("staff_json").IsRequired();
        builder.Property(s => s.PriceConfirmed).HasColumnName("price_confirmed").IsRequired();
        builder.Property(s => s.ActualizedAt).HasColumnName("actualized_at");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Ignore(s => s.Title);
        builder.Ignore(s => s.Nights);
    }
}

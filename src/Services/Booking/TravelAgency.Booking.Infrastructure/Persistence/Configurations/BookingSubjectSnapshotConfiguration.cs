using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Infrastructure.Persistence.Configurations;

public class BookingSubjectSnapshotConfiguration : IEntityTypeConfiguration<BookingSubjectSnapshot>
{
    public void Configure(EntityTypeBuilder<BookingSubjectSnapshot> builder)
    {
        builder.ToTable("booking_subject_snapshots");
        builder.HasKey(s => s.BookingId);
        builder.Property(s => s.BookingId).HasColumnName("booking_id").ValueGeneratedNever();
        builder.Property(s => s.Title).HasColumnName("title").HasMaxLength(Domain.Entities.Booking.MaxTourTitleSnapshotLength).IsRequired();
        builder.Property(s => s.StartDate).HasColumnName("start_date");
        builder.Property(s => s.EndDate).HasColumnName("end_date");
        builder.Property(s => s.Nights).HasColumnName("nights");
        builder.Property(s => s.Country).HasColumnName("country").HasMaxLength(100);
        builder.Property(s => s.Description).HasColumnName("description").IsRequired();
        builder.Property(s => s.Price).HasColumnName("price").HasPrecision(18, 2).IsRequired();
        builder.Property(s => s.Currency).HasColumnName("currency").HasMaxLength(8).IsRequired();
        builder.Property(s => s.DurationDays).HasColumnName("duration_days").IsRequired();
        builder.Property(s => s.TourRemoved).HasColumnName("tour_removed").IsRequired();
        builder.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();
    }
}

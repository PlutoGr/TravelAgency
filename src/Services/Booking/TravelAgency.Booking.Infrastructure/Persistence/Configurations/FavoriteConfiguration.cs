using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Infrastructure.Persistence.Configurations;

public class FavoriteConfiguration : IEntityTypeConfiguration<Favorite>
{
    public void Configure(EntityTypeBuilder<Favorite> builder)
    {
        builder.ToTable("Favorites");

        builder.HasKey(f => f.Id);
        // Id ставит домен (Guid.NewGuid()), база его не генерирует.
        builder.Property(f => f.Id).ValueGeneratedNever();

        builder.Property(f => f.UserId).IsRequired();
        builder.Property(f => f.TourId);
        builder.Property(f => f.HotelId);
        builder.Property(f => f.AddedAt).IsRequired();

        builder.HasIndex(f => new { f.UserId, f.TourId }).IsUnique();
        builder.HasIndex(f => new { f.UserId, f.HotelId }).IsUnique();
    }
}

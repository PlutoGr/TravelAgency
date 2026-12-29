using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence.Configurations;

public sealed class PriceFromSnapshotConfiguration : IEntityTypeConfiguration<PriceFromSnapshot>
{
    public void Configure(EntityTypeBuilder<PriceFromSnapshot> builder)
    {
        builder.ToTable("price_from");
        builder.HasKey(x => new { x.HotelId, x.DepartureCityId, x.WeekStart, x.NightsBucket });
        builder.Property(x => x.HotelId).HasColumnName("hotel_id");
        builder.Property(x => x.DepartureCityId).HasColumnName("departure_city_id");
        builder.Property(x => x.WeekStart).HasColumnName("week_start");
        builder.Property(x => x.NightsBucket).HasColumnName("nights_bucket");
        builder.Property(x => x.PriceRub).HasColumnName("price_rub").HasPrecision(18, 2);
        builder.Property(x => x.MealCode).HasColumnName("meal_code").HasMaxLength(16).IsRequired();
        builder.Property(x => x.OperatorId).HasColumnName("operator_id");
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.OfferRef).HasColumnName("offer_ref").HasMaxLength(256).IsRequired();
        builder.Property(x => x.ReceivedAt).HasColumnName("received_at");
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        builder.HasIndex(x => new { x.DepartureCityId, x.WeekStart });
        builder.HasIndex(x => x.ExpiresAt);
        builder.HasOne<Hotel>().WithMany().HasForeignKey(x => x.HotelId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<DepartureCity>().WithMany().HasForeignKey(x => x.DepartureCityId);
        builder.HasOne<Operator>().WithMany().HasForeignKey(x => x.OperatorId);
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
    }
}

public sealed class ShowcaseDirectionConfiguration : IEntityTypeConfiguration<ShowcaseDirection>
{
    public void Configure(EntityTypeBuilder<ShowcaseDirection> builder)
    {
        builder.ToTable("showcase_directions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.CountryId).HasColumnName("country_id");
        builder.Property(x => x.DepartureCityId).HasColumnName("departure_city_id");
        builder.Property(x => x.ResortId).HasColumnName("resort_id");
        builder.Property(x => x.DepartureFrom).HasColumnName("departure_from");
        builder.Property(x => x.DepartureTo).HasColumnName("departure_to");
        builder.Property(x => x.Enabled).HasColumnName("enabled");
        builder.Property(x => x.ValidUntil).HasColumnName("valid_until");
        builder.Property(x => x.Position).HasColumnName("position");
        builder.Property(x => x.Origin).HasColumnName("origin").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Note).HasColumnName("note").HasMaxLength(300);
        builder.Property(x => x.CreatedBy).HasColumnName("created_by");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        builder.HasIndex(x => new { x.SourceId, x.CountryId, x.DepartureCityId, x.ResortId })
            .IsUnique()
            .AreNullsDistinct(false);
        builder.HasIndex(x => x.Position);
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryId);
        builder.HasOne<DepartureCity>().WithMany().HasForeignKey(x => x.DepartureCityId);
        builder.HasOne<Resort>().WithMany().HasForeignKey(x => x.ResortId);
    }
}

public sealed class ShowcaseDirectionDayConfiguration : IEntityTypeConfiguration<ShowcaseDirectionDay>
{
    public void Configure(EntityTypeBuilder<ShowcaseDirectionDay> builder)
    {
        builder.ToTable("showcase_direction_days");
        builder.HasKey(x => new { x.DirectionId, x.SourceId, x.Day });
        builder.Property(x => x.DirectionId).HasColumnName("direction_id");
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.Day).HasColumnName("day");
        builder.Property(x => x.RequestsUsed).HasColumnName("requests_used");
        builder.Property(x => x.Waiting).HasColumnName("waiting");
        builder.HasOne<ShowcaseDirection>().WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
    }
}

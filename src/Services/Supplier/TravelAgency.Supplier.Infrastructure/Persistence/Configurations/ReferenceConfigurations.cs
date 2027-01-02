using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence.Configurations;

public sealed class CountryConfiguration : IEntityTypeConfiguration<Country>
{
    public void Configure(EntityTypeBuilder<Country> builder)
    {
        builder.ToTable("countries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
    }
}

public sealed class ResortConfiguration : IEntityTypeConfiguration<Resort>
{
    public void Configure(EntityTypeBuilder<Resort> builder)
    {
        builder.ToTable("resorts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.CountryId).HasColumnName("country_id");
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.HasIndex(x => new { x.CountryId, x.Name }).IsUnique();
        builder.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryId);
    }
}

public sealed class DepartureCityConfiguration : IEntityTypeConfiguration<DepartureCity>
{
    public void Configure(EntityTypeBuilder<DepartureCity> builder)
    {
        builder.ToTable("departure_cities");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
    }
}

public sealed class OperatorConfiguration : IEntityTypeConfiguration<Operator>
{
    public void Configure(EntityTypeBuilder<Operator> builder)
    {
        builder.ToTable("operators");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.HasIndex(x => x.Name).IsUnique();
    }
}

public sealed class HotelConfiguration : IEntityTypeConfiguration<Hotel>
{
    public void Configure(EntityTypeBuilder<Hotel> builder)
    {
        builder.ToTable("hotels");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(256).IsRequired();
        builder.Property(x => x.NormalizedName).HasColumnName("normalized_name").HasMaxLength(256).IsRequired();
        builder.Property(x => x.CountryId).HasColumnName("country_id");
        builder.Property(x => x.ResortId).HasColumnName("resort_id");
        builder.Property(x => x.Stars).HasColumnName("stars");
        builder.Property(x => x.Latitude).HasColumnName("latitude");
        builder.Property(x => x.Longitude).HasColumnName("longitude");
        builder.HasIndex(x => x.NormalizedName).HasMethod("gin").HasOperators("gin_trgm_ops");
        builder.HasIndex(x => x.CountryId);
        builder.HasIndex(x => new { x.CountryId, x.Latitude, x.Longitude })
            .HasFilter("latitude IS NOT NULL AND longitude IS NOT NULL");
        builder.HasOne<Country>().WithMany().HasForeignKey(x => x.CountryId);
        builder.HasOne<Resort>().WithMany().HasForeignKey(x => x.ResortId);
    }
}

public sealed class SourceDictionaryMapConfiguration : IEntityTypeConfiguration<SourceDictionaryMap>
{
    public void Configure(EntityTypeBuilder<SourceDictionaryMap> builder)
    {
        builder.ToTable("source_dictionary_map");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(32).IsRequired();
        builder.Property(x => x.SourceCode).HasColumnName("source_code").HasMaxLength(64).IsRequired();
        builder.Property(x => x.SourceName).HasColumnName("source_name").HasMaxLength(256);
        builder.Property(x => x.TargetId).HasColumnName("target_id");
        builder.Property(x => x.State).HasColumnName("state").HasMaxLength(32).IsRequired();
        builder.HasIndex(x => new { x.SourceId, x.Kind, x.SourceCode }).IsUnique();
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
    }
}

public sealed class HotelMappingConfiguration : IEntityTypeConfiguration<HotelMapping>
{
    public void Configure(EntityTypeBuilder<HotelMapping> builder)
    {
        builder.ToTable("hotel_mappings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.SourceHotelCode).HasColumnName("source_hotel_code").HasMaxLength(64).IsRequired();
        builder.Property(x => x.HotelId).HasColumnName("hotel_id");
        builder.Property(x => x.CandidateHotelId).HasColumnName("candidate_hotel_id");
        builder.Property(x => x.Score).HasColumnName("score");
        builder.Property(x => x.State).HasColumnName("state").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Raw).HasColumnName("raw").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ReviewedBy).HasColumnName("reviewed_by");
        builder.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        builder.Property(x => x.Description).HasColumnName("description");
        builder.Property(x => x.DetailsLatitude).HasColumnName("details_latitude");
        builder.Property(x => x.DetailsLongitude).HasColumnName("details_longitude");
        builder.Property(x => x.RoomTypes).HasColumnName("room_types").HasColumnType("jsonb");
        builder.HasIndex(x => new { x.SourceId, x.SourceHotelCode }).IsUnique();
        builder.HasIndex(x => x.State);
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
        builder.HasOne<Hotel>().WithMany().HasForeignKey(x => x.HotelId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class HotelMappingPhotoConfiguration : IEntityTypeConfiguration<HotelMappingPhoto>
{
    public void Configure(EntityTypeBuilder<HotelMappingPhoto> builder)
    {
        builder.ToTable("hotel_mapping_photos");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.HotelMappingId).HasColumnName("hotel_mapping_id");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasMaxLength(2048).IsRequired();
        builder.Property(x => x.Position).HasColumnName("position");
        builder.Property(x => x.MediaFileId).HasColumnName("media_file_id");
        builder.HasIndex(x => new { x.HotelMappingId, x.Position }).IsUnique();
        builder.HasOne<HotelMapping>().WithMany().HasForeignKey(x => x.HotelMappingId).OnDelete(DeleteBehavior.Cascade);
    }
}

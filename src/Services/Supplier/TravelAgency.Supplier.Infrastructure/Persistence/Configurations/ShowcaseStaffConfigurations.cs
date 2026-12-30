using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence.Configurations;

public sealed class ShowcaseDirectionLogConfiguration : IEntityTypeConfiguration<ShowcaseDirectionLog>
{
    public void Configure(EntityTypeBuilder<ShowcaseDirectionLog> builder)
    {
        builder.ToTable("showcase_direction_log");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.DirectionId).HasColumnName("direction_id");
        builder.Property(x => x.At).HasColumnName("at");
        builder.Property(x => x.ActorId).HasColumnName("actor_id");
        builder.Property(x => x.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Action).HasColumnName("action").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Details).HasColumnName("details").HasColumnType("jsonb").IsRequired();
        builder.HasIndex(x => x.At);
        builder.HasIndex(x => x.DirectionId);
        builder.HasOne<ShowcaseDirection>().WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class ShowcaseDirectionSuggestionConfiguration : IEntityTypeConfiguration<ShowcaseDirectionSuggestion>
{
    public void Configure(EntityTypeBuilder<ShowcaseDirectionSuggestion> builder)
    {
        builder.ToTable("showcase_direction_suggestions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(16).IsRequired();
        builder.Property(x => x.DirectionId).HasColumnName("direction_id");
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.CountryId).HasColumnName("country_id");
        builder.Property(x => x.DepartureCityId).HasColumnName("departure_city_id");
        builder.Property(x => x.ResortId).HasColumnName("resort_id");
        builder.Property(x => x.DepartureFrom).HasColumnName("departure_from");
        builder.Property(x => x.DepartureTo).HasColumnName("departure_to");
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(x => x.EstimatedRequestsPerDay).HasColumnName("estimated_requests_per_day");
        builder.Property(x => x.State).HasColumnName("state").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Provider).HasColumnName("provider").HasMaxLength(64).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at");
        builder.Property(x => x.DecidedBy).HasColumnName("decided_by");
        builder.Property(x => x.DecidedAt).HasColumnName("decided_at");
        builder.HasIndex(x => x.State);
        builder.HasOne<ShowcaseDirection>().WithMany().HasForeignKey(x => x.DirectionId).OnDelete(DeleteBehavior.SetNull);
    }
}

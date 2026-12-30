using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Catalog.Domain.Entities;

namespace TravelAgency.Catalog.Infrastructure.Persistence.Configurations;

public class CatalogCleanupStateConfiguration : IEntityTypeConfiguration<CatalogCleanupState>
{
    public void Configure(EntityTypeBuilder<CatalogCleanupState> builder)
    {
        builder.ToTable("catalog_cleanup_state");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(s => s.ReportJson).HasColumnName("report_json").IsRequired();
        builder.Property(s => s.AbortReason).HasColumnName("abort_reason").HasMaxLength(1000);
        builder.Property(s => s.DeletedTourIdsJson).HasColumnName("deleted_tour_ids_json").IsRequired();
        builder.Property(s => s.UpdatedAt).HasColumnName("updated_at").IsRequired();
    }
}

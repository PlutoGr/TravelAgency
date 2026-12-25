using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Infrastructure.Persistence.Configurations;

public sealed class ManagerRightsGrantConfiguration : IEntityTypeConfiguration<ManagerRightsGrant>
{
    public void Configure(EntityTypeBuilder<ManagerRightsGrant> builder)
    {
        builder.ToTable("ManagerRights");
        builder.HasKey(row => row.UserId);
        builder.Property(row => row.UserId).ValueGeneratedNever();
        builder.Property(row => row.CodesJson)
            .IsRequired()
            .HasColumnType("text");
        builder.Property(row => row.ShowcaseGrant)
            .IsRequired();
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(row => row.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Infrastructure.Persistence.Configurations;

public sealed class ManagerTripPhotoConfiguration : IEntityTypeConfiguration<ManagerTripPhoto>
{
    public void Configure(EntityTypeBuilder<ManagerTripPhoto> builder)
    {
        builder.ToTable("ManagerTripPhotos");
        builder.HasKey(photo => photo.Id);
        builder.Property(photo => photo.Id).ValueGeneratedNever();
        builder.Property(photo => photo.UserId).IsRequired();
        builder.Property(photo => photo.MediaFileId).IsRequired();
        builder.Property(photo => photo.CreatedAt).IsRequired();
        builder.HasIndex(photo => new { photo.UserId, photo.CreatedAt });
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(photo => photo.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Identity.Domain.Entities;

namespace TravelAgency.Identity.Infrastructure.Persistence.Configurations;

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");

        builder.HasKey(u => u.Id);
        // Id ставит домен. ValueGeneratedOnAdd заставляет EF слать UPDATE вместо INSERT,
        // когда сидер записывает заранее известный Guid.
        builder.Property(u => u.Id).ValueGeneratedNever();

        builder.Property(u => u.Email)
            .IsRequired()
            .HasMaxLength(256);

        builder.HasIndex(u => u.Email)
            .IsUnique();

        builder.Property(u => u.PasswordHash)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(u => u.FirstName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(u => u.LastName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(u => u.Phone)
            .HasMaxLength(20);

        builder.Property(u => u.Position)
            .HasMaxLength(User.MaxPositionLength);

        builder.Property(u => u.About)
            .HasMaxLength(User.MaxAboutLength);

        builder.Property(u => u.TagsJson)
            .HasColumnType("text");

        builder.Property(u => u.Role)
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(u => u.CreatedAt)
            .IsRequired();

        builder.Property(u => u.BlockReason)
            .HasMaxLength(User.MaxBlockReasonLength);

        builder.Property(u => u.SessionVersion)
            .IsRequired()
            .HasDefaultValue(0L)
            .IsConcurrencyToken();

        builder.Property(u => u.PendingReturnOperationId);
        builder.Property(u => u.PendingReturnedCount).IsRequired().HasDefaultValue(0);
        builder.Property(u => u.PendingReturnCountedOperationId);
    }
}

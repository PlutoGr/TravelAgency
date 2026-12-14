using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Infrastructure.Persistence.Configurations;

public class PresenceEntityConfiguration : IEntityTypeConfiguration<ChatPresence>
{
    public void Configure(EntityTypeBuilder<ChatPresence> builder)
    {
        builder.ToTable("chat_presence");

        builder.HasKey(e => e.UserId);

        builder.Property(e => e.UserId)
            .HasColumnName("user_id")
            .ValueGeneratedNever();

        builder.Property(e => e.LastSeenAt)
            .HasColumnName("last_seen_at")
            .IsRequired();

        builder.Property(e => e.IsStaff)
            .HasColumnName("is_staff")
            .HasDefaultValue(false)
            .IsRequired();
    }
}

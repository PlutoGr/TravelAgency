using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Infrastructure.Persistence.Configurations;

public class ConversationEntityConfiguration : IEntityTypeConfiguration<ChatConversation>
{
    public void Configure(EntityTypeBuilder<ChatConversation> builder)
    {
        builder.ToTable("chat_conversations");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(e => e.ClientId)
            .HasColumnName("client_id")
            .IsRequired();

        builder.HasIndex(e => e.ClientId)
            .IsUnique()
            .HasDatabaseName("ux_chat_conversations_client_id");

        builder.Property(e => e.ClientName)
            .HasColumnName("client_name")
            .HasMaxLength(ChatConversation.MaxClientNameLength)
            .IsRequired();

        builder.HasIndex(e => e.ClientName)
            .HasDatabaseName("ix_chat_conversations_client_name_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");

        builder.Property(e => e.LastSeq)
            .HasColumnName("last_seq")
            .IsRequired()
            .HasDefaultValue(0L);

        builder.Property(e => e.LastMessageAt)
            .HasColumnName("last_message_at");

        builder.Property(e => e.ClientReadSeq)
            .HasColumnName("client_read_seq")
            .IsRequired()
            .HasDefaultValue(0L);

        builder.Property(e => e.ClientReadAt)
            .HasColumnName("client_read_at");

        builder.Property(e => e.ClientReadBy)
            .HasColumnName("client_read_by");

        builder.Property(e => e.AgencyReadSeq)
            .HasColumnName("agency_read_seq")
            .IsRequired()
            .HasDefaultValue(0L);

        builder.Property(e => e.AgencyReadAt)
            .HasColumnName("agency_read_at");

        builder.Property(e => e.AgencyReadBy)
            .HasColumnName("agency_read_by");
    }
}

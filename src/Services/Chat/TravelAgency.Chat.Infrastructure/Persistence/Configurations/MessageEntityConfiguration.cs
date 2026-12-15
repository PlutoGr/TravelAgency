using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.ValueObjects;

namespace TravelAgency.Chat.Infrastructure.Persistence.Configurations;

public class MessageEntityConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public const string SearchDocumentProperty = "SearchDocument";
    private static readonly JsonSerializerOptions AttachmentJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("chat_messages");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .HasColumnName("id");

        builder.Property(e => e.ConversationId)
            .HasColumnName("conversation_id")
            .IsRequired();

        builder.HasOne<ChatConversation>()
            .WithMany()
            .HasForeignKey(e => e.ConversationId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_chat_messages_conversation_id");

        builder.Property(e => e.Seq)
            .HasColumnName("seq")
            .IsRequired();

        builder.HasIndex(e => new { e.ConversationId, e.Seq })
            .IsUnique()
            .HasDatabaseName("ux_chat_messages_conversation_seq");

        builder.Property(e => e.BookingId)
            .HasColumnName("booking_id");

        builder.HasIndex(e => e.BookingId)
            .HasDatabaseName("ix_chat_messages_booking_id");

        builder.Property(e => e.ClientMessageId)
            .HasColumnName("client_message_id")
            .HasMaxLength(ChatMessage.MaxClientMessageIdLength);

        builder.HasIndex(e => new { e.ConversationId, e.SenderId, e.ClientMessageId })
            .IsUnique()
            .HasFilter("client_message_id IS NOT NULL")
            .HasDatabaseName("ux_chat_messages_client_message");

        builder.Property(e => e.SenderId)
            .HasColumnName("sender_id")
            .HasMaxLength(ChatMessage.MaxSenderIdLength)
            .IsRequired();

        builder.Property(e => e.SenderName)
            .HasColumnName("sender_name")
            .HasMaxLength(ChatMessage.MaxSenderNameLength)
            .IsRequired();

        builder.Property(e => e.SenderRole)
            .HasColumnName("sender_role")
            .HasConversion<int>()
            .IsRequired();

        builder.Property(e => e.Text)
            .HasColumnName("text")
            .IsRequired();

        // Текст и имена файлов (jsonb, поле fileName) разделены переводом строки:
        // подстрока не склеивает конец текста и начало имени.
        builder.Property<string>(SearchDocumentProperty)
            .HasColumnName("search_document")
            .HasComputedColumnSql("chat_message_search_document(text, attachments)", stored: true);

        builder.HasIndex(SearchDocumentProperty)
            .HasDatabaseName("ix_chat_messages_search_document_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");

        builder.HasIndex(e => e.Text)
            .HasDatabaseName("ix_chat_messages_human_text_trgm")
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops")
            .HasFilter($"kind = {(int)MessageKind.Human}");

        builder.Property(e => e.Attachments)
            .HasColumnName("attachments")
            .HasColumnType("jsonb")
            .HasConversion(
                v => v == null ? null : JsonSerializer.Serialize(v, AttachmentJson),
                v => string.IsNullOrEmpty(v)
                    ? null
                    : (IReadOnlyList<ChatAttachment>?)JsonSerializer.Deserialize<List<ChatAttachment>>(v, AttachmentJson));

        builder.Property(e => e.Kind)
            .HasColumnName("kind")
            .HasConversion<int>()
            .HasDefaultValue(MessageKind.Human)
            .IsRequired();

        builder.Property(e => e.EventKey)
            .HasColumnName("event_key")
            .HasMaxLength(ChatMessage.MaxEventKeyLength);

        builder.Property(e => e.EventType)
            .HasColumnName("event_type")
            .HasMaxLength(ChatMessage.MaxEventTypeLength);

        builder.Property(e => e.EventData)
            .HasColumnName("event_data")
            .HasColumnType("jsonb");

        builder.HasIndex(e => e.EventKey)
            .IsUnique()
            .HasFilter("event_key IS NOT NULL")
            .HasDatabaseName("ux_chat_messages_event_key");

        builder.Property(e => e.Channel)
            .HasColumnName("channel")
            .HasConversion<int>()
            .HasDefaultValue(MessageChannel.Site)
            .IsRequired();

        builder.Property(e => e.ExternalMessageId)
            .HasColumnName("external_message_id")
            .HasMaxLength(ChatMessage.MaxExternalMessageIdLength);

        builder.Property(e => e.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();
    }
}

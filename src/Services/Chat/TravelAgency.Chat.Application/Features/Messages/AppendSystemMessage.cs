using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.Mapping;
using TravelAgency.Chat.Application.Realtime;
using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Chat.Domain.Interfaces;
using TravelAgency.Chat.Domain.Models;

namespace TravelAgency.Chat.Application.Features.Messages;

public sealed record AppendSystemMessageCommand(
    string ClientId,
    string EventKey,
    string EventType,
    string BookingId,
    string DataJson,
    string OccurredAt);

public sealed record AppendSystemMessageResult(Guid MessageId, long Seq, bool Created);

public sealed class InvalidSystemMessageException(string message) : Exception(message);

public sealed class AppendSystemMessageService(
    IChatMessageRepository messages,
    IChatConversationRepository conversations,
    ConversationSupport support,
    IChatEventPublisher events,
    ILogger<AppendSystemMessageService> logger)
{
    public const int MaxDataJsonBytes = 4096;
    public const string BookingCreatedType = "BookingCreated";

    private static readonly HashSet<string> KnownTypes = new(StringComparer.Ordinal) { BookingCreatedType };

    public async Task<AppendSystemMessageResult> AppendAsync(
        AppendSystemMessageCommand command,
        CancellationToken cancellationToken)
    {
        var clientId = RequireClient(command.ClientId);
        var eventKey = RequireKey(command.EventKey);
        var eventType = RequireType(command.EventType);
        var bookingId = RequireBooking(command.BookingId);
        var dataJson = RequireData(command.DataJson);
        var occurredAt = RequireUtc(command.OccurredAt);

        var existing = await conversations.FindByClientIdAsync(clientId, cancellationToken);
        var clientName = existing is not null && !string.IsNullOrEmpty(existing.ClientName)
            ? existing.ClientName
            : await support.LookupClientNameAsync(clientId, cancellationToken);

        var stored = await messages.AppendTrackedAsync(
            new AppendChatMessage(
                clientId,
                clientName,
                ChatMessage.SystemSenderId,
                ChatMessage.SystemSenderName,
                SenderRole.System,
                FallbackText(dataJson),
                bookingId,
                Kind: MessageKind.System,
                EventKey: eventKey,
                OccurredAt: occurredAt,
                EventType: eventType,
                EventDataJson: dataJson),
            cancellationToken);

        if (stored.Created)
        {
            await ChatEventDispatch.AfterMessageAsync(
                events,
                logger,
                conversationCreated: stored.Message.Seq == 1,
                stored.Message.ConversationId,
                clientId,
                stored.Message.ToConversationDto(),
                cancellationToken);
        }

        return new AppendSystemMessageResult(stored.Message.Id, stored.Message.Seq, stored.Created);
    }

    private static Guid RequireClient(string? clientId)
    {
        if (!Guid.TryParse(clientId, out var id) || id == Guid.Empty)
            throw new InvalidSystemMessageException("client_id пустой или не распознан.");

        return id;
    }

    private static string RequireKey(string? eventKey)
    {
        if (string.IsNullOrWhiteSpace(eventKey))
            throw new InvalidSystemMessageException("event_key пустой.");

        var trimmed = eventKey.Trim();
        if (trimmed.Length > ChatMessage.MaxEventKeyLength)
            throw new InvalidSystemMessageException("event_key длиннее 200 символов.");

        return trimmed;
    }

    private static string RequireType(string? eventType)
    {
        if (string.IsNullOrWhiteSpace(eventType) || !KnownTypes.Contains(eventType.Trim()))
            throw new InvalidSystemMessageException("Неизвестный тип события.");

        return eventType.Trim();
    }

    private static Guid RequireBooking(string? bookingId)
    {
        if (!Guid.TryParse(bookingId, out var id) || id == Guid.Empty)
            throw new InvalidSystemMessageException("booking_id пустой или не распознан.");

        return id;
    }

    private static string RequireData(string? dataJson)
    {
        if (string.IsNullOrWhiteSpace(dataJson))
            throw new InvalidSystemMessageException("data_json не объект.");

        if (Encoding.UTF8.GetByteCount(dataJson) > MaxDataJsonBytes)
            throw new InvalidSystemMessageException("data_json больше 4 КБ.");

        try
        {
            using var document = JsonDocument.Parse(dataJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidSystemMessageException("data_json не объект.");
        }
        catch (JsonException)
        {
            throw new InvalidSystemMessageException("data_json не объект.");
        }

        return dataJson;
    }

    private static DateTime RequireUtc(string? occurredAt)
    {
        if (!DateTimeOffset.TryParse(
                occurredAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
            throw new InvalidSystemMessageException("occurred_at не распознано.");

        return parsed.UtcDateTime;
    }

    private static string FallbackText(string dataJson)
    {
        using var document = JsonDocument.Parse(dataJson);
        if (document.RootElement.TryGetProperty("tourTitle", out var title)
            && title.ValueKind == JsonValueKind.String)
        {
            var value = title.GetString()?.Trim();
            if (!string.IsNullOrEmpty(value))
                return $"Создана заявка: {value}";
        }

        return "Создана заявка";
    }
}

using TravelAgency.Booking.Application.Abstractions;
using TravelAgency.Booking.Application.Features.Bookings;
using TravelAgency.Booking.Domain.Interfaces;

namespace TravelAgency.Booking.Application.Outbox;

public sealed class BookingOutboxSettings
{
    public int BatchSize { get; init; } = 20;
    public int PollIntervalSeconds { get; init; } = 5;
}

public sealed class BookingOutboxDispatcher(
    IOutboxMessageRepository outbox,
    IUnitOfWork unitOfWork,
    IChatSystemMessageClient chat,
    TimeProvider clock,
    BookingOutboxSettings settings)
{
    public async Task DispatchOnceAsync(CancellationToken cancellationToken = default)
    {
        var now = UtcNow();
        var batchSize = settings.BatchSize < 1 ? 20 : settings.BatchSize;
        var batch = await outbox.GetPendingByTypesAsync(DeliveredOutboxEvents.Types, batchSize, cancellationToken);

        foreach (var message in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (message.NextAttemptAt is DateTime due && due > now)
                return;

            try
            {
                var body = BookingCreatedPayload.Read(message.Payload);
                var ack = await chat.AppendAsync(new SystemMessageRequest(
                    body.ClientId,
                    BookingCreatedPayload.EventKey(body.BookingId),
                    DeliveredOutboxEvents.BookingCreatedPayloadEvent,
                    body.BookingId,
                    BookingCreatedPayload.DataJson(body),
                    body.CreatedAt), cancellationToken);
                _ = ack;
                message.Complete(now);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (ChatDeliveryException exception) when (exception.Transient)
            {
                message.Defer(now, OutboxRetry.DelayForAttempt(message.AttemptCount + 1));
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (ChatDeliveryException exception)
            {
                message.Fail(now, exception.Message);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (InvalidOutboxPayloadException exception)
            {
                message.Fail(now, exception.Message);
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }
        }
    }

    private DateTime UtcNow()
    {
        var utc = clock.GetUtcNow().UtcDateTime;
        return utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
    }
}

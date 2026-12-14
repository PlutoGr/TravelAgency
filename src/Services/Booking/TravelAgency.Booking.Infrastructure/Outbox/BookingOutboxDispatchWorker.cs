using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Booking.Application.Outbox;

namespace TravelAgency.Booking.Infrastructure.Outbox;

public sealed class BookingOutboxDispatchWorker(
    IServiceScopeFactory scopes,
    BookingOutboxSettings settings,
    ILogger<BookingOutboxDispatchWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seconds = settings.PollIntervalSeconds < 1 ? 5 : settings.PollIntervalSeconds;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Не удалось выполнить проход отправителя событий заявки");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                    break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task DispatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<BookingOutboxDispatcher>();
        await dispatcher.DispatchOnceAsync(cancellationToken);
    }
}

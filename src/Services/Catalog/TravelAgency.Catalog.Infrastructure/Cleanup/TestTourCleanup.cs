using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TravelAgency.Catalog.Application.Abstractions;
using TravelAgency.Catalog.Domain.Entities;
using TravelAgency.Catalog.Infrastructure.Persistence;

namespace TravelAgency.Catalog.Infrastructure.Cleanup;

public sealed class TestTourCleanup(
    CatalogDbContext db,
    IBookingCleanupClient booking,
    IHostEnvironment environment,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<TestTourCleanup> logger)
{
    public const string SettingKey = "Cleanup:DeleteTestTours";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsEnabled =>
        environment.IsStaging()
        && configuration.GetValue<bool>(SettingKey);

    public async Task<CleanupReport> GetReportAsync(CancellationToken cancellationToken)
    {
        var state = await db.CatalogCleanupStates.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == CatalogCleanupState.SingletonId, cancellationToken);
        if (state is null)
            return CleanupReport.Empty();

        return JsonSerializer.Deserialize<CleanupReport>(state.ReportJson, Json) ?? CleanupReport.Empty();
    }

    public async Task<CleanupReport> RunAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsStaging())
        {
            logger.LogInformation(
                "Очистка тестовых туров не запускается: окружение {Environment}",
                environment.EnvironmentName);
            return CleanupReport.Skipped($"окружение {environment.EnvironmentName}");
        }

        if (!configuration.GetValue<bool>(SettingKey))
        {
            logger.LogInformation("Очистка тестовых туров выключена настройкой {Setting}", SettingKey);
            return CleanupReport.Skipped("настройка выключена");
        }

        var state = await LoadStateAsync(cancellationToken);
        if (state.Status == CatalogCleanupState.StatusCompleted)
        {
            logger.LogInformation("Очистка тестовых туров уже выполнена, повтор не удаляет туры");
            return await GetReportAsync(cancellationToken);
        }

        if (state.Status == CatalogCleanupState.StatusToursDeleted)
            return await FinishBookingStepAsync(state, cancellationToken);

        var tours = await db.Tours.AsNoTracking()
            .OrderBy(tour => tour.Title)
            .ThenBy(tour => tour.Id)
            .Select(tour => new CleanupTourItem(tour.Id, tour.Title))
            .ToListAsync(cancellationToken);
        var tourIds = tours.Select(tour => tour.Id).ToArray();

        int bookingCount;
        int favoriteCount;
        try
        {
            (bookingCount, favoriteCount) = await booking.CountLinksAsync(tourIds, cancellationToken);
        }
        catch (Exception ex)
        {
            return await AbortAsync(state, tours, 0, 0, "Booking недоступен при подсчёте связей", ex, cancellationToken);
        }

        var dryRun = new CleanupReport(
            "dry_run",
            tours,
            bookingCount,
            favoriteCount,
            null,
            clock.GetUtcNow().UtcDateTime);
        var dryRunJson = JsonSerializer.Serialize(dryRun, Json);
        state.SaveDryRun(dryRunJson, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "Пробный прогон очистки тестовых туров: туров {TourCount}, заявок {BookingCount}, избранного {FavoriteCount}. Список: {Tours}",
            tours.Count,
            bookingCount,
            favoriteCount,
            dryRunJson);

        try
        {
            var check = await booking.CheckSnapshotsAsync(tourIds, cancellationToken);
            if (!check.Complete)
            {
                return await AbortAsync(
                    state,
                    tours,
                    bookingCount,
                    favoriteCount,
                    string.IsNullOrWhiteSpace(check.Reason) ? "проверка снимков неполная" : check.Reason,
                    null,
                    cancellationToken);
            }
        }
        catch (Exception ex)
        {
            return await AbortAsync(state, tours, bookingCount, favoriteCount, "Booking недоступен при проверке снимков", ex, cancellationToken);
        }

        // Повторная проверка: заявка, созданная во время очистки, тоже должна иметь снимок.
        try
        {
            var checkAgain = await booking.CheckSnapshotsAsync(tourIds, cancellationToken);
            if (!checkAgain.Complete)
            {
                return await AbortAsync(
                    state,
                    tours,
                    bookingCount,
                    favoriteCount,
                    string.IsNullOrWhiteSpace(checkAgain.Reason) ? "проверка снимков неполная" : checkAgain.Reason,
                    null,
                    cancellationToken);
            }
        }
        catch (Exception ex)
        {
            return await AbortAsync(state, tours, bookingCount, favoriteCount, "Booking недоступен при повторной проверке снимков", ex, cancellationToken);
        }

        var currentIds = await db.Tours.AsNoTracking()
            .Select(tour => tour.Id)
            .ToListAsync(cancellationToken);
        if (currentIds.Count != tourIds.Length
            || currentIds.Except(tourIds).Any()
            || tourIds.Except(currentIds).Any())
        {
            return await AbortAsync(
                state,
                tours,
                bookingCount,
                favoriteCount,
                "список туров изменился до удаления",
                null,
                cancellationToken);
        }

        try
        {
            var checkBeforeDelete = await booking.CheckSnapshotsAsync(tourIds, cancellationToken);
            if (!checkBeforeDelete.Complete)
            {
                return await AbortAsync(
                    state,
                    tours,
                    bookingCount,
                    favoriteCount,
                    string.IsNullOrWhiteSpace(checkBeforeDelete.Reason) ? "проверка снимков неполная" : checkBeforeDelete.Reason,
                    null,
                    cancellationToken);
            }
        }
        catch (Exception ex)
        {
            return await AbortAsync(state, tours, bookingCount, favoriteCount, "Booking недоступен перед удалением", ex, cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var toDelete = await db.Tours.Where(tour => tourIds.Contains(tour.Id)).ToListAsync(cancellationToken);
        db.Tours.RemoveRange(toDelete);
        var deletedJson = JsonSerializer.Serialize(tourIds, Json);
        var afterDelete = dryRun with { Status = CatalogCleanupState.StatusToursDeleted };
        state.MarkToursDeleted(deletedJson, JsonSerializer.Serialize(afterDelete, Json), clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Тестовые туры каталога удалены: {Count}", tourIds.Length);

        return await FinishBookingStepAsync(state, cancellationToken);
    }

    private async Task<CleanupReport> FinishBookingStepAsync(
        CatalogCleanupState state,
        CancellationToken cancellationToken)
    {
        var tourIds = JsonSerializer.Deserialize<Guid[]>(state.DeletedTourIdsJson, Json) ?? [];
        try
        {
            await booking.CompleteAsync(tourIds, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Туры удалены, шаг Booking не завершён: избранное и пометка заявок будут повторены");
            var pending = (await GetReportAsync(cancellationToken)) with
            {
                Status = CatalogCleanupState.StatusToursDeleted,
                Reason = "шаг Booking не завершён"
            };
            state.MarkToursDeleted(state.DeletedTourIdsJson, JsonSerializer.Serialize(pending, Json), clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(cancellationToken);
            return pending;
        }

        var done = (JsonSerializer.Deserialize<CleanupReport>(state.ReportJson, Json) ?? CleanupReport.Empty())
            with { Status = CatalogCleanupState.StatusCompleted, Reason = null };
        state.MarkCompleted(JsonSerializer.Serialize(done, Json), clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Очистка тестовых туров завершена");
        return done;
    }

    private async Task<CleanupReport> AbortAsync(
        CatalogCleanupState state,
        IReadOnlyList<CleanupTourItem> tours,
        int bookingCount,
        int favoriteCount,
        string reason,
        Exception? exception,
        CancellationToken cancellationToken)
    {
        if (exception is null)
            logger.LogWarning("Очистка тестовых туров остановлена: {Reason}", reason);
        else
            logger.LogWarning(exception, "Очистка тестовых туров остановлена: {Reason}", reason);

        var report = new CleanupReport(
            CatalogCleanupState.StatusAborted,
            tours,
            bookingCount,
            favoriteCount,
            reason,
            clock.GetUtcNow().UtcDateTime);
        state.Abort(reason, JsonSerializer.Serialize(report, Json), clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        return report;
    }

    private async Task<CatalogCleanupState> LoadStateAsync(CancellationToken cancellationToken)
    {
        var state = await db.CatalogCleanupStates
            .FirstOrDefaultAsync(row => row.Id == CatalogCleanupState.SingletonId, cancellationToken);
        if (state is not null)
            return state;

        state = CatalogCleanupState.Create(clock.GetUtcNow().UtcDateTime);
        db.CatalogCleanupStates.Add(state);
        await db.SaveChangesAsync(cancellationToken);
        return state;
    }
}

public sealed record CleanupTourItem(Guid Id, string Title);

public sealed record CleanupReport(
    string Status,
    IReadOnlyList<CleanupTourItem> Tours,
    int BookingCount,
    int FavoriteCount,
    string? Reason,
    DateTime RecordedAt)
{
    public static CleanupReport Empty() => new("idle", [], 0, 0, null, DateTime.UnixEpoch);

    public static CleanupReport Skipped(string reason) =>
        new("skipped", [], 0, 0, reason, DateTime.UnixEpoch);
}

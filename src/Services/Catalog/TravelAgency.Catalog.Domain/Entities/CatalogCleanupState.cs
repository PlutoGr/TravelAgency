namespace TravelAgency.Catalog.Domain.Entities;

/// <summary>
/// Состояние разовой очистки тестовых туров. Одна строка на сервис.
/// </summary>
public class CatalogCleanupState
{
    public const int SingletonId = 1;
    public const string StatusIdle = "idle";
    public const string StatusDryRun = "dry_run";
    public const string StatusToursDeleted = "tours_deleted";
    public const string StatusCompleted = "completed";
    public const string StatusAborted = "aborted";

    public int Id { get; private set; } = SingletonId;
    public string Status { get; private set; } = StatusIdle;
    public string ReportJson { get; private set; } = "{}";
    public string? AbortReason { get; private set; }
    public string DeletedTourIdsJson { get; private set; } = "[]";
    public DateTime UpdatedAt { get; private set; }

    private CatalogCleanupState() { }

    public static CatalogCleanupState Create(DateTime utcNow) =>
        new()
        {
            Id = SingletonId,
            Status = StatusIdle,
            ReportJson = "{}",
            DeletedTourIdsJson = "[]",
            UpdatedAt = utcNow
        };

    public void SaveDryRun(string reportJson, DateTime utcNow)
    {
        ReportJson = reportJson;
        AbortReason = null;
        Status = StatusDryRun;
        UpdatedAt = utcNow;
    }

    public void Abort(string reason, string reportJson, DateTime utcNow)
    {
        AbortReason = reason;
        ReportJson = reportJson;
        Status = StatusAborted;
        UpdatedAt = utcNow;
    }

    public void MarkToursDeleted(string tourIdsJson, string reportJson, DateTime utcNow)
    {
        DeletedTourIdsJson = tourIdsJson;
        ReportJson = reportJson;
        AbortReason = null;
        Status = StatusToursDeleted;
        UpdatedAt = utcNow;
    }

    public void MarkCompleted(string reportJson, DateTime utcNow)
    {
        ReportJson = reportJson;
        AbortReason = null;
        Status = StatusCompleted;
        UpdatedAt = utcNow;
    }
}

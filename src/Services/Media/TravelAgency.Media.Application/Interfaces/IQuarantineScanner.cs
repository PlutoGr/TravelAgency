namespace TravelAgency.Media.Application.Interfaces;

public interface IQuarantineScanner
{
    /// <summary>Один проход: забирает созревшие файлы и проверяет каждый не больше одного раза.</summary>
    Task ScanPendingAsync(CancellationToken ct);
}

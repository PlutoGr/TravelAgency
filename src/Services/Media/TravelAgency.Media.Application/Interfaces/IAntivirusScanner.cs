namespace TravelAgency.Media.Application.Interfaces;

public enum AntivirusVerdict
{
    Clean,
    Infected,
    Unavailable
}

public readonly record struct AntivirusScanResult(AntivirusVerdict Verdict, string? Signature);

/// <summary>Проверка потока через clamd. В тестах подменяется.</summary>
public interface IAntivirusScanner
{
    Task<AntivirusScanResult> ScanAsync(Stream content, CancellationToken ct);
}

namespace TravelAgency.Media.Application.Settings;

public sealed class ClamAvSettings
{
    public string Host { get; init; } = "";

    public int Port { get; init; } = 3310;

    public TimeSpan ScanTimeout { get; init; } = TimeSpan.FromMinutes(2);
}

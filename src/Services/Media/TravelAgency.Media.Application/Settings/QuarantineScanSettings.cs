namespace TravelAgency.Media.Application.Settings;

public sealed class QuarantineScanSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Пауза перед повтором, если антивирус недоступен или ответил ошибкой.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    public int BatchSize { get; init; } = 4;

    /// <summary>Ширина пересобранной миниатюры ленты, в пикселях.</summary>
    public int PreviewWidth { get; init; } = 200;

    /// <summary>
    /// Выше этого числа пикселей миниатюра не строится. Ровно предел ещё можно декодировать.
    /// </summary>
    public const long DefaultMaxCanvasPixels = 40_000_000;

    public long MaxCanvasPixels { get; init; } = DefaultMaxCanvasPixels;
}

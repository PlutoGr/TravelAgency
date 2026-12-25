namespace TravelAgency.Media.Application.Settings;

public sealed class UnsentChatAttachmentCleanupSettings
{
    public bool Enabled { get; init; } = true;

    /// <summary>Срок хранения неотправленного вложения чата с момента загрузки.</summary>
    public TimeSpan Ttl { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Пауза между проходами уборки.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromHours(1);

    public int BatchSize { get; init; } = 32;
}

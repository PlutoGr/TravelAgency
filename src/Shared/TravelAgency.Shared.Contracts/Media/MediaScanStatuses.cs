namespace TravelAgency.Shared.Contracts.Media;

/// <summary>
/// Статус проверки вложения чата в API и в <c>media.proto</c>.
/// Пустое значение — файл другого назначения, проверка к нему не относится.
/// </summary>
public static class MediaScanStatuses
{
    /// <summary>Проверяется.</summary>
    public const string Pending = "pending";

    /// <summary>Проверен.</summary>
    public const string Clean = "clean";

    /// <summary>Заблокирован.</summary>
    public const string Blocked = "blocked";

    /// <summary>Файл удалён или недоступен. Не путать с пустым статусом при отказе Media.</summary>
    public const string Unavailable = "unavailable";

    public static bool IsPending(string? status) =>
        string.Equals(status, Pending, StringComparison.Ordinal);

    public static bool IsClean(string? status) =>
        string.Equals(status, Clean, StringComparison.Ordinal);

    public static bool IsBlocked(string? status) =>
        string.Equals(status, Blocked, StringComparison.Ordinal);

    public static bool IsUnavailable(string? status) =>
        string.Equals(status, Unavailable, StringComparison.Ordinal);
}

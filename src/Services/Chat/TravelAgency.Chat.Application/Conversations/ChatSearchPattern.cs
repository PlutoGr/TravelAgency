namespace TravelAgency.Chat.Application.Conversations;

/// <summary>
/// Подготовка подстроки для ILIKE: обрезка пробелов и экранирование % _ \.
/// Шаблон уходит в запрос параметром, в текст SQL не подставляется.
/// </summary>
public static class ChatSearchPattern
{
    public const int MaxLength = 100;
    public const int MaxHits = 500;
    public const string EscapeCharacter = "\\";

    /// <summary>Текст предиката: {0} — параметр, не значение запроса.</summary>
    public const string Predicate = "ILIKE {0} ESCAPE '\\'";

    public static string? Trim(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

    public static bool IsAcceptableListQuery(string? raw)
    {
        var trimmed = Trim(raw);
        return trimmed is null || trimmed.Length <= MaxLength;
    }

    public static bool IsAcceptableConversationQuery(string? raw)
    {
        var trimmed = Trim(raw);
        return trimmed is not null && trimmed.Length <= MaxLength;
    }

    /// <summary>
    /// Обратная косая экранируется первой, иначе экранирование % и _ экранируется повторно.
    /// </summary>
    public static string ToLikePattern(string trimmed)
    {
        var escaped = trimmed
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        return "%" + escaped + "%";
    }

    public static ChatSearchBinding Prepare(string? raw)
    {
        var trimmed = Trim(raw);
        return new ChatSearchBinding(Predicate, trimmed is null ? null : ToLikePattern(trimmed));
    }
}

/// <summary>Предикат и отдельное значение параметра. В Sql нет текста запроса.</summary>
public readonly record struct ChatSearchBinding(string Sql, string? Parameter);

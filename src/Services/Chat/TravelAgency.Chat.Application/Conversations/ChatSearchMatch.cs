using TravelAgency.Chat.Domain.Entities;
using TravelAgency.Chat.Domain.Enums;
using TravelAgency.Shared.Contracts.Media;

namespace TravelAgency.Chat.Application.Conversations;

/// <summary>
/// Совпадение после SQL: текст человека или имя файла, которое не помечено заблокированным.
/// При недоступном Media статусов нет, и сохранённое имя засчитывается.
/// </summary>
internal static class ChatSearchMatch
{
    public static bool Counts(
        ChatMessage message,
        string needle,
        IReadOnlyDictionary<Guid, string?>? scans)
    {
        if (message.Kind != MessageKind.Human)
            return false;

        if (Contains(message.Text, needle))
            return true;

        if (message.Attachments is not { Count: > 0 })
            return false;

        foreach (var attachment in message.Attachments)
        {
            if (!Contains(attachment.FileName, needle))
                continue;

            if (IsBlocked(attachment.MediaId, scans))
                continue;

            return true;
        }

        return false;
    }

    private static bool IsBlocked(Guid mediaId, IReadOnlyDictionary<Guid, string?>? scans)
    {
        if (scans is null)
            return false;

        return scans.TryGetValue(mediaId, out var scan) && MediaScanStatuses.IsBlocked(scan);
    }

    private static bool Contains(string? haystack, string needle) =>
        !string.IsNullOrEmpty(haystack)
        && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
}

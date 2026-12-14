using System.Buffers.Binary;

namespace TravelAgency.Chat.Application.Conversations;

/// <summary>Непрозрачный курсор списка: время последнего сообщения и идентификатор чата.</summary>
internal static class ConversationCursorCodec
{
    public static string? Encode(DateTime? lastMessageAtUtc, Guid id, bool hasMore)
    {
        if (!hasMore || lastMessageAtUtc is not DateTime at)
            return null;

        Span<byte> bytes = stackalloc byte[24];
        BinaryPrimitives.WriteInt64BigEndian(bytes, at.Ticks);
        if (!id.TryWriteBytes(bytes[8..]))
            return null;

        return ToBase64Url(bytes);
    }

    public static bool TryDecode(string? cursor, out DateTime lastMessageAtUtc, out Guid id)
    {
        lastMessageAtUtc = default;
        id = default;
        if (string.IsNullOrWhiteSpace(cursor))
            return true;

        byte[] bytes;
        try
        {
            bytes = FromBase64Url(cursor.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        if (bytes.Length != 24)
            return false;

        var ticks = BinaryPrimitives.ReadInt64BigEndian(bytes);
        if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
            return false;

        lastMessageAtUtc = new DateTime(ticks, DateTimeKind.Utc);
        id = new Guid(bytes.AsSpan(8));
        return id != Guid.Empty;
    }

    private static string ToBase64Url(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        var remainder = padded.Length % 4;
        if (remainder == 1)
            throw new FormatException();

        if (remainder > 0)
            padded = padded.PadRight(padded.Length + (4 - remainder), '=');

        return Convert.FromBase64String(padded);
    }
}

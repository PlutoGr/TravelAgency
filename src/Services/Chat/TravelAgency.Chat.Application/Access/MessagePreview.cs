namespace TravelAgency.Chat.Application.Access;

internal static class MessagePreview
{
    public const int MaxLength = 200;

    public static string From(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return text.Length <= MaxLength ? text : text[..MaxLength];
    }
}

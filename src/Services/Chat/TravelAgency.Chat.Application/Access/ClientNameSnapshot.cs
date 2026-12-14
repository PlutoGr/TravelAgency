using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Application.Access;

internal static class ClientNameSnapshot
{
    public static string FromSender(string? displayName) => Clamp(displayName);

    public static string FromIdentity(IdentityUserLookup? lookup) =>
        lookup is { Status: IdentityLookupStatus.Found } ? Clamp(lookup.DisplayName) : string.Empty;

    public static string Clamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var trimmed = value.Trim();
        return trimmed.Length <= ChatConversation.MaxClientNameLength
            ? trimmed
            : trimmed[..ChatConversation.MaxClientNameLength];
    }
}

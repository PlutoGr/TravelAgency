using System.Text.Json;

namespace TravelAgency.Shared.Contracts.Authorization;

/// <summary>
/// Коды девяти прав менеджера и готовые наборы.
/// Подпись на экране в токен не входит.
/// </summary>
public static class ManagerRights
{
    public const string ClaimType = "rights";

    public const string OthersClients = "others-clients";
    public const string ForeignPhones = "foreign-phones";
    public const string TakeQueue = "take-queue";
    public const string ManageForeignBookings = "manage-foreign-bookings";
    public const string Showcase = "showcase";
    public const string ModerateReviews = "moderate-reviews";
    public const string ManageManagerRights = "manage-manager-rights";
    public const string ManageStaff = "manage-staff";
    public const string SiteSettings = "site-settings";

    public static readonly IReadOnlyList<string> All =
    [
        OthersClients,
        ForeignPhones,
        TakeQueue,
        ManageForeignBookings,
        Showcase,
        ModerateReviews,
        ManageManagerRights,
        ManageStaff,
        SiteSettings
    ];

    /// <summary>Набор «Менеджер»: ни одного включённого права.</summary>
    public static readonly IReadOnlyList<string> Manager = [];

    /// <summary>Набор «Главный менеджер»: права 1, 2, 3, 4 и 7.</summary>
    public static readonly IReadOnlyList<string> SeniorManager =
    [
        OthersClients,
        ForeignPhones,
        TakeQueue,
        ManageForeignBookings,
        ManageManagerRights
    ];

    /// <summary>Набор действующих менеджеров на момент выкладки: права 1, 3 и 4.</summary>
    public static readonly IReadOnlyList<string> ExistingManagers =
    [
        OthersClients,
        TakeQueue,
        ManageForeignBookings
    ];

    public static IReadOnlyList<string> SnapshotForRole(string? role, IEnumerable<string>? stored)
    {
        if (string.Equals(role, AppRoles.Admin, StringComparison.Ordinal))
            return All;
        if (string.Equals(role, AppRoles.Manager, StringComparison.Ordinal))
            return Normalize(stored);
        return [];
    }

    public static IReadOnlyList<string> Normalize(IEnumerable<string>? codes)
    {
        if (codes is null)
            return [];

        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in codes)
        {
            if (!string.IsNullOrWhiteSpace(code))
                set.Add(code.Trim());
        }

        return All.Where(set.Contains).ToArray();
    }

    public static IReadOnlyList<string> ParseClaimValues(IEnumerable<string>? values)
    {
        if (values is null)
            return [];

        var collected = new List<string>();
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;

            var trimmed = value.Trim();
            if (trimmed.StartsWith('['))
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<string[]>(trimmed);
                    if (parsed is not null)
                        collected.AddRange(parsed);
                }
                catch (JsonException)
                {
                    // Битый JSON в claim не даёт прав.
                }

                continue;
            }

            if (trimmed.Contains(' ') || trimmed.Contains(','))
            {
                collected.AddRange(trimmed.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                continue;
            }

            collected.Add(trimmed);
        }

        return Normalize(collected);
    }
}

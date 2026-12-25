using System.Text.Json;
using TravelAgency.Identity.Domain.Exceptions;

namespace TravelAgency.Identity.Domain.Entities;

/// <summary>
/// Строка прав менеджера: включённые коды и признак выдачи права «Витрина».
/// Есть только у роли Manager.
/// </summary>
public sealed class ManagerRightsGrant
{
    public Guid UserId { get; private set; }
    public string CodesJson { get; private set; } = "[]";
    public bool ShowcaseGrant { get; private set; }

    private ManagerRightsGrant() { }

    public static ManagerRightsGrant CreateEmpty(Guid userId) =>
        Create(userId, [], showcaseGrant: false);

    public static ManagerRightsGrant CreateExisting(Guid userId, IReadOnlyList<string> codes) =>
        Create(userId, codes, showcaseGrant: true);

    public static ManagerRightsGrant Create(Guid userId, IReadOnlyList<string> codes, bool showcaseGrant)
    {
        if (userId == Guid.Empty)
            throw new IdentityDomainException("Manager rights user is required.");

        return new ManagerRightsGrant
        {
            UserId = userId,
            CodesJson = Serialize(codes),
            ShowcaseGrant = showcaseGrant
        };
    }

    public IReadOnlyList<string> ReadCodes()
    {
        if (string.IsNullOrWhiteSpace(CodesJson))
            return [];

        try
        {
            return JsonSerializer.Deserialize<string[]>(CodesJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void ReplaceCodes(IReadOnlyList<string> codes)
    {
        CodesJson = Serialize(codes);
    }

    private static string Serialize(IReadOnlyList<string>? codes) =>
        JsonSerializer.Serialize(codes ?? []);
}

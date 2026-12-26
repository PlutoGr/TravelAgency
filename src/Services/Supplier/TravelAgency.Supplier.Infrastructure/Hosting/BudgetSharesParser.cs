using System.Text.Json;
using TravelAgency.Supplier.Domain.Sources;

namespace TravelAgency.Supplier.Infrastructure.Hosting;

internal static class BudgetSharesParser
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static BudgetShares Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return BudgetShares.Default;

        var dto = JsonSerializer.Deserialize<ShareDto>(json, Json);
        if (dto is null)
            return BudgetShares.Default;

        return new BudgetShares(dto.Visitors, dto.Background, dto.Actualization);
    }

    public static string Serialize(BudgetShares shares)
        => JsonSerializer.Serialize(new ShareDto(shares.Visitors, shares.Background, shares.Actualization));

    private sealed record ShareDto(int Visitors, int Background, int Actualization);
}

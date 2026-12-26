namespace TravelAgency.Supplier.Domain.Sources;

public static class BudgetShareNames
{
    public const string Visitors = "visitors";
    public const string Background = "background";
    public const string Actualization = "actualization";
}

public sealed record BudgetShares(int Visitors, int Background, int Actualization)
{
    public static BudgetShares Default { get; } = new(60, 25, 15);

    public int PercentOf(string share) => share switch
    {
        BudgetShareNames.Visitors => Visitors,
        BudgetShareNames.Background => Background,
        BudgetShareNames.Actualization => Actualization,
        _ => throw new ArgumentOutOfRangeException(nameof(share), share, "Неизвестная доля бюджета.")
    };

    public int LimitOf(string share, int dailyBudget)
        => (int)Math.Floor(dailyBudget * (PercentOf(share) / 100m));
}

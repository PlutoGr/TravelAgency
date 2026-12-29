namespace TravelAgency.Supplier.Application.Matching;

public sealed class HotelMatchOptions
{
    public const string SectionName = "HotelMatch";

    public double AutoThreshold { get; set; } = 0.85;
    public double PendingThreshold { get; set; } = 0.60;
}

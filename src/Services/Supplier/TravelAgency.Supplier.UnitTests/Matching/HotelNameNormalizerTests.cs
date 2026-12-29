using TravelAgency.Supplier.Domain.Matching;

namespace TravelAgency.Supplier.UnitTests.Matching;

public sealed class HotelNameNormalizerTests
{
    [Theory]
    [InlineData("Hotel Rixos Premium 5*", "rixos premium")]
    [InlineData("RIXOS RESORT SPA", "rixos")]
    [InlineData("  Отель   Анталья!!! ", "отель анталья")]
    [InlineData("Sea-View Hotel", "sea view")]
    public void Normalize_StripsHotelWordsStarsAndPunctuation(string input, string expected)
        => HotelNameNormalizer.Normalize(input).Should().Be(expected);

    [Fact]
    public void TrigramSimilarity_IsOneForEqualNormalizedNames()
        => TrigramSimilarity.Score("rixos premium", "rixos premium").Should().Be(1);

    [Fact]
    public void TrigramSimilarity_IsZeroForEmpty()
        => TrigramSimilarity.Score("", "rixos").Should().Be(0);
}

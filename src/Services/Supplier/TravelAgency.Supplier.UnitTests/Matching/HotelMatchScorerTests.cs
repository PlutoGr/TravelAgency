using TravelAgency.Supplier.Domain.Matching;

namespace TravelAgency.Supplier.UnitTests.Matching;

public sealed class HotelMatchScorerTests
{
    private static readonly Guid Country = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCountry = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Resort = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OtherResort = Guid.Parse("44444444-4444-4444-8444-444444444444");

    [Fact]
    public void Score_RequiresSameCountry()
    {
        var source = Hotel("Rixos Premium", Country, Resort, 5, 36.85, 30.75);
        var candidate = Hotel("Rixos Premium", OtherCountry, Resort, 5, 36.85, 30.75);
        HotelMatchScorer.Score(source, candidate).Should().Be(0);
    }

    [Fact]
    public void Score_FullMatch_IsOne()
    {
        var source = Hotel("Hotel Rixos 5*", Country, Resort, 5, 36.8500, 30.7500);
        var candidate = Hotel("Rixos", Country, Resort, 5, 36.8501, 30.7501);
        HotelMatchScorer.Score(source, candidate).Should().BeApproximately(1.0, 0.001);
    }

    [Fact]
    public void Score_AddsResortStarsAndCoordinatesSeparately()
    {
        var source = Hotel("Alpha Palace", Country, Resort, 5, 36.85, 30.75);
        var sameResort = Hotel("Zeta Garden", Country, Resort, 4, null, null);
        HotelMatchScorer.Score(source, sameResort).Should().BeApproximately(0.2, 0.001);

        var sameStars = Hotel("Zeta Garden", Country, OtherResort, 5, null, null);
        HotelMatchScorer.Score(source, sameStars).Should().BeApproximately(0.1, 0.001);

        var nearby = Hotel("Zeta Garden", Country, OtherResort, 4, 36.8505, 30.7505);
        HotelMatchScorer.Score(source, nearby).Should().BeApproximately(0.2, 0.001);
    }

    [Fact]
    public void Score_IgnoresCoordinatesFartherThan300Meters()
    {
        var source = Hotel("Alpha Palace", Country, OtherResort, 4, 36.85, 30.75);
        var far = Hotel("Zeta Garden", Country, Resort, 3, 36.86, 30.76);
        HotelMatchScorer.Score(source, far).Should().Be(0);
    }

    [Fact]
    public void Decide_AutoWhenSingleConfidentCandidate()
    {
        var decision = HotelMatchDecision.Decide(
            [(Guid.NewGuid(), 0.91)],
            autoThreshold: 0.85,
            pendingThreshold: 0.60);
        decision.Kind.Should().Be(HotelMatchKind.Auto);
    }

    [Fact]
    public void Decide_PendingWhenScoreInBandOrSeveralConfident()
    {
        HotelMatchDecision.Decide([(Guid.NewGuid(), 0.70)], 0.85, 0.60)
            .Kind.Should().Be(HotelMatchKind.Pending);

        HotelMatchDecision.Decide(
            [(Guid.NewGuid(), 0.92), (Guid.NewGuid(), 0.88)],
            0.85, 0.60)
            .Kind.Should().Be(HotelMatchKind.Pending);
    }

    [Fact]
    public void Decide_NewWhenBelowPendingThreshold()
    {
        HotelMatchDecision.Decide([(Guid.NewGuid(), 0.40)], 0.85, 0.60)
            .Kind.Should().Be(HotelMatchKind.New);
        HotelMatchDecision.Decide([], 0.85, 0.60)
            .Kind.Should().Be(HotelMatchKind.New);
    }

    [Fact]
    public void Score_WithoutResortCoordinatesOrCloseName_StaysBelowPending()
    {
        var source = Hotel("Alpha Palace", Country, Resort, 5, 36.85, 30.75);
        var starsOnly = Hotel("Zeta Garden", Country, OtherResort, 5, 37.50, 31.50);
        var score = HotelMatchScorer.Score(source, starsOnly);
        score.Should().BeApproximately(0.1, 0.001);
        score.Should().BeLessThan(0.60);
        HotelMatchDecision.Decide([(Guid.NewGuid(), score)], 0.85, 0.60)
            .Kind.Should().Be(HotelMatchKind.New);
    }

    [Fact]
    public void Score_ExactNameAndStarsWithoutResort_ReachesPending()
    {
        var source = Hotel("Rixos Premium", Country, Resort, 5, null, null);
        var candidate = Hotel("Rixos Premium", Country, OtherResort, 5, null, null);
        var score = HotelMatchScorer.Score(source, candidate);
        score.Should().BeApproximately(0.6, 0.001);
        HotelMatchDecision.Decide([(Guid.NewGuid(), score)], 0.85, 0.60)
            .Kind.Should().Be(HotelMatchKind.Pending);
    }

    private static HotelMatchInput Hotel(
        string name, Guid countryId, Guid resortId, int? stars, double? lat, double? lon)
        => new(name, HotelNameNormalizer.Normalize(name), countryId, resortId, stars, lat, lon);
}

using TravelAgency.Supplier.Domain.Search;

namespace TravelAgency.Supplier.UnitTests.Search;

public sealed class OfferMergeTests
{
    [Fact]
    public void SameOffer_ProducesStableMergeAndFoldKeys()
    {
        var hotel = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var op1 = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        var op2 = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
        var city = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
        var date = new DateOnly(2026, 3, 24);

        var merge1 = OfferMerge.MergeKey(hotel, op1, city, date, 7, "STD", "Стандарт", "AI", 2, [], true);
        var merge1Again = OfferMerge.MergeKey(hotel, op1, city, date, 7, "STD", "Стандарт", "ai", 2, [], true);
        var merge2 = OfferMerge.MergeKey(hotel, op2, city, date, 7, "STD", "Стандарт", "AI", 2, [], true);
        var fold1 = OfferMerge.FoldKey(hotel, city, date, 7, "STD", "Стандарт", "AI", 2, [], true);
        var fold2 = OfferMerge.FoldKey(hotel, city, date, 7, "STD", "Стандарт", "AI", 2, [], true);

        merge1.Should().Be(merge1Again);
        merge1.Should().NotBe(merge2);
        fold1.Should().Be(fold2);
    }
}

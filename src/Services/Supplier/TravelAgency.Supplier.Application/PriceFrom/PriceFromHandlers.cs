using MediatR;
using TravelAgency.Supplier.Application.Exceptions;

namespace TravelAgency.Supplier.Application.PriceFrom;

public sealed record ListHotelsQuery(HotelListQuery Query) : IRequest<HotelListDto>;

public sealed record GetHotelCardQuery(Guid HotelId, Guid? DepartureCityId) : IRequest<HotelCardDto>;

public sealed class ListHotelsHandler(IHotelCatalog catalog) : IRequestHandler<ListHotelsQuery, HotelListDto>
{
    public Task<HotelListDto> Handle(ListHotelsQuery request, CancellationToken cancellationToken)
    {
        var query = request.Query;
        if (query.CountryId == Guid.Empty)
            throw new AppValidationException("Нужен идентификатор страны.");
        if (query.DepartureCityId == Guid.Empty)
            throw new AppValidationException("Нужен идентификатор города вылета.");
        if (query.NightsBucket is { } bucket && bucket is < 1 or > 3)
            throw new AppValidationException("Корзина ночей должна быть 1, 2 или 3.");

        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize < 1 ? 20 : Math.Min(query.PageSize, 50);
        if ((long)(page - 1) * pageSize > int.MaxValue)
            throw new AppValidationException("Слишком большой номер страницы.");
        return catalog.ListAsync(query with { Page = page, PageSize = pageSize }, cancellationToken);
    }
}

public sealed class GetHotelCardHandler(IHotelCatalog catalog) : IRequestHandler<GetHotelCardQuery, HotelCardDto>
{
    public Task<HotelCardDto> Handle(GetHotelCardQuery request, CancellationToken cancellationToken)
        => catalog.GetAsync(request.HotelId, request.DepartureCityId, cancellationToken);
}

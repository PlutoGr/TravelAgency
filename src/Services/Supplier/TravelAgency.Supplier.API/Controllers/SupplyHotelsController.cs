using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.PriceFrom;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/hotels")]
[AllowAnonymous]
public sealed class SupplyHotelsController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(HotelListDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromQuery] Guid countryId,
        [FromQuery] Guid? resortId,
        [FromQuery] Guid departureCityId,
        [FromQuery] DateOnly? weekFrom,
        [FromQuery] int? nightsBucket,
        [FromQuery] int? stars,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await mediator.Send(
            new ListHotelsQuery(new HotelListQuery(
                countryId, resortId, departureCityId, weekFrom, nightsBucket, stars, page, pageSize)),
            cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(HotelCardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, [FromQuery] Guid? departureCityId, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new GetHotelCardQuery(id, departureCityId), cancellationToken));
}

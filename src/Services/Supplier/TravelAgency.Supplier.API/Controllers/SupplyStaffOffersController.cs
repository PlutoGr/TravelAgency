using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/staff/offers")]
[Authorize(Policy = AuthPolicies.RequireManagerOrAdmin)]
public sealed class SupplyStaffOffersController(IMediator mediator) : ControllerBase
{
    [HttpGet("{offerId:guid}")]
    [ProducesResponseType(typeof(OfferStaffDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid offerId, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new GetStaffOfferQuery(offerId), cancellationToken));
}

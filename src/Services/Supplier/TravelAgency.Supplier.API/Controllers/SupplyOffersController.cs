using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Search;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/offers")]
[Authorize(Policy = AuthPolicies.RequireAuthenticated)]
public sealed class SupplyOffersController(IMediator mediator) : ControllerBase
{
    [HttpPost("{offerId:guid}/actualize")]
    [ProducesResponseType(typeof(ActualizeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Actualize(Guid offerId, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new ActualizeOfferCommand(offerId), cancellationToken));
}

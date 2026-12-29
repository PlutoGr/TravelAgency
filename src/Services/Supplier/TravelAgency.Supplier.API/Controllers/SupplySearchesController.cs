using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Search;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/searches")]
[AllowAnonymous]
public sealed class SupplySearchesController(IMediator mediator) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(SearchStartedDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(SearchStartedDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Start([FromBody] SearchQueryRequest request, CancellationToken cancellationToken)
    {
        var started = await mediator.Send(new StartSearchCommand(request), cancellationToken);
        var body = new { searchId = started.SearchId };
        return started.Created ? Accepted(body) : Ok(body);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SearchPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, [FromQuery] string? after, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new GetSearchQuery(id, after), cancellationToken));
}

using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Dictionaries;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/dictionaries")]
[AllowAnonymous]
public sealed class SupplyDictionariesController(IMediator mediator) : ControllerBase
{
    [HttpGet("{kind}")]
    [ProducesResponseType(typeof(IReadOnlyList<DictionaryItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Get(string kind, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new GetDictionaryQuery(kind), cancellationToken));
}

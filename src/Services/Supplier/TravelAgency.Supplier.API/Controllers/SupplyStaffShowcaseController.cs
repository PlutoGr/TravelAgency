using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Showcase;
using TravelAgency.Shared.Contracts.Authorization;
using TravelAgency.Shared.Infrastructure.Authorization;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/staff/showcase")]
[Authorize]
public sealed class SupplyStaffShowcaseController(IMediator mediator) : ControllerBase
{
    [HttpGet("directions")]
    public Task<IActionResult> List(CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new ListDirectionsQuery(), cancellationToken));

    [HttpPost("directions")]
    public async Task<IActionResult> Create([FromBody] CreateDirectionRequest request, CancellationToken cancellationToken)
    {
        if (!HasShowcaseAccess())
            return Forbid();
        var created = await mediator.Send(new CreateDirectionCommand(request), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("directions/order")]
    public Task<IActionResult> Reorder([FromBody] ReorderDirectionsRequest request, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new ReorderDirectionsCommand(request), cancellationToken));

    [HttpPut("directions/{id:guid}")]
    public Task<IActionResult> Update(Guid id, [FromBody] UpdateDirectionRequest request, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new UpdateDirectionCommand(id, request), cancellationToken));

    [HttpPost("directions/{id:guid}/disable")]
    public Task<IActionResult> Disable(Guid id, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new DisableDirectionCommand(id), cancellationToken));

    [HttpPost("directions/{id:guid}/enable")]
    public Task<IActionResult> Enable(Guid id, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new EnableDirectionCommand(id), cancellationToken));

    [HttpGet("suggestions")]
    public Task<IActionResult> Suggestions([FromQuery] string? state, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new ListSuggestionsQuery(state), cancellationToken));

    [HttpPost("suggestions/{id:guid}/accept")]
    public Task<IActionResult> Accept(Guid id, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new AcceptSuggestionCommand(id), cancellationToken));

    [HttpPost("suggestions/{id:guid}/reject")]
    public Task<IActionResult> Reject(Guid id, CancellationToken cancellationToken)
        => Execute(() => mediator.Send(new RejectSuggestionCommand(id), cancellationToken));

    [HttpGet("log")]
    public Task<IActionResult> Log([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
        => Execute(() => mediator.Send(new ListShowcaseLogQuery(page, pageSize), cancellationToken));

    private async Task<IActionResult> Execute<T>(Func<Task<T>> action)
    {
        if (!HasShowcaseAccess())
            return Forbid();
        return Ok(await action());
    }

    private bool HasShowcaseAccess()
        => RightsAuthorization.IsAdminOrHasAnyRight(User, ManagerRights.Showcase);
}

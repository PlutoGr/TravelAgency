using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Supplier.Application.Admin;
using TravelAgency.Supplier.Application.Dictionaries;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Supplier.API.Controllers;

[ApiController]
[Route("supply/admin")]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
public sealed class SupplyAdminController(IMediator mediator) : ControllerBase
{
    [HttpGet("sources")]
    [ProducesResponseType(typeof(IReadOnlyList<SourceAdminDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListSources(CancellationToken cancellationToken)
        => Ok(await mediator.Send(new ListSourcesQuery(), cancellationToken));

    [HttpPut("sources/{id:guid}")]
    [ProducesResponseType(typeof(SourceAdminDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSource(Guid id, [FromBody] UpdateSourceRequest request, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new UpdateSourceCommand(id, request), cancellationToken));

    [HttpPost("sources/{id:guid}/runs")]
    [ProducesResponseType(typeof(StartRunResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> StartRun(Guid id, [FromBody] StartRunRequest request, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new StartSourceRunCommand(id, request.JobKind), cancellationToken));

    [HttpGet("runs")]
    [ProducesResponseType(typeof(SourceRunListDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListRuns(
        [FromQuery] Guid? sourceId,
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await mediator.Send(new ListRunsQuery(sourceId, status, page, pageSize), cancellationToken));

    [HttpGet("metrics")]
    [ProducesResponseType(typeof(AdminMetricsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Metrics(CancellationToken cancellationToken)
        => Ok(await mediator.Send(new GetAdminMetricsQuery(), cancellationToken));

    [HttpGet("mappings")]
    [ProducesResponseType(typeof(IReadOnlyList<MappingAdminDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListMappings(
        [FromQuery] string? state,
        [FromQuery] string? kind,
        CancellationToken cancellationToken)
        => Ok(await mediator.Send(new ListMappingsQuery(state, kind), cancellationToken));

    [HttpPost("mappings/{id:guid}/confirm")]
    [ProducesResponseType(typeof(MappingAdminDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ConfirmMapping(
        Guid id, [FromBody] ConfirmMappingRequest? request, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new ConfirmMappingCommand(id, request?.TargetId ?? request?.HotelId), cancellationToken));

    [HttpPost("mappings/{id:guid}/reject")]
    [ProducesResponseType(typeof(MappingAdminDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RejectMapping(Guid id, CancellationToken cancellationToken)
        => Ok(await mediator.Send(new RejectMappingCommand(id), cancellationToken));
}

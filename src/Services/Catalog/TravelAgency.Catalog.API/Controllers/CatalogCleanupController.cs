using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Catalog.Infrastructure.Cleanup;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Catalog.API.Controllers;

[ApiController]
[Route("catalog/manage/cleanup/test-tours")]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
public sealed class CatalogCleanupController(TestTourCleanup cleanup) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(CleanupReport), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetReport(CancellationToken cancellationToken)
    {
        var report = await cleanup.GetReportAsync(cancellationToken);
        return Ok(report);
    }
}

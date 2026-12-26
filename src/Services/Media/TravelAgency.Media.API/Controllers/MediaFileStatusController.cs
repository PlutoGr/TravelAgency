using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Features.Files;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.API.Controllers;

/// <summary>
/// Статусы проверки файлов, которые вызывающий вправе видеть.
/// Удалённый видимый файл приходит со статусом unavailable. Неизвестные и чужие идентификаторы пропускаются.
/// </summary>
[ApiController]
[Route("media/files")]
[Authorize(Policy = AuthPolicies.RequireAuthenticated)]
public sealed class MediaFileStatusController(IMediator mediator, ICurrentUserService currentUser) : ControllerBase
{
    public const int MaxIds = 100;

    [HttpGet("status")]
    [ProducesResponseType(typeof(MediaScanStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Get([FromQuery] string[]? ids, CancellationToken ct)
    {
        var roles = string.IsNullOrEmpty(currentUser.Role)
            ? Array.Empty<string>()
            : new[] { currentUser.Role };

        var parsed = ParseIds(ids);
        if (parsed.Count > MaxIds)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["ids"] = [$"Не больше {MaxIds} идентификаторов."]
            });
        }

        var result = await mediator.Send(
            new GetMediaScanStatusQuery(parsed, currentUser.UserId, roles, currentUser.Rights),
            ct);
        return Ok(result);
    }

    private static List<Guid> ParseIds(IEnumerable<string>? raw)
    {
        var result = new List<Guid>();
        if (raw is null)
            return result;

        foreach (var item in raw)
        {
            foreach (var part in item.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Guid.TryParse(part, out var id) && id != Guid.Empty)
                    result.Add(id);
            }
        }

        return result;
    }
}

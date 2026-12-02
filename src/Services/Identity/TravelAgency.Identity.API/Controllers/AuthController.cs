using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TravelAgency.Identity.Application.DTOs;
using TravelAgency.Identity.Application.Features.Auth.Commands.Login;
using TravelAgency.Identity.Application.Features.Auth.Commands.Logout;
using TravelAgency.Identity.Application.Features.Auth.Commands.RefreshToken;
using TravelAgency.Identity.Application.Features.Auth.Commands.Register;
using TravelAgency.Identity.Application.Features.Profile;
using TravelAgency.Identity.Application.Features.Profile.Commands.AddManagerTripPhoto;
using TravelAgency.Identity.Application.Features.Profile.Commands.DeleteAvatar;
using TravelAgency.Identity.Application.Features.Profile.Commands.DeleteManagerTripPhoto;
using TravelAgency.Identity.Application.Features.Profile.Commands.UpdateManagerCard;
using TravelAgency.Identity.Application.Features.Profile.Commands.UpdateProfile;
using TravelAgency.Identity.Application.Features.Profile.Commands.UploadAvatar;
using TravelAgency.Identity.Application.Features.Profile.Queries.GetProfile;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Identity.API.Controllers;

[ApiController]
[Route("identity")]
public class AuthController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ICurrentUserService _currentUserService;

    public AuthController(IMediator mediator, ICurrentUserService currentUserService)
    {
        _mediator = mediator;
        _currentUserService = currentUserService;
    }

    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(AuthTokensDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new RegisterCommand(request), ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(AuthTokensDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new LoginCommand(request), ct);
        return Ok(result);
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(AuthTokensDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new RefreshTokenCommand(request), ct);
        return Ok(result);
    }

    [HttpPost("logout")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest request, CancellationToken ct)
    {
        if (!_currentUserService.IsAuthenticated)
            return Unauthorized();

        await _mediator.Send(new LogoutCommand(request.RefreshToken, _currentUserService.UserId), ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetProfileQuery(), ct);
        return Ok(result);
    }

    [HttpPatch("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new UpdateProfileCommand(request), ct);
        return Ok(result);
    }

    [HttpPatch("me/manager-card")]
    [Authorize(Policy = AuthPolicies.RequireManagerOrAdmin)]
    [ProducesResponseType(typeof(ManagerPublicCardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateManagerCard([FromBody] UpdateManagerCardRequest request, CancellationToken ct)
    {
        var result = await _mediator.Send(new UpdateManagerCardCommand(request), ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(result);
    }

    [HttpPost("me/manager-card/photos")]
    [Authorize(Policy = AuthPolicies.RequireManagerOrAdmin)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ManagerPublicCardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> AddManagerTripPhoto(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = TripPhotoText.EmptyFile
            });

        await using var stream = file.OpenReadStream();
        var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        ms.Position = 0;

        var result = await _mediator.Send(
            new AddManagerTripPhotoCommand(ms, file.FileName, file.ContentType, file.Length, ReadBearer()),
            ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(result);
    }

    [HttpDelete("me/manager-card/photos/{photoId:guid}")]
    [Authorize(Policy = AuthPolicies.RequireManagerOrAdmin)]
    [ProducesResponseType(typeof(ManagerPublicCardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteManagerTripPhoto(Guid photoId, CancellationToken ct)
    {
        var result = await _mediator.Send(new DeleteManagerTripPhotoCommand(photoId, ReadBearer()), ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(result);
    }

    [HttpPost("me/avatar")]
    [Authorize]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UploadAvatar(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "Подходят JPG, PNG или WebP."
            });

        await using var stream = file.OpenReadStream();
        // Buffer so Media client / validators can seek.
        var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        ms.Position = 0;

        var bearer = Request.Headers.Authorization.ToString();
        if (bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            bearer = bearer["Bearer ".Length..].Trim();
        else
            bearer = null;

        var result = await _mediator.Send(
            new UploadAvatarCommand(ms, file.FileName, file.ContentType, file.Length, bearer),
            ct);
        return Ok(result);
    }

    [HttpDelete("me/avatar")]
    [Authorize]
    [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> DeleteAvatar(CancellationToken ct)
    {
        var bearer = Request.Headers.Authorization.ToString();
        if (bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            bearer = bearer["Bearer ".Length..].Trim();
        else
            bearer = null;

        var result = await _mediator.Send(new DeleteAvatarCommand(bearer), ct);
        return Ok(result);
    }

    private string? ReadBearer()
    {
        var bearer = Request.Headers.Authorization.ToString();
        if (bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return bearer["Bearer ".Length..].Trim();
        return null;
    }
}

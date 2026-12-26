using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using TravelAgency.Media.Application.Features.Delete;
using TravelAgency.Media.Application.Features.Files;
using TravelAgency.Media.Application.Features.Get;
using TravelAgency.Media.Application.Features.Presign;
using TravelAgency.Media.Application.Features.Upload;
using TravelAgency.Shared.Contracts.Abstractions;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.API.Controllers;

[ApiController]
[Route("media")]
[Authorize(Policy = AuthPolicies.RequireAuthenticated)]
public sealed class MediaController(IMediator mediator, ICurrentUserService currentUser) : ControllerBase
{
    /// <summary>
    /// Upload a file. Returns the media id and metadata, without a storage address.
    /// The caller builds /api/v1/media/files/{id}/{size} or the manage path for a draft.
    /// Supports images (JPEG, PNG, WebP, GIF) and PDF.
    /// Thumbnails are auto-generated for images.
    /// </summary>
    // Тело запроса 26 МиБ (26 × 1024 × 1024), как nginx 26m и MaxRequestBodySize шлюза.
    // Лимит файла по назначению (Upload:MaxFileSizeBytes) не меняется.
    [HttpPost("upload")]
    [RequestSizeLimit(26 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 26 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(UploadMediaResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Upload(
        IFormFile file,
        [FromQuery] string? purpose,
        [FromQuery] Guid? clientId,
        [FromQuery] bool asFile,
        CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var command = new UploadMediaCommand(
            stream,
            file.FileName,
            file.ContentType,
            file.Length,
            purpose,
            clientId,
            asFile);

        var result = await mediator.Send(command, ct);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    /// <summary>
    /// Download the original file.
    /// A public tour-image is readable by any authenticated user.
    /// Any other file, including a public file with another purpose, is readable
    /// by its owner and by Manager or Admin.
    /// Anyone else gets 404, the same response as a missing or deleted file.
    /// A response that is not a public tour-image is sent with Cache-Control: private, no-store.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        // User id and role come from the same ICurrentUserService as GetManagedMediaFileQueryHandler.
        var roles = string.IsNullOrEmpty(currentUser.Role)
            ? Array.Empty<string>()
            : new[] { currentUser.Role };

        var result = await mediator.Send(new GetMediaQuery(id, currentUser.UserId, roles, currentUser.Rights), ct);
        Response.OnCompleted(async () => await result.Content.DisposeAsync());

        if (result.ContentDisposition is not null)
        {
            Response.Headers.ContentDisposition = result.ContentDisposition;
            Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
            Response.Headers[HeaderNames.ContentSecurityPolicy] = "sandbox";
            Response.Headers.CacheControl = MediaCacheControl.PrivateNoStore;
            return File(result.Content, result.ContentType);
        }

        if (!result.IsPublicTourImage)
            Response.Headers.CacheControl = MediaCacheControl.PrivateNoStore;

        return File(result.Content, result.ContentType, result.FileName);
    }

    /// <summary>
    /// Миниатюра вложения чата для ленты. Только пересобранная копия проверенной картинки.
    /// </summary>
    [HttpGet("{id:guid}/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Preview(Guid id, [FromQuery] string? size, CancellationToken ct)
    {
        var roles = string.IsNullOrEmpty(currentUser.Role)
            ? Array.Empty<string>()
            : new[] { currentUser.Role };

        var result = await mediator.Send(new GetChatAttachmentPreviewQuery(id, currentUser.UserId, roles, size, currentUser.Rights), ct);
        Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        Response.Headers[HeaderNames.ContentSecurityPolicy] = "sandbox";
        Response.Headers.CacheControl = MediaCacheControl.PrivateNoStore;
        Response.OnCompleted(async () => await result.Content.DisposeAsync());
        return File(result.Content, result.ContentType);
    }

    /// <summary>
    /// Generate a presigned URL with TTL for the given media ID.
    /// </summary>
    [HttpPost("presign")]
    [ProducesResponseType(typeof(PresignMediaResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Presign([FromBody] PresignMediaQuery query, CancellationToken ct)
    {
        var result = await mediator.Send(query, ct);
        return Ok(result);
    }

    /// <summary>
    /// Delete a file by its ID. Only the owner can delete.
    /// Вложение чата, которое уже есть в сообщении, не удаляется: 409.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteMediaCommand(id), ct);
        return NoContent();
    }
}

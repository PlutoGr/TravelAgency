using System.Net.Http.Headers;
using System.Text.Json;
using TravelAgency.Identity.Application.Abstractions;
using TravelAgency.Identity.Application.Exceptions;
using TravelAgency.Identity.Application.Features.Profile;

namespace TravelAgency.Identity.Infrastructure.Http;

public sealed class TripPhotoMediaHttpClient(HttpClient httpClient) : ITripPhotoMediaClient
{
    public async Task<TripPhotoUploadResult> UploadAsync(
        Stream content,
        string fileName,
        string contentType,
        long sizeBytes,
        string? bearerToken,
        CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        var streamContent = new StreamContent(content);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        form.Add(streamContent, "file", string.IsNullOrWhiteSpace(fileName) ? "trip.jpg" : fileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, "media/upload?purpose=trip-photo")
        {
            Content = form
        };
        if (!string.IsNullOrWhiteSpace(bearerToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
            throw MapMediaValidation(body);

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            throw new ForbiddenException("Загружать фото из поездок может менеджер или администратор.");

        if (!response.IsSuccessStatusCode)
            throw new BadRequestException(TripPhotoText.UploadFailed);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("id", out var idEl)
            || !Guid.TryParse(idEl.GetString(), out var id))
        {
            throw new BadRequestException(TripPhotoText.UploadFailed);
        }

        return new TripPhotoUploadResult(id);
    }

    public async Task DeleteAsync(Guid mediaFileId, string? bearerToken, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"media/{mediaFileId:D}");
        if (!string.IsNullOrWhiteSpace(bearerToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.NoContent)
            return;

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            throw new ForbiddenException("Нельзя удалить чужой файл.");

        response.EnsureSuccessStatusCode();
    }

    private static AppValidationException MapMediaValidation(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("errors", out var errorsEl)
                && errorsEl.ValueKind == JsonValueKind.Object)
            {
                var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in errorsEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Array)
                        continue;
                    map[prop.Name] = prop.Value.EnumerateArray()
                        .Select(item => ForScreen(item.GetString() ?? "Некорректное значение."))
                        .ToArray();
                }

                if (map.Count > 0)
                    return new AppValidationException(map);
            }

            if (doc.RootElement.TryGetProperty("detail", out var detail)
                && detail.GetString() is { Length: > 0 } text)
            {
                return new AppValidationException(new Dictionary<string, string[]>
                {
                    ["file"] = [ForScreen(text)]
                });
            }
        }
        catch (JsonException)
        {
            // Ниже общий текст.
        }

        return new AppValidationException(new Dictionary<string, string[]>
        {
            ["file"] = [TripPhotoText.EmptyFile]
        });
    }

    private static string ForScreen(string text) =>
        text == TripPhotoText.MediaContentMismatch || text == TripPhotoText.MediaInvalidImage
            ? TripPhotoText.ContentMismatch
            : text;
}

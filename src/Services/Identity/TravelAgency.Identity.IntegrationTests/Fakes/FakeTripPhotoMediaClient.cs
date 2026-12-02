using TravelAgency.Identity.Application.Abstractions;

namespace TravelAgency.Identity.IntegrationTests.Fakes;

public sealed class FakeTripPhotoMediaClient : ITripPhotoMediaClient
{
    public List<Guid> Uploaded { get; } = [];
    public List<Guid> Deleted { get; } = [];
    public Exception? UploadError { get; set; }
    public Exception? DeleteError { get; set; }

    public Task<TripPhotoUploadResult> UploadAsync(
        Stream content,
        string fileName,
        string contentType,
        long sizeBytes,
        string? bearerToken,
        CancellationToken cancellationToken = default)
    {
        if (UploadError is not null)
            throw UploadError;

        var id = Guid.NewGuid();
        Uploaded.Add(id);
        return Task.FromResult(new TripPhotoUploadResult(id));
    }

    public Task DeleteAsync(Guid mediaFileId, string? bearerToken, CancellationToken cancellationToken = default)
    {
        if (DeleteError is not null)
            throw DeleteError;

        Deleted.Add(mediaFileId);
        return Task.CompletedTask;
    }

    public void Reset()
    {
        Uploaded.Clear();
        Deleted.Clear();
        UploadError = null;
        DeleteError = null;
    }
}

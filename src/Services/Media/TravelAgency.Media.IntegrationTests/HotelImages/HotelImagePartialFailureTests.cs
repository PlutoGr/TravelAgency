using Grpc.Core;
using Grpc.Net.Client;
using TravelAgency.Contracts.Grpc.Media;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.IntegrationTests.HotelImages;

public sealed class HotelImagePartialFailureTests : IAsyncLifetime
{
    private readonly HotelImageFixture _fixture = new();

    public async Task InitializeAsync()
    {
        _fixture.RepositoryDecorator = inner => new FailOnceSaveRepository(inner);
        await _fixture.InitializeAsync();
    }

    public Task DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Tk25_DatabaseFailureAfterStorage_LeavesNoPublicOrOrphanFile()
    {
        FailOnceSaveRepository.FailNextSave = true;
        var bytes = HotelImageBytes.Jpeg(seed: 25);
        var beforeObjects = await _fixture.CountStoredObjectsAsync();

        var client = Client();
        var ex = await Assert.ThrowsAsync<RpcException>(() => UploadAsync(client, bytes));
        ex.StatusCode.Should().NotBe(StatusCode.OK);

        (await _fixture.CountMediaFilesAsync()).Should().Be(0);
        (await _fixture.CountStoredObjectsAsync()).Should().Be(beforeObjects);

        FailOnceSaveRepository.FailNextSave = false;
        var id = await UploadAsync(client, bytes);
        using var http = new HttpClient { BaseAddress = new Uri(_fixture.Address) };
        (await http.GetAsync($"/media/files/{id}/w800")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _fixture.CountMediaFilesAsync()).Should().Be(1);
    }

    private MediaService.MediaServiceClient Client()
    {
        var channel = GrpcChannel.ForAddress(_fixture.GrpcAddress, new GrpcChannelOptions
        {
            HttpHandler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true }
        });
        return new MediaService.MediaServiceClient(channel);
    }

    private static async Task<string> UploadAsync(MediaService.MediaServiceClient client, byte[] bytes)
    {
        using var call = client.UploadHotelImage(new Metadata { { "x-internal-auth", HotelImageFixture.ServiceToken } });
        await call.RequestStream.WriteAsync(new UploadHotelImageRequest
        {
            Header = new UploadHotelImageHeader
            {
                FileName = "fail.jpg",
                ContentType = "image/jpeg",
                Source = "https://commons.wikimedia.org/wiki/File:Example.jpg",
                License = "CC0 1.0",
                Attribution = ""
            }
        });
        await call.RequestStream.WriteAsync(new UploadHotelImageRequest
        {
            Chunk = Google.Protobuf.ByteString.CopyFrom(bytes)
        });
        await call.RequestStream.CompleteAsync();
        return (await call.ResponseAsync).Id;
    }

    private sealed class FailOnceSaveRepository(IMediaFileRepository inner) : IMediaFileRepository
    {
        public static bool FailNextSave { get; set; }

        public Task<MediaFile?> GetByIdAsync(Guid id, CancellationToken ct = default) => inner.GetByIdAsync(id, ct);
        public Task<MediaFile?> FindActiveHotelImageByHashAsync(string contentHash, CancellationToken ct = default) =>
            inner.FindActiveHotelImageByHashAsync(contentHash, ct);
        public Task<MediaFile?> ReloadByIdAsync(Guid id, CancellationToken ct = default) => inner.ReloadByIdAsync(id, ct);
        public Task<IReadOnlyList<MediaFile>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
            inner.GetByIdsAsync(ids, ct);
        public Task MarkPublicAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) => inner.MarkPublicAsync(ids, ct);
        public Task AddAsync(MediaFile file, CancellationToken ct = default) => inner.AddAsync(file, ct);

        public Task SaveChangesAsync(CancellationToken ct = default)
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new InvalidOperationException("simulated database failure");
            }

            return inner.SaveChangesAsync(ct);
        }

        public Task<int> CountUploadsSinceAsync(string ownerId, string purpose, DateTimeOffset uploadedAfter, CancellationToken ct = default) =>
            inner.CountUploadsSinceAsync(ownerId, purpose, uploadedAfter, ct);
        public Task<IReadOnlyList<Guid>> ListDueScanIdsAsync(DateTimeOffset now, TimeSpan retryDelay, int limit, CancellationToken ct = default) =>
            inner.ListDueScanIdsAsync(now, retryDelay, limit, ct);
        public Task<bool> TryRenewScanLeaseAsync(Guid id, DateTimeOffset leaseUntil, CancellationToken ct = default) =>
            inner.TryRenewScanLeaseAsync(id, leaseUntil, ct);
        public Task ReleaseScanAsync(Guid id, CancellationToken ct = default) => inner.ReleaseScanAsync(id, ct);
        public Task<bool> TryClaimScanAsync(Guid id, DateTimeOffset now, TimeSpan retryDelay, DateTimeOffset leaseUntil, CancellationToken ct = default) =>
            inner.TryClaimScanAsync(id, now, retryDelay, leaseUntil, ct);
        public Task DeferScanAsync(Guid id, DateTimeOffset attemptedAt, CancellationToken ct = default) =>
            inner.DeferScanAsync(id, attemptedAt, ct);
        public Task<bool> TryMarkScanCleanAsync(MediaFile file, string storageKey, IReadOnlyList<(string Key, int Width, int Height, string SizeCode)>? previews, CancellationToken ct = default) =>
            inner.TryMarkScanCleanAsync(file, storageKey, previews, ct);
        public Task<bool> TryMarkScanBlockedAsync(Guid id, CancellationToken ct = default) => inner.TryMarkScanBlockedAsync(id, ct);
        public Task<bool> RevertCleanToPendingAsync(Guid id, string cleanKey, string quarantineKey, CancellationToken ct = default) =>
            inner.RevertCleanToPendingAsync(id, cleanKey, quarantineKey, ct);
        public Task<IReadOnlyList<(Guid Id, string StorageKey)>> ListBlockedQuarantineAsync(int limit, CancellationToken ct = default) =>
            inner.ListBlockedQuarantineAsync(limit, ct);
        public Task ForgetBlockedBytesAsync(Guid id, string purgedKey, CancellationToken ct = default) =>
            inner.ForgetBlockedBytesAsync(id, purgedKey, ct);
        public Task<bool> TryReserveChatUploadAsync(MediaFile file, int limit, DateTimeOffset uploadedAfter, CancellationToken ct = default) =>
            inner.TryReserveChatUploadAsync(file, limit, uploadedAfter, ct);
        public Task RemoveAsync(Guid id, CancellationToken ct = default) => inner.RemoveAsync(id, ct);
        public Task<IReadOnlyList<MediaFile>> ListExpiredChatAttachmentsAsync(DateTimeOffset uploadedAtOrBefore, int limit, CancellationToken ct = default) =>
            inner.ListExpiredChatAttachmentsAsync(uploadedAtOrBefore, limit, ct);
        public Task<IReadOnlyList<Guid>> BindChatAttachmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
            inner.BindChatAttachmentsAsync(ids, ct);
        public Task<bool> TryMarkUnattachedChatDeletedAsync(Guid id, DateTimeOffset uploadedAtOrBefore, CancellationToken ct = default) =>
            inner.TryMarkUnattachedChatDeletedAsync(id, uploadedAtOrBefore, ct);
        public Task<bool> TryMarkChatDraftDeletedAsync(Guid id, CancellationToken ct = default) =>
            inner.TryMarkChatDraftDeletedAsync(id, ct);
        public Task MarkDeletedChatAttachmentsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
            inner.MarkDeletedChatAttachmentsAsync(ids, ct);
        public Task<IReadOnlyList<MediaFile>> ListDeletedUnpurgedChatAttachmentsAsync(int limit, CancellationToken ct = default) =>
            inner.ListDeletedUnpurgedChatAttachmentsAsync(limit, ct);
        public Task ForgetDeletedChatBytesAsync(Guid id, string purgedKey, CancellationToken ct = default) =>
            inner.ForgetDeletedChatBytesAsync(id, purgedKey, ct);
    }
}

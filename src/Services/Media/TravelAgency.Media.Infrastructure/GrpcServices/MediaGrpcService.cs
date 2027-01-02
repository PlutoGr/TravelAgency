using Grpc.Core;
using TravelAgency.Contracts.Grpc.Media;
using TravelAgency.Media.Application.Features.HotelImages;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;

namespace TravelAgency.Media.Infrastructure.GrpcServices;

public sealed class MediaGrpcService(
    IMediaFileRepository repository,
    HotelImageUploadService hotelImages) : MediaService.MediaServiceBase
{
    public const int MaxIdsPerCall = 100;

    public override async Task<GetMediaFilesResponse> GetMediaFiles(
        GetMediaFilesRequest request,
        ServerCallContext context)
    {
        EnsureBatchSize(request.Ids.Count);
        var ids = ParseIds(request.Ids);
        var files = await repository.GetByIdsAsync(ids, context.CancellationToken);

        var byId = files
            .Where(f => f.Status != MediaFileStatus.Deleted)
            .ToDictionary(f => f.Id);

        var response = new GetMediaFilesResponse();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var file))
                continue;
            response.Files.Add(ToInfo(file));
        }

        return response;
    }

    public override async Task<MarkMediaFilesPublicResponse> MarkMediaFilesPublic(
        MarkMediaFilesPublicRequest request,
        ServerCallContext context)
    {
        EnsureBatchSize(request.Ids.Count);
        var ids = ParseIds(request.Ids);
        await repository.MarkPublicAsync(ids, context.CancellationToken);
        return new MarkMediaFilesPublicResponse();
    }

    public override async Task<BindChatAttachmentsResponse> BindChatAttachments(
        BindChatAttachmentsRequest request,
        ServerCallContext context)
    {
        EnsureBatchSize(request.Ids.Count);
        var ids = ParseIds(request.Ids);
        var bound = await repository.BindChatAttachmentsAsync(ids, context.CancellationToken);
        var response = new BindChatAttachmentsResponse();
        foreach (var id in bound)
            response.Ids.Add(id.ToString());
        return response;
    }

    public override async Task<UploadHotelImageResponse> UploadHotelImage(
        IAsyncStreamReader<UploadHotelImageRequest> requestStream,
        ServerCallContext context)
    {
        if (!await requestStream.MoveNext(context.CancellationToken) || requestStream.Current.Header is null)
        {
            await DrainUnreadAsync(requestStream, 0, context.CancellationToken);
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                "Первое сообщение должно содержать заголовок загрузки."));
        }

        var first = requestStream.Current;
        var header = first.Header;
        await using var body = new ChunkConcatStream(requestStream, context.CancellationToken, first.Chunk);
        try
        {
            var id = await hotelImages.UploadAsync(
                header.FileName,
                header.ContentType,
                header.Source,
                header.License,
                header.Attribution,
                body,
                context.CancellationToken);
            return new UploadHotelImageResponse { Id = id.ToString() };
        }
        catch (TravelAgency.Media.Application.Exceptions.ValidationException ex)
        {
            // Клиентская потоковая загрузка: если закрыть вызов до конца потока, клиент может увидеть Cancelled вместо InvalidArgument.
            await DrainUnreadAsync(requestStream, first.Chunk.Length, context.CancellationToken);
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }
    }

    private static async Task DrainUnreadAsync(
        IAsyncStreamReader<UploadHotelImageRequest> requestStream,
        int alreadyRead,
        CancellationToken ct)
    {
        var read = alreadyRead;
        while (read <= MediaPurposes.HotelImageMaxFileSizeBytes && await requestStream.MoveNext(ct))
            read += requestStream.Current.Chunk.Length;
    }

    private static void EnsureBatchSize(int count)
    {
        if (count > MaxIdsPerCall)
        {
            throw new RpcException(new Status(
                StatusCode.InvalidArgument,
                $"At most {MaxIdsPerCall} ids are allowed."));
        }
    }

    private static List<Guid> ParseIds(IEnumerable<string> rawIds)
    {
        var result = new List<Guid>();
        var seen = new HashSet<Guid>();
        foreach (var raw in rawIds)
        {
            if (Guid.TryParse(raw, out var id) && seen.Add(id))
                result.Add(id);
        }

        return result;
    }

    private static MediaFileInfo ToInfo(MediaFile file)
    {
        var info = new MediaFileInfo
        {
            Id = file.Id.ToString(),
            OwnerId = file.OwnerId,
            ContentType = file.ContentType,
            Width = file.Width ?? 0,
            Height = file.Height ?? 0,
            IsPublic = file.IsPublic,
            Purpose = file.Purpose,
            ScanStatus = file.ScanStatus ?? string.Empty,
            ChatClientId = file.ChatClientId?.ToString() ?? string.Empty,
            OriginalFileName = file.OriginalFileName,
            SizeBytes = file.SizeBytes,
            ChatAsFile = file.ChatAsFile,
            Source = file.Source ?? string.Empty,
            License = file.License ?? string.Empty,
            Attribution = file.Attribution ?? string.Empty
        };

        if (MediaPurposes.IsHotelImage(file.Purpose)
            && file.Thumbnails.Any(t => string.Equals(t.SizeCode, HotelImageSizes.Original, StringComparison.Ordinal)))
        {
            info.AvailableSizes.Add(HotelImageSizes.Original);
        }

        foreach (var (code, _) in TourImageSizes.All)
        {
            if (file.Thumbnails.Any(t => string.Equals(t.SizeCode, code, StringComparison.Ordinal)))
                info.AvailableSizes.Add(code);
        }

        return info;
    }
}

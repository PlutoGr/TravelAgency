using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Chat.Application.Exceptions;
using TravelAgency.Contracts.Grpc.Media;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Chat.Infrastructure.GrpcClients;

public sealed class MediaGrpcClient(
    MediaService.MediaServiceClient client,
    IGrpcAuthCallOptionsFactory callOptions,
    ILogger<MediaGrpcClient> logger) : IMediaGrpcClient
{
    public async Task<IReadOnlyList<MediaFileRecord>> GetFilesAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];

        try
        {
            var request = new GetMediaFilesRequest();
            foreach (var id in ids.Distinct())
                request.Ids.Add(id.ToString());

            var response = await client.GetMediaFilesAsync(request, callOptions.Create(ct));
            var files = new List<MediaFileRecord>(response.Files.Count);
            foreach (var file in response.Files)
            {
                if (!Guid.TryParse(file.Id, out var id))
                    continue;

                Guid? chatClientId = Guid.TryParse(file.ChatClientId, out var chatClient) ? chatClient : null;
                files.Add(new MediaFileRecord(
                    id,
                    file.OwnerId ?? string.Empty,
                    file.ContentType ?? string.Empty,
                    file.Purpose ?? string.Empty,
                    file.ScanStatus ?? string.Empty,
                    chatClientId,
                    string.IsNullOrWhiteSpace(file.OriginalFileName) ? "file" : file.OriginalFileName,
                    file.SizeBytes,
                    file.ChatAsFile));
            }

            return files;
        }
        catch (RpcException ex)
        {
            logger.LogWarning("GetMediaFiles завершился {StatusCode}", ex.StatusCode);
            throw new ServiceUnavailableException("Сервис файлов недоступен.");
        }
    }

    public async Task<IReadOnlyList<Guid>> BindChatAttachmentsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];

        try
        {
            var request = new BindChatAttachmentsRequest();
            foreach (var id in ids.Distinct())
                request.Ids.Add(id.ToString());

            var response = await client.BindChatAttachmentsAsync(request, callOptions.Create(ct));
            var bound = new List<Guid>(response.Ids.Count);
            foreach (var raw in response.Ids)
            {
                if (Guid.TryParse(raw, out var id))
                    bound.Add(id);
            }

            return bound;
        }
        catch (RpcException ex)
        {
            logger.LogWarning("BindChatAttachments завершился {StatusCode}", ex.StatusCode);
            throw new ServiceUnavailableException("Сервис файлов недоступен.");
        }
    }
}

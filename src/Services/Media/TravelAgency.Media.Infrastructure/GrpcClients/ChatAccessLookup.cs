using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Contracts.Grpc.Chat;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Media.Infrastructure.GrpcClients;

public sealed class ChatAccessLookup(
    ChatInternalService.ChatInternalServiceClient client,
    IGrpcAuthCallOptionsFactory callOptions,
    ILogger<ChatAccessLookup> logger) : IChatAccessLookup
{
    public async Task<bool> CanAccessAsync(
        Guid userId,
        string role,
        IReadOnlyList<string> rights,
        Guid chatClientId,
        CancellationToken ct)
    {
        try
        {
            var request = new CheckChatAccessRequest
            {
                UserId = userId.ToString("D"),
                Role = role ?? string.Empty
            };
            request.ClientIds.Add(chatClientId.ToString("D"));
            foreach (var code in rights)
                request.Rights.Add(code);

            var response = await client.CheckChatAccessAsync(request, callOptions.Create(ct));
            return response.AllowedClientIds.Any(id =>
                Guid.TryParse(id, out var parsed) && parsed == chatClientId);
        }
        catch (RpcException ex)
        {
            logger.LogWarning("CheckChatAccess завершился {StatusCode}", ex.StatusCode);
            throw new ChatDirectoryUnavailableException("Chat is unavailable.");
        }
    }
}

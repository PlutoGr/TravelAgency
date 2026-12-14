using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Contracts.Grpc.Identity;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Chat.Infrastructure.GrpcClients;

public sealed class IdentityGrpcClient : IIdentityGrpcClient
{
    private readonly IdentityGrpc.IdentityGrpcClient _client;
    private readonly IGrpcAuthCallOptionsFactory _callOptionsFactory;
    private readonly ILogger<IdentityGrpcClient> _logger;

    public IdentityGrpcClient(
        IdentityGrpc.IdentityGrpcClient client,
        IGrpcAuthCallOptionsFactory callOptionsFactory,
        ILogger<IdentityGrpcClient> logger)
    {
        _client = client;
        _callOptionsFactory = callOptionsFactory;
        _logger = logger;
    }

    public async Task<IdentityUserLookup> GetUserAsync(Guid userId, CancellationToken ct = default)
    {
        try
        {
            var response = await _client.GetUserSummaryAsync(
                new GetUserSummaryRequest { UserId = userId.ToString() },
                _callOptionsFactory.Create(ct));

            return new IdentityUserLookup(
                IdentityLookupStatus.Found,
                userId,
                DisplayName(response),
                response.Role ?? string.Empty);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return IdentityUserLookup.NotFound(userId);
        }
        catch (RpcException ex)
        {
            _logger.LogWarning(
                "gRPC GetUserSummary failed with {StatusCode} for user {UserId}",
                ex.StatusCode,
                userId);
            return IdentityUserLookup.Unavailable(userId);
        }
    }

    private static string DisplayName(UserSummaryResponse response)
    {
        if (!string.IsNullOrWhiteSpace(response.DisplayName))
            return response.DisplayName.Trim();

        return $"{response.FirstName} {response.LastName}".Trim();
    }
}

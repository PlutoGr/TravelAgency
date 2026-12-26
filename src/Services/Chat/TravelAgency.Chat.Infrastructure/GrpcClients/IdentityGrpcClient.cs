using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Chat.Application.Abstractions;
using TravelAgency.Contracts.Grpc.Identity;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Chat.Infrastructure.GrpcClients;

public sealed class IdentityGrpcClient : IIdentityGrpcClient
{
    // Предел одного вызова GetUsersSummary, как у Identity (IdentityGrpcService.MaxUserIds).
    private const int UsersSummaryBatchSize = 100;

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
                response.Role ?? string.Empty,
                response.IsBlocked);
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

    public async Task<IdentityUsersLookup> GetUsersAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0)
            return IdentityUsersLookup.Ok([]);

        try
        {
            var users = new List<IdentityUserLookup>(ids.Length);
            foreach (var batch in ids.Chunk(UsersSummaryBatchSize))
            {
                var request = new GetUsersSummaryRequest();
                foreach (var id in batch)
                    request.UserIds.Add(id.ToString());

                var response = await _client.GetUsersSummaryAsync(request, _callOptionsFactory.Create(ct));
                foreach (var user in response.Users)
                {
                    if (!Guid.TryParse(user.UserId, out var userId))
                        continue;

                    users.Add(new IdentityUserLookup(
                        IdentityLookupStatus.Found,
                        userId,
                        DisplayName(user),
                        user.Role ?? string.Empty,
                        user.IsBlocked));
                }
            }

            return IdentityUsersLookup.Ok(users);
        }
        catch (RpcException ex)
        {
            _logger.LogWarning(
                "gRPC GetUsersSummary failed with {StatusCode} for {Count} users",
                ex.StatusCode,
                ids.Length);
            return IdentityUsersLookup.Unavailable();
        }
    }

    private static string DisplayName(UserSummaryResponse response)
    {
        if (!string.IsNullOrWhiteSpace(response.DisplayName))
            return response.DisplayName.Trim();

        return $"{response.FirstName} {response.LastName}".Trim();
    }
}

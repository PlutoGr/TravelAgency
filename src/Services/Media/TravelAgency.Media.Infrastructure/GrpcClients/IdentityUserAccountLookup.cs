using Grpc.Core;
using Microsoft.Extensions.Logging;
using TravelAgency.Contracts.Grpc.Identity;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Shared.Infrastructure.GrpcServices;

namespace TravelAgency.Media.Infrastructure.GrpcClients;

public sealed class IdentityUserAccountLookup(
    IdentityGrpc.IdentityGrpcClient client,
    IGrpcAuthCallOptionsFactory callOptions,
    ILogger<IdentityUserAccountLookup> logger) : IUserAccountLookup
{
    public async Task<UserAccount?> FindAsync(Guid userId, CancellationToken ct)
    {
        try
        {
            var response = await client.GetUserSummaryAsync(
                new GetUserSummaryRequest { UserId = userId.ToString() },
                callOptions.Create(ct));

            if (!Guid.TryParse(response.UserId, out var id) || id == Guid.Empty)
                id = userId;

            return new UserAccount(id, response.Role ?? string.Empty);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            logger.LogWarning("GetUserSummary завершился {StatusCode}", ex.StatusCode);
            throw new UserDirectoryUnavailableException("Identity is unavailable.");
        }
    }
}

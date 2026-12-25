using Grpc.Core;
using TravelAgency.Contracts.Grpc.Identity;
using TravelAgency.Identity.Application.Features.Profile;
using TravelAgency.Identity.Domain.Entities;
using TravelAgency.Identity.Domain.Enums;
using TravelAgency.Identity.Domain.Interfaces;

namespace TravelAgency.Identity.Infrastructure.GrpcServices;

public sealed class IdentityGrpcService(IUserRepository userRepository)
    : IdentityGrpc.IdentityGrpcBase
{
    public const int MaxUserIds = 100;

    public override async Task<UserSummaryResponse> GetUserSummary(
        GetUserSummaryRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.UserId, out var userId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid user ID format."));

        var user = await userRepository.GetByIdAsync(userId, context.CancellationToken);

        if (user is null)
            throw new RpcException(new Status(StatusCode.NotFound, $"User '{request.UserId}' not found."));

        return ToSummary(user);
    }

    public override async Task<GetUsersSummaryResponse> GetUsersSummary(
        GetUsersSummaryRequest request,
        ServerCallContext context)
    {
        if (request.UserIds.Count > MaxUserIds)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "At most 100 user ids."));

        if (request.UserIds.Count == 0)
            return new GetUsersSummaryResponse();

        var ids = new List<Guid>(request.UserIds.Count);
        var seen = new HashSet<Guid>();
        foreach (var raw in request.UserIds)
        {
            if (!Guid.TryParse(raw, out var userId))
                throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid user ID format."));

            if (seen.Add(userId))
                ids.Add(userId);
        }

        var users = await userRepository.GetByIdsAsync(ids, context.CancellationToken);
        var response = new GetUsersSummaryResponse();
        foreach (var user in users)
            response.Users.Add(ToSummary(user));

        return response;
    }

    private static UserSummaryResponse ToSummary(User user) => new()
    {
        UserId = user.Id.ToString(),
        Email = user.Email,
        FirstName = user.FirstName ?? string.Empty,
        LastName = user.LastName ?? string.Empty,
        Role = user.Role.ToRoleString(),
        AvatarUrl = ProfileMapper.BuildAvatarUrl(user.AvatarMediaFileId) ?? string.Empty,
        DisplayName = user.DisplayName,
        IsBlocked = user.IsBlocked
    };

    public override async Task<UserPhoneResponse> GetUserPhone(
        GetUserPhoneRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.UserId, out var userId))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid user ID format."));

        var user = await userRepository.GetByIdAsync(userId, context.CancellationToken);

        if (user is null)
            throw new RpcException(new Status(StatusCode.NotFound, $"User '{request.UserId}' not found."));

        return new UserPhoneResponse
        {
            UserId = user.Id.ToString(),
            Phone = user.Phone ?? string.Empty
        };
    }
}

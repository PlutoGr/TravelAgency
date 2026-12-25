using MediatR;
using TravelAgency.Identity.Application.DTOs;

namespace TravelAgency.Identity.Application.Features.Admin.Commands.ChangeUserRights;

public sealed record ChangeUserRightsCommand(Guid UserId, IReadOnlyList<string>? Rights)
    : IRequest<AdminUserMutationResponse>;

public sealed class ChangeUserRightsCommandHandler(UserAdminMutator mutator)
    : IRequestHandler<ChangeUserRightsCommand, AdminUserMutationResponse>
{
    public Task<AdminUserMutationResponse> Handle(ChangeUserRightsCommand command, CancellationToken cancellationToken) =>
        mutator.ChangeRightsAsync(command.UserId, command.Rights, cancellationToken);
}

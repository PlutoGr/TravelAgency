namespace TravelAgency.Identity.Application.DTOs;

public sealed record AdminUserDto(
    Guid Id,
    string FirstName,
    string LastName,
    string Email,
    string? Phone,
    string Role,
    string Status,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    DateTime? BlockedAt,
    string? BlockReason,
    IReadOnlyList<string> Rights,
    int RightsCount,
    bool IsSenior,
    bool HasNoRights);

public sealed record AdminUserListDto(
    IReadOnlyList<AdminUserDto> Items,
    int Total,
    int Page,
    int PageSize,
    bool? QueueWithoutHandler = null);

public sealed record UnfinishedBookingsCountDto(int Count);

public sealed record UserAdminAuditItemDto(
    Guid Id,
    string Action,
    string? OldRole,
    string? NewRole,
    string? Reason,
    Guid ActorUserId,
    string ActorName,
    DateTime CreatedAt,
    IReadOnlyList<string> GrantedRights,
    IReadOnlyList<string> RevokedRights);

public sealed record AdminUserDetailsDto(
    AdminUserDto User,
    IReadOnlyList<UserAdminAuditItemDto> Audit);

public sealed record AdminUserMutationResponse(AdminUserDto User, string Message);

public sealed record ChangeUserRoleRequest(string? Role);

public sealed record BlockUserRequest(string? Reason);

public sealed record ChangeUserRightsRequest(IReadOnlyList<string>? Rights);

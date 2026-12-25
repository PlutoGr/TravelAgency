using System.Text.Json;

namespace TravelAgency.Identity.Domain.Entities;

public sealed class UserAdminAudit
{
    public const string ActionRoleChanged = "RoleChanged";
    public const string ActionBlocked = "Blocked";
    public const string ActionUnblocked = "Unblocked";
    public const string ActionRightsChanged = "RightsChanged";
    public const string ActionBookingsReturnedToQueue = "BookingsReturnedToQueue";

    public Guid Id { get; private set; }
    public Guid TargetUserId { get; private set; }
    public Guid ActorUserId { get; private set; }
    public string Action { get; private set; } = null!;
    public string? OldRole { get; private set; }
    public string? NewRole { get; private set; }
    public string? Reason { get; private set; }
    public string? GrantedRightsJson { get; private set; }
    public string? RevokedRightsJson { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private UserAdminAudit() { }

    public static UserAdminAudit RoleChanged(
        Guid targetUserId,
        Guid actorUserId,
        string oldRole,
        string newRole,
        DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            TargetUserId = targetUserId,
            ActorUserId = actorUserId,
            Action = ActionRoleChanged,
            OldRole = oldRole,
            NewRole = newRole,
            CreatedAt = createdAt
        };

    public static UserAdminAudit Blocked(
        Guid targetUserId,
        Guid actorUserId,
        string reason,
        DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            TargetUserId = targetUserId,
            ActorUserId = actorUserId,
            Action = ActionBlocked,
            Reason = reason,
            CreatedAt = createdAt
        };

    public static UserAdminAudit Unblocked(
        Guid targetUserId,
        Guid actorUserId,
        DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            TargetUserId = targetUserId,
            ActorUserId = actorUserId,
            Action = ActionUnblocked,
            CreatedAt = createdAt
        };

    public static UserAdminAudit BookingsReturnedToQueue(
        Guid targetUserId,
        Guid actorUserId,
        int returnedCount,
        DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            TargetUserId = targetUserId,
            ActorUserId = actorUserId,
            Action = ActionBookingsReturnedToQueue,
            Reason = $"возвращено в очередь: {returnedCount} заявок",
            CreatedAt = createdAt
        };

    public static UserAdminAudit RightsChanged(
        Guid targetUserId,
        Guid actorUserId,
        IReadOnlyList<string> granted,
        IReadOnlyList<string> revoked,
        DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            TargetUserId = targetUserId,
            ActorUserId = actorUserId,
            Action = ActionRightsChanged,
            GrantedRightsJson = Serialize(granted),
            RevokedRightsJson = Serialize(revoked),
            CreatedAt = createdAt
        };

    public IReadOnlyList<string> ReadGrantedRights() => Read(GrantedRightsJson);

    public IReadOnlyList<string> ReadRevokedRights() => Read(RevokedRightsJson);

    private static string Serialize(IReadOnlyList<string>? codes) =>
        JsonSerializer.Serialize(codes ?? []);

    private static IReadOnlyList<string> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

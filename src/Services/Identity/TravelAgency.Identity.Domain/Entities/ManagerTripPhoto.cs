using TravelAgency.Identity.Domain.Exceptions;

namespace TravelAgency.Identity.Domain.Entities;

/// <summary>
/// Привязка снимка поездки к менеджеру. Сам файл лежит в Media.
/// </summary>
public sealed class ManagerTripPhoto
{
    public const int MaxPerUser = 6;

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid MediaFileId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private ManagerTripPhoto() { }

    public static ManagerTripPhoto Create(Guid userId, Guid mediaFileId, DateTime createdAt)
    {
        if (userId == Guid.Empty)
            throw new IdentityDomainException("Trip photo user is required.");
        if (mediaFileId == Guid.Empty)
            throw new IdentityDomainException("Trip photo file is required.");

        return new ManagerTripPhoto
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            MediaFileId = mediaFileId,
            CreatedAt = createdAt
        };
    }
}

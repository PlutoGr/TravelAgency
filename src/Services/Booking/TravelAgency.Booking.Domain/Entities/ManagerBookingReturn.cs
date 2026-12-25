namespace TravelAgency.Booking.Domain.Entities;

/// <summary>
/// Журнал возврата заявок менеджера в очередь. Повтор с тем же OperationId отдаёт прежнее N.
/// </summary>
public sealed class ManagerBookingReturn
{
    public Guid OperationId { get; private set; }
    public Guid ManagerId { get; private set; }
    public int ReturnedCount { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private ManagerBookingReturn() { }

    public static ManagerBookingReturn Create(Guid operationId, Guid managerId, int returnedCount)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("operationId must not be empty.", nameof(operationId));
        if (managerId == Guid.Empty)
            throw new ArgumentException("managerId must not be empty.", nameof(managerId));
        if (returnedCount < 0)
            throw new ArgumentOutOfRangeException(nameof(returnedCount));

        return new ManagerBookingReturn
        {
            OperationId = operationId,
            ManagerId = managerId,
            ReturnedCount = returnedCount,
            CreatedAt = DateTime.UtcNow
        };
    }
}

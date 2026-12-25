using TravelAgency.Booking.Domain.Entities;

namespace TravelAgency.Booking.Domain.Interfaces;

public interface IManagerBookingReturnStore
{
    Task<ManagerBookingReturn?> GetAsync(Guid operationId, CancellationToken ct = default);

    void Stage(ManagerBookingReturn entry);
}

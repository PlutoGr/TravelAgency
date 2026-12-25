using Microsoft.EntityFrameworkCore;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.Infrastructure.Repositories;

public sealed class ManagerBookingReturnStore(BookingDbContext context) : IManagerBookingReturnStore
{
    public Task<ManagerBookingReturn?> GetAsync(Guid operationId, CancellationToken ct = default) =>
        context.ManagerBookingReturns.FirstOrDefaultAsync(row => row.OperationId == operationId, ct);

    public void Stage(ManagerBookingReturn entry) => context.ManagerBookingReturns.Add(entry);
}
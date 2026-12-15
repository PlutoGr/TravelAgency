using Microsoft.EntityFrameworkCore;
using TravelAgency.Booking.Domain.Entities;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.Infrastructure.Repositories;

public class OutboxMessageRepository : IOutboxMessageRepository
{
    private readonly BookingDbContext _context;

    public OutboxMessageRepository(BookingDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<OutboxMessage>> GetPendingAsync(int batchSize, CancellationToken ct = default)
    {
        return await _context.OutboxMessages
            .Where(m => m.Status == OutboxMessageStatus.Pending)
            .OrderBy(m => m.CreatedAt)
            .Take(batchSize)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OutboxMessage>> GetPendingByTypesAsync(
        IReadOnlyCollection<string> eventTypes,
        int batchSize,
        CancellationToken ct = default)
    {
        if (eventTypes.Count == 0 || batchSize < 1)
            return [];

        return await _context.OutboxMessages
            .Where(m => m.Status == OutboxMessageStatus.Pending && eventTypes.Contains(m.EventType))
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .Take(batchSize)
            .ToListAsync(ct);
    }

    public void Stage(OutboxMessage message)
    {
        _context.OutboxMessages.Add(message);
    }
}

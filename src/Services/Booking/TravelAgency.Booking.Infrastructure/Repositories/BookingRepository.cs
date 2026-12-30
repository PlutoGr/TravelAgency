using Microsoft.EntityFrameworkCore;
using TravelAgency.Booking.Domain.Interfaces;
using TravelAgency.Booking.Domain.Models;
using TravelAgency.Booking.Infrastructure.Persistence;

namespace TravelAgency.Booking.Infrastructure.Repositories;

public class BookingRepository : IBookingRepository
{
    private readonly BookingDbContext _context;

    public BookingRepository(BookingDbContext context)
    {
        _context = context;
    }

    public async Task<Domain.Entities.Booking?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await _context.Bookings
            .Include(b => b.Proposals)
            .Include(b => b.StatusHistory)
            .Include(b => b.AssignmentHistory)
            .Include(b => b.OfferSnapshot)
            .Include(b => b.SubjectSnapshot)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
    }

    public async Task<IReadOnlyList<Domain.Entities.Booking>> GetByClientIdAsync(Guid clientId, CancellationToken ct = default)
    {
        return await _context.Bookings
            .Include(b => b.Proposals)
            .Include(b => b.OfferSnapshot)
            .Include(b => b.SubjectSnapshot)
            .Where(b => b.ClientId == clientId)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Domain.Entities.Booking>> GetAllForManagersAsync(CancellationToken ct = default)
    {
        return await _context.Bookings
            .Include(b => b.Proposals)
            .Include(b => b.AssignmentHistory)
            .Include(b => b.OfferSnapshot)
            .Include(b => b.SubjectSnapshot)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> ListClientIdsByManagerAsync(Guid managerId, CancellationToken ct = default)
    {
        return await _context.Bookings
            .AsNoTracking()
            .Where(booking => booking.AssignedManagerId == managerId)
            .Select(booking => booking.ClientId)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<BookingClientView>> ListClientBookingsAsync(
        IReadOnlyCollection<Guid> clientIds,
        CancellationToken ct = default)
    {
        if (clientIds.Count == 0)
            return [];

        return await _context.Bookings
            .AsNoTracking()
            .Where(booking => clientIds.Contains(booking.ClientId))
            .Select(booking => new BookingClientView(
                booking.Id,
                booking.ClientId,
                booking.Status,
                booking.AssignedManagerId,
                booking.CreatedAt,
                booking.SubjectSnapshot != null
                    ? booking.SubjectSnapshot.Title
                    : booking.TourTitleSnapshot ?? string.Empty,
                booking.SubjectSnapshot != null && booking.SubjectSnapshot.TourRemoved,
                booking.SubjectKind))
            .ToListAsync(ct);
    }

    public async Task<Guid?> GetPreferredManagerIdAsync(Guid clientId, CancellationToken ct = default)
    {
        return await _context.Bookings
            .Where(b => b.ClientId == clientId && b.AssignedManagerId != null)
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.AssignedAt)
            .Select(b => b.AssignedManagerId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<Domain.Entities.Booking>> ListUnfinishedByManagerAsync(
        Guid managerId,
        CancellationToken ct = default)
    {
        return await _context.Bookings
            .Include(b => b.AssignmentHistory)
            .Where(b => b.AssignedManagerId == managerId
                && (b.Status == Domain.Enums.BookingStatus.New
                    || b.Status == Domain.Enums.BookingStatus.InProgress
                    || b.Status == Domain.Enums.BookingStatus.ProposalSent
                    || b.Status == Domain.Enums.BookingStatus.Confirmed))
            .ToListAsync(ct);
    }

    public Task<int> CountUnfinishedByManagerAsync(Guid managerId, CancellationToken ct = default) =>
        _context.Bookings.CountAsync(
            b => b.AssignedManagerId == managerId
                && (b.Status == Domain.Enums.BookingStatus.New
                    || b.Status == Domain.Enums.BookingStatus.InProgress
                    || b.Status == Domain.Enums.BookingStatus.ProposalSent
                    || b.Status == Domain.Enums.BookingStatus.Confirmed),
            ct);

    public Task<int> CountUnfinishedQueueAsync(CancellationToken ct = default) =>
        _context.Bookings.CountAsync(
            b => b.AssignedManagerId == null
                && (b.Status == Domain.Enums.BookingStatus.New
                    || b.Status == Domain.Enums.BookingStatus.InProgress
                    || b.Status == Domain.Enums.BookingStatus.ProposalSent
                    || b.Status == Domain.Enums.BookingStatus.Confirmed),
            ct);

    public void Stage(Domain.Entities.Booking booking)
    {
        _context.Bookings.Add(booking);
    }
}

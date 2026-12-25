namespace TravelAgency.Identity.Application.Abstractions;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Фиксирует текущую транзакцию и открывает следующую.
    /// Нужно, чтобы идентификатор возврата пережил откат после сбоя Booking.
    /// </summary>
    Task CommitCurrentAndContinueAsync(CancellationToken cancellationToken = default);
}

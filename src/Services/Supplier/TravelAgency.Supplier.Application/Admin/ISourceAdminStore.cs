namespace TravelAgency.Supplier.Application.Admin;

public interface ISourceAdminStore
{
    Task<IReadOnlyList<SourceAdminDto>> ListSourcesAsync(CancellationToken cancellationToken);
    Task<SourceAdminDto> UpdateSourceAsync(Guid id, UpdateSourceRequest request, CancellationToken cancellationToken);
    Task<SourceRunListDto> ListRunsAsync(Guid? sourceId, string? status, int page, int pageSize, CancellationToken cancellationToken);
    Task<AdminMetricsDto> GetMetricsAsync(CancellationToken cancellationToken);
}

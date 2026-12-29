using MediatR;
using TravelAgency.Supplier.Application.Adapters;

namespace TravelAgency.Supplier.Application.Dictionaries;

public sealed record GetDictionaryQuery(string Kind) : IRequest<IReadOnlyList<DictionaryItemDto>>;

public sealed record ListMappingsQuery(string? State, string? Kind) : IRequest<IReadOnlyList<MappingAdminDto>>;

public sealed record ConfirmMappingRequest(Guid? HotelId, Guid? TargetId = null);

public sealed record ConfirmMappingCommand(Guid Id, Guid? TargetId) : IRequest<MappingAdminDto>;

public sealed record RejectMappingCommand(Guid Id) : IRequest<MappingAdminDto>;

public interface IReferenceIngestor
{
    Task ExecuteExclusiveAsync(Guid sourceId, Func<CancellationToken, Task> work, CancellationToken cancellationToken);

    Task<int> IngestDictionariesAsync(Guid sourceId, Func<DictionaryKind, string?, CancellationToken, Task<DictionaryPage>> fetch, CancellationToken cancellationToken);

    Task<int> IngestHotelsAsync(Guid sourceId, Func<string?, CancellationToken, Task<HotelPage>> fetch, CancellationToken cancellationToken);
}

public interface IDictionaryStore
{
    Task<IReadOnlyList<DictionaryItemDto>> GetAsync(string kind, CancellationToken cancellationToken);
}

public interface IMappingAdminStore
{
    Task<IReadOnlyList<MappingAdminDto>> ListAsync(string? state, string? kind, CancellationToken cancellationToken);
    Task<MappingAdminDto> ConfirmAsync(Guid id, Guid? targetId, Guid reviewerId, CancellationToken cancellationToken);
    Task<MappingAdminDto> RejectAsync(Guid id, Guid reviewerId, CancellationToken cancellationToken);
}

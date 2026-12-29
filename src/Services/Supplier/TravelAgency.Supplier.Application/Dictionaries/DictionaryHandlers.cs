using MediatR;
using TravelAgency.Supplier.Application.Exceptions;
using TravelAgency.Supplier.Domain.Sources;
using TravelAgency.Shared.Contracts.Abstractions;

namespace TravelAgency.Supplier.Application.Dictionaries;

public sealed class GetDictionaryHandler(IDictionaryStore store) : IRequestHandler<GetDictionaryQuery, IReadOnlyList<DictionaryItemDto>>
{
    public Task<IReadOnlyList<DictionaryItemDto>> Handle(GetDictionaryQuery request, CancellationToken cancellationToken)
    {
        var kind = request.Kind?.Trim().ToLowerInvariant();
        if (kind is not (PublicDictionaryKinds.Countries or PublicDictionaryKinds.Resorts
            or PublicDictionaryKinds.DepartureCities or PublicDictionaryKinds.Meals))
            throw new AppValidationException("Неизвестный вид справочника.");

        return store.GetAsync(kind, cancellationToken);
    }
}

public sealed class ListMappingsHandler(IMappingAdminStore store) : IRequestHandler<ListMappingsQuery, IReadOnlyList<MappingAdminDto>>
{
    public Task<IReadOnlyList<MappingAdminDto>> Handle(ListMappingsQuery request, CancellationToken cancellationToken)
        => store.ListAsync(request.State, request.Kind, cancellationToken);
}

public sealed class ConfirmMappingHandler(IMappingAdminStore store, ICurrentUserService currentUser)
    : IRequestHandler<ConfirmMappingCommand, MappingAdminDto>
{
    public Task<MappingAdminDto> Handle(ConfirmMappingCommand request, CancellationToken cancellationToken)
        => store.ConfirmAsync(request.Id, request.TargetId, currentUser.UserId, cancellationToken);
}

public sealed class RejectMappingHandler(IMappingAdminStore store, ICurrentUserService currentUser)
    : IRequestHandler<RejectMappingCommand, MappingAdminDto>
{
    public Task<MappingAdminDto> Handle(RejectMappingCommand request, CancellationToken cancellationToken)
        => store.RejectAsync(request.Id, currentUser.UserId, cancellationToken);
}

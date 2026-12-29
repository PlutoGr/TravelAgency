namespace TravelAgency.Supplier.Application.Dictionaries;

public sealed record DictionaryItemDto(Guid Id, string Name, Guid? ParentId);

public sealed record MappingAdminDto(
    Guid Id,
    string Kind,
    string State,
    Guid SourceId,
    string SourceCode,
    string? SourceName,
    Guid? HotelId,
    Guid? TargetId,
    Guid? CandidateId,
    string? CandidateName,
    double? Score);

namespace TravelAgency.Media.Application.Interfaces;

/// <summary>Какие вложения уже есть в сообщениях чата. Недоступность Chat — исключение, уборка тогда ничего не удаляет.</summary>
public interface IChatAttachmentLookup
{
    Task<IReadOnlySet<Guid>> ListReferencedAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken ct);
}

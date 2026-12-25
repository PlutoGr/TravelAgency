namespace TravelAgency.Media.Application.Interfaces;

public interface IUnsentChatAttachmentCleanup
{
    /// <summary>Один проход: удаляет просроченные вложения чата, которые не попали ни в одно сообщение.</summary>
    Task CleanupExpiredAsync(CancellationToken ct);
}

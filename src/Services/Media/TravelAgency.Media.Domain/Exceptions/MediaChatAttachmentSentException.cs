namespace TravelAgency.Media.Domain.Exceptions;

/// <summary>Вложение чата уже есть в сообщении, удалять его через Media нельзя.</summary>
public sealed class MediaChatAttachmentSentException : Exception
{
    public MediaChatAttachmentSentException()
        : base("Вложение уже отправлено в сообщении и его нельзя удалить.")
    {
    }
}

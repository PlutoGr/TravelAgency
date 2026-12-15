namespace TravelAgency.Media.Domain.Exceptions;

/// <summary>Файл есть, но содержимое выдавать нельзя: проверка не закончена или файл заблокирован.</summary>
public sealed class MediaFileNotReadyException : Exception
{
    public MediaFileNotReadyException(Guid id)
        : base($"Media file '{id}' is not available.")
    {
        Id = id;
    }

    public Guid Id { get; }
}

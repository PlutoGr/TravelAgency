namespace TravelAgency.Media.Domain;

/// <summary>
/// Why a file was uploaded. Public tour URLs serve <see cref="TourImage"/>.
/// Public avatar URLs serve <see cref="Avatar"/>.
/// Public trip-photo URLs serve <see cref="TripPhoto"/>.
/// </summary>
public static class MediaPurposes
{
    public const string General = "general";
    public const string TourImage = "tour-image";
    public const string Avatar = "avatar";
    public const string TripPhoto = "trip-photo";

    /// <summary>Вложение чата. Любой тип, до выдачи лежит в карантине.</summary>
    public const string ChatAttachment = "chat-attachment";

    /// <summary>Публичное фото отеля. Загружается только внутренним методом gRPC.</summary>
    public const string HotelImage = "hotel-image";

    /// <summary>Владелец файлов hotel-image: внутренний вызывающий Supplier.</summary>
    public const string HotelImageOwnerId = "supplier";

    /// <summary>Ровно 10 МБ. Больше этого внутренняя загрузка hotel-image не принимает.</summary>
    public const long HotelImageMaxFileSizeBytes = 10_485_760;

    /// <summary>Ровно 25 МиБ. Больше этого загрузка вложения не принимает.</summary>
    public const long ChatAttachmentMaxFileSizeBytes = 25L * 1024 * 1024;

    /// <summary>Код пересобранной миниатюры ленты.</summary>
    public const string ChatPreviewSize = "feed";

    /// <summary>Код миниатюры ленты около 800 px для экранов высокой плотности.</summary>
    public const string ChatPreviewLargeSize = "feed-lg";

    public static bool IsTourImage(string? purpose) =>
        string.Equals(purpose, TourImage, StringComparison.OrdinalIgnoreCase);

    public static bool IsChatAttachment(string? purpose) =>
        string.Equals(purpose, ChatAttachment, StringComparison.OrdinalIgnoreCase);

    public static bool IsAvatar(string? purpose) =>
        string.Equals(purpose, Avatar, StringComparison.OrdinalIgnoreCase);

    public static bool IsTripPhoto(string? purpose) =>
        string.Equals(purpose, TripPhoto, StringComparison.OrdinalIgnoreCase);

    public static bool IsHotelImage(string? purpose) =>
        string.Equals(purpose, HotelImage, StringComparison.OrdinalIgnoreCase);
}

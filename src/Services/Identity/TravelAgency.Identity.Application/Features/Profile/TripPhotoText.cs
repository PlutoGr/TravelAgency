namespace TravelAgency.Identity.Application.Features.Profile;

public static class TripPhotoText
{
    public const string UploadFailed = "Не удалось загрузить фото. Попробуйте ещё раз.";
    public const string LimitReached = "Можно добавить не больше 6 фото.";
    public const string NotFound = "Снимок не найден.";
    public const string EmptyFile = "Подходят JPG, PNG или WebP.";
    public const string ContentMismatch = "Файл не похож на изображение. Подходят JPG, PNG или WebP.";
    public const string MediaContentMismatch = "File content does not match declared content type.";
    public const string MediaInvalidImage = "File is not a valid image.";
}

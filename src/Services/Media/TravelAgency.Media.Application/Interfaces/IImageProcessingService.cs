namespace TravelAgency.Media.Application.Interfaces;

public readonly record struct ImageDimensions(int Width, int Height);

public sealed record ResizedImage(Stream Content, int Width, int Height, string ContentType);

public interface IImageProcessingService
{
    bool IsImage(string contentType);
    Task<Stream> ResizeAsync(Stream source, int width, CancellationToken ct = default);
    Task<ImageDimensions> GetDimensionsAsync(Stream source, CancellationToken ct = default);

    /// <summary>
    /// Размеры после EXIF Orientation. Холст больше <paramref name="maxCanvasPixels"/> не декодируется.
    /// </summary>
    Task<ImageDimensions> GetOrientedDimensionsAsync(
        Stream source,
        long maxCanvasPixels,
        CancellationToken ct = default);

    /// <summary>
    /// Scales the image so its width is at most <paramref name="maxWidth"/>.
    /// Never enlarges. Aspect ratio is kept.
    /// </summary>
    Task<ResizedImage> ResizeWithinAsync(Stream source, int maxWidth, CancellationToken ct = default);

    /// <summary>
    /// Как <see cref="ResizeWithinAsync(Stream, int, CancellationToken)"/>, но до декодирования
    /// отсекает холст больше <paramref name="maxCanvasPixels"/> и читает один кадр в пределах ширины.
    /// </summary>
    Task<ResizedImage> ResizeWithinAsync(
        Stream source,
        int maxWidth,
        long maxCanvasPixels,
        CancellationToken ct = default);

    /// <summary>
    /// Center-crops to a square, resizes to <paramref name="sidePixels"/>, strips EXIF/IPTC/XMP, saves as JPEG.
    /// </summary>
    Task<ResizedImage> CreateSquareAvatarAsync(Stream source, int sidePixels, CancellationToken ct = default);

    /// <summary>
    /// Applies EXIF orientation, then saves the same pixels without EXIF, IPTC or XMP (including GPS).
    /// </summary>
    Task<ResizedImage> CopyWithoutMetadataAsync(Stream source, CancellationToken ct = default);
}

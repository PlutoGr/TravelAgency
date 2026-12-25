using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Processing;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Application.Settings;

namespace TravelAgency.Media.Infrastructure.Services;

public sealed class ImageProcessingService : IImageProcessingService
{
    private static readonly HashSet<string> ImageMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp", "image/gif"
    };

    private static readonly JpegEncoder AvatarJpegEncoder = new() { Quality = 85 };

    public bool IsImage(string contentType) =>
        ImageMimeTypes.Contains(contentType);

    public async Task<Stream> ResizeAsync(Stream source, int width, CancellationToken ct = default)
    {
        var image = await Image.LoadAsync(source, ct);
        var aspectRatio = (double)image.Height / image.Width;
        var height = (int)(width * aspectRatio);

        image.Mutate(x => x.Resize(width, height));

        var ms = new MemoryStream();
        await image.SaveAsJpegAsync(ms, ct);
        ms.Position = 0;
        return ms;
    }

    public async Task<ImageDimensions> GetDimensionsAsync(Stream source, CancellationToken ct = default)
    {
        if (source.CanSeek)
            source.Position = 0;

        var info = await Image.IdentifyAsync(source, ct);
        if (source.CanSeek)
            source.Position = 0;

        if (info is null || info.Width <= 0 || info.Height <= 0)
            throw new InvalidOperationException("Image format is not recognized.");

        return new ImageDimensions(info.Width, info.Height);
    }

    public async Task<ImageDimensions> GetOrientedDimensionsAsync(
        Stream source,
        long maxCanvasPixels,
        CancellationToken ct = default)
    {
        if (source.CanSeek)
            source.Position = 0;

        var info = await Image.IdentifyAsync(source, ct)
            ?? throw new InvalidOperationException("Image format is not recognized.");
        if (info.Width <= 0 || info.Height <= 0)
            throw new InvalidOperationException("Image dimensions are empty.");

        var pixels = (long)info.Width * info.Height;
        var limit = maxCanvasPixels > 0
            ? maxCanvasPixels
            : QuarantineScanSettings.DefaultMaxCanvasPixels;
        if (pixels > limit)
            throw new CanvasTooLargeException(pixels, limit);

        if (source.CanSeek)
            source.Position = 0;

        var (width, height) = OrientedSize(info);
        return new ImageDimensions(width, height);
    }

    public async Task<ResizedImage> ResizeWithinAsync(Stream source, int maxWidth, CancellationToken ct = default)
    {
        if (source.CanSeek)
            source.Position = 0;

        using var image = await Image.LoadAsync(source, ct);
        var (width, height) = PreviewSizer.FitWithin(image.Width, image.Height, maxWidth);
        if (width != image.Width || height != image.Height)
            image.Mutate(x => x.Resize(width, height));

        var format = image.Metadata.DecodedImageFormat
            ?? throw new InvalidOperationException("Image format is not recognized.");

        var ms = new MemoryStream();
        await image.SaveAsync(ms, format, ct);
        ms.Position = 0;
        return new ResizedImage(ms, width, height, format.DefaultMimeType);
    }

    public async Task<ResizedImage> ResizeWithinAsync(
        Stream source,
        int maxWidth,
        long maxCanvasPixels,
        CancellationToken ct = default)
    {
        if (source.CanSeek)
            source.Position = 0;

        var info = await Image.IdentifyAsync(source, ct)
            ?? throw new InvalidOperationException("Image format is not recognized.");
        var pixels = (long)info.Width * info.Height;
        var limit = maxCanvasPixels > 0
            ? maxCanvasPixels
            : QuarantineScanSettings.DefaultMaxCanvasPixels;
        if (pixels > limit)
            throw new CanvasTooLargeException(pixels, limit);

        if (source.CanSeek)
            source.Position = 0;

        // TargetSize считается по сторонам после EXIF: иначе поворот уменьшает итоговую ширину.
        var (orientedWidth, _) = OrientedSize(info);
        Size? target = null;
        if (maxWidth > 0 && orientedWidth > maxWidth)
        {
            var scale = maxWidth / (double)orientedWidth;
            target = new Size(
                Math.Max(1, (int)Math.Round(info.Width * scale, MidpointRounding.AwayFromZero)),
                Math.Max(1, (int)Math.Round(info.Height * scale, MidpointRounding.AwayFromZero)));
        }

        var options = new DecoderOptions
        {
            MaxFrames = 1,
            TargetSize = target
        };
        using var image = await Image.LoadAsync(options, source, ct);
        image.Mutate(x => x.AutoOrient());
        var (width, height) = PreviewSizer.FitWithin(image.Width, image.Height, maxWidth);
        if (width != image.Width || height != image.Height)
            image.Mutate(x => x.Resize(width, height));

        var format = image.Metadata.DecodedImageFormat
            ?? throw new InvalidOperationException("Image format is not recognized.");

        var ms = new MemoryStream();
        await image.SaveAsync(ms, format, ct);
        ms.Position = 0;
        return new ResizedImage(ms, width, height, format.DefaultMimeType);
    }

    public async Task<ResizedImage> CreateSquareAvatarAsync(Stream source, int sidePixels, CancellationToken ct = default)
    {
        if (source.CanSeek)
            source.Position = 0;

        using var image = await Image.LoadAsync(source, ct);
        // Apply EXIF orientation before crop so phone portraits are not sideways.
        image.Mutate(x => x.AutoOrient());

        var side = Math.Min(image.Width, image.Height);
        if (side <= 0)
            throw new InvalidOperationException("Image dimensions are empty.");

        var cropX = (image.Width - side) / 2;
        var cropY = (image.Height - side) / 2;
        image.Mutate(x =>
        {
            x.Crop(new Rectangle(cropX, cropY, side, side));
            if (side != sidePixels)
                x.Resize(sidePixels, sidePixels);
        });

        // Strip location and other metadata before save.
        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;

        var ms = new MemoryStream();
        await image.SaveAsJpegAsync(ms, AvatarJpegEncoder, ct);
        ms.Position = 0;
        return new ResizedImage(ms, sidePixels, sidePixels, "image/jpeg");
    }

    public async Task<ResizedImage> CopyWithoutMetadataAsync(Stream source, CancellationToken ct = default)
    {
        if (source.CanSeek)
            source.Position = 0;

        using var image = await Image.LoadAsync(source, ct);
        image.Mutate(x => x.AutoOrient());
        var width = image.Width;
        var height = image.Height;
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("Image dimensions are empty.");

        image.Metadata.ExifProfile = null;
        image.Metadata.IptcProfile = null;
        image.Metadata.XmpProfile = null;

        var format = image.Metadata.DecodedImageFormat
            ?? throw new InvalidOperationException("Image format is not recognized.");

        var ms = new MemoryStream();
        await image.SaveAsync(ms, format, ct);
        ms.Position = 0;
        return new ResizedImage(ms, width, height, format.DefaultMimeType);
    }

    private static (int Width, int Height) OrientedSize(ImageInfo info)
    {
        var width = info.Width;
        var height = info.Height;
        ushort orientation = 1;
        if (info.Metadata.ExifProfile is not null
            && info.Metadata.ExifProfile.TryGetValue(ExifTag.Orientation, out var orientationValue)
            && orientationValue.Value is ushort tagged)
            orientation = tagged;
        if (orientation is 5 or 6 or 7 or 8)
            (width, height) = (height, width);

        return (width, height);
    }
}

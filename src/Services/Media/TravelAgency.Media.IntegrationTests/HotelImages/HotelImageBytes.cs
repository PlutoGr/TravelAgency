using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace TravelAgency.Media.IntegrationTests.HotelImages;

internal static class HotelImageBytes
{
    public const int MediaMaxBytes = 10_485_760;

    public static byte[] Jpeg(int width = 640, int height = 360, byte seed = 1)
    {
        using var image = Solid(width, height, seed);
        using var buffer = new MemoryStream();
        image.SaveAsJpeg(buffer, new JpegEncoder { Quality = 80 });
        return buffer.ToArray();
    }

    public static byte[] Png(int width = 320, int height = 200, byte seed = 2)
    {
        using var image = Solid(width, height, seed);
        using var buffer = new MemoryStream();
        image.SaveAsPng(buffer);
        return buffer.ToArray();
    }

    public static byte[] Webp(int width = 320, int height = 200, byte seed = 3)
    {
        using var image = Solid(width, height, seed);
        using var buffer = new MemoryStream();
        image.SaveAsWebp(buffer, new WebpEncoder { Quality = 80 });
        return buffer.ToArray();
    }

    public static byte[] Gif(int width = 160, int height = 120, byte seed = 4)
    {
        using var image = Solid(width, height, seed);
        using var buffer = new MemoryStream();
        image.SaveAsGif(buffer, new GifEncoder());
        return buffer.ToArray();
    }

    public static byte[] JpegWithExif(byte seed = 9)
    {
        using var image = Solid(400, 240, seed);
        image.Metadata.ExifProfile = new ExifProfile();
        image.Metadata.ExifProfile.SetValue(ExifTag.Software, "hotel-image-test");
        using var buffer = new MemoryStream();
        image.SaveAsJpeg(buffer, new JpegEncoder { Quality = 80 });
        return buffer.ToArray();
    }

    public static byte[] JpegOfExactSize(int size, byte seed = 11)
    {
        var jpeg = Jpeg(800, 450, seed);
        if (jpeg.Length > size)
            throw new InvalidOperationException($"Базовый JPEG уже {jpeg.Length} байт.");

        var padded = new byte[size];
        Buffer.BlockCopy(jpeg, 0, padded, 0, jpeg.Length);
        // Хвост после EOI большинство декодеров игнорирует, ImageSharp читает кадр.
        for (var i = jpeg.Length; i < size; i++)
            padded[i] = 0x00;
        return padded;
    }

    public static byte[] Pdf() => "%PDF-1.4 hotel"u8.ToArray();

    public static byte[] CorruptJpeg() => [0xFF, 0xD8, 0xFF, 0x00, 0x11, 0x22, 0x33];

    private static Image<Rgba32> Solid(int width, int height, byte seed)
    {
        var image = new Image<Rgba32>(width, height);
        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    row[x] = new Rgba32(
                        (byte)(seed * 17 + x),
                        (byte)(seed * 31 + y),
                        (byte)(seed * 13 + x + y),
                        255);
                }
            }
        });
        return image;
    }
}

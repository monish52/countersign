using SkiaSharp;

namespace Countersign.Imaging;

/// <summary>Checks an uploaded file before anything opens it.</summary>
public static class Picture
{
    const long MaxPixels = 16_000_000; // a small file can unpack into gigabytes, so the size is read before the pixels are

    /// <summary>The file's real type, read from its bytes. Only types we serve back safely are accepted.</summary>
    public static string TypeOf(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("That file is not a picture.");
        MustFit(codec);
        return codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Webp => "image/webp",
            _ => throw new InvalidDataException("Use a PNG, JPEG or WebP picture."),
        };
    }

    /// <summary>The only way a picture from outside is opened, so the size check can't be forgotten.</summary>
    public static SKBitmap Open(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("That file is not a picture.");
        MustFit(codec);
        return SKBitmap.Decode(codec) ?? throw new InvalidDataException("That file is not a picture.");
    }

    static void MustFit(SKCodec codec)
    {
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
            throw new InvalidDataException("That picture is too large. Keep it under 16 megapixels.");
    }
}

using Countersign.Core;
using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace Countersign.Imaging;

/// <summary>What is printed on a sticker. People read the words; the software reads only the square code.</summary>
/// <param name="SignedBy">Written by pen across the edge once it is on the sheet. Not part of the print.</param>
public sealed record StickerFace(string Code, string Reading, string When, string Sample, long No, int Print, string? SignedBy = null)
{
    /// <summary>The sticker the box prints for a signed reading.</summary>
    public static StickerFace Of(BoxEvent e, int print, int decimals, DateTime local) =>
        new(
            StickerCode.For(e, print).ToString(),
            FormattableString.Invariant($"{e.Value?.ToString("F" + decimals, System.Globalization.CultureInfo.InvariantCulture)} {e.Unit}"),
            local.ToString("d MMM yyyy, HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            e.SampleId ?? "",
            e.Seq,
            print
        );
}

/// <summary>Draws stickers, alone or stuck on a sheet.</summary>
public static class StickerArt
{
    public const int Width = 560,
        Height = 92;
    const int Dot = 3;

    public static byte[] Draw(StickerFace s)
    {
        const int zoom = 2;
        using var surface = SKSurface.Create(new SKImageInfo(Width * zoom, Height * zoom));
        surface.Canvas.Scale(zoom);
        Draw(surface.Canvas, 0, 0, s);
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    public static void Draw(SKCanvas c, float x, float y, StickerFace s)
    {
        using var white = new SKPaint { Color = SKColors.White };
        using var edge = new SKPaint
        {
            Color = new(0xB9, 0xBF, 0xBC),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1,
            IsAntialias = true,
        };
        using var black = new SKPaint { Color = new(0x14, 0x14, 0x14), IsAntialias = true };
        c.DrawRect(x, y, Width, Height, white);
        c.DrawRect(x + 0.5f, y + 0.5f, Width - 1, Height - 1, edge);

        var code = new QRCodeWriter().encode(
            s.Code,
            BarcodeFormat.QR_CODE,
            0,
            0,
            new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0, [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M }
        );
        using (var dots = new SKPaint { Color = SKColors.Black, IsAntialias = false })
            for (var row = 0; row < code.Height; row++)
            for (var col = 0; col < code.Width; col++)
                if (code[col, row])
                    c.DrawRect(x + 9 + col * Dot, y + (Height - code.Height * Dot) / 2 + row * Dot, Dot, Dot, dots);

        using var big = new SKFont(Fonts.Mono, 36) { Embolden = true };
        using var small = new SKFont(Fonts.Mono, 18);
        c.DrawText(s.Reading, x + 104, y + 38, SKTextAlign.Left, big, black);
        c.DrawText($"{s.Sample}   {s.When}", x + 104, y + 62, SKTextAlign.Left, small, black);
        c.DrawText($"Sticker {s.No}" + (s.Print > 1 ? $"   COPY, print {s.Print}" : ""), x + 104, y + 82, SKTextAlign.Left, small, black);
    }
}

public sealed record FoundSticker(string Field, string Text, Area Box, bool Signed);

/// <summary>Looks for a square code in each row that a device can prove.</summary>
public static class StickerFinder
{
    /// <param name="where">Where each entry was found, as shares of the picture's width and height.</param>
    public static List<FoundSticker> Find(byte[] image, TestMethod method, IReadOnlyDictionary<string, Area> where)
    {
        using var bmp = SKBitmap.Decode(image) ?? throw new InvalidDataException("That file is not a picture.");
        var found = new List<FoundSticker>();
        foreach (var f in method.Fields.Where(f => f.Step is not null && f.Kind is FieldKind.Number or FieldKind.Count))
        {
            if (!where.TryGetValue(f.Key, out var b))
                continue;
            // A sticker is stuck on by hand, so look a little outside the box and along the whole row.
            float left = Math.Max(0, b.X - 0.03f),
                top = Math.Max(0, b.Y - b.H * 0.3f),
                right = Math.Min(1, b.X + 0.58f),
                bottom = Math.Min(1, b.Y + b.H * 1.3f);
            if (Decode(bmp, new(left * bmp.Width, top * bmp.Height, right * bmp.Width, bottom * bmp.Height)) is { } text)
                found.Add(
                    new(
                        f.Key,
                        text,
                        new(b.X, Math.Max(0, b.Y - b.H * 0.12f), Math.Min(1 - b.X, (float)StickerArt.Width / SheetLayout.Width + 0.02f), b.H * 1.24f),
                        InkAcrossEdge(bmp, b)
                    )
                );
        }
        return found;
    }

    /// <summary>Looks for blue pen on both sides of the sticker's right edge, so a signature beside it doesn't count.</summary>
    static bool InkAcrossEdge(SKBitmap bmp, Area b)
    {
        float k = bmp.Width / (float)SheetLayout.Width,
            edge = b.X * bmp.Width + (8 + StickerArt.Width) * k;
        int top = (int)Math.Max(0, (b.Y - b.H * 0.1f) * bmp.Height),
            bottom = (int)Math.Min(bmp.Height, (b.Y + b.H * 1.1f) * bmp.Height);
        int Ink(float from, float to)
        {
            var n = 0;
            for (var y = top; y < bottom; y++)
            for (var x = (int)Math.Max(0, from); x < Math.Min(bmp.Width, to); x++)
                if (bmp.GetPixel(x, y) is var p && p.Blue - p.Red > 45)
                    n++;
            return n;
        }
        return Ink(edge - 120 * k, edge - 12 * k) > 40 * k * k && Ink(edge + 12 * k, edge + 130 * k) > 40 * k * k;
    }

    static string? Decode(SKBitmap bmp, SKRect area)
    {
        var zoom = Math.Clamp(2400 / area.Width, 1, 3);
        int w = (int)(area.Width * zoom),
            h = (int)(area.Height * zoom);
        if (w < 40 || h < 40)
            return null;
        using var grey = new SKBitmap(new SKImageInfo(w, h, SKColorType.Gray8, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(grey))
        using (var picture = SKImage.FromBitmap(bmp))
            canvas.DrawImage(picture, area, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear));
        var bytes = new byte[w * h];
        for (var y = 0; y < h; y++)
            grey.GetPixelSpan().Slice(y * grey.RowBytes, w).CopyTo(bytes.AsSpan(y * w));
        var picked = new BinaryBitmap(new HybridBinarizer(new RGBLuminanceSource(bytes, w, h, RGBLuminanceSource.BitmapFormat.Gray8)));
        return new QRCodeReader().decode(picked, new Dictionary<DecodeHintType, object> { [DecodeHintType.TRY_HARDER] = true })?.Text;
    }
}

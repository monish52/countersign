using SkiaSharp;

namespace Countersign.Imaging;

/// <param name="Value">The number on the display, or null if it can't be read.</param>
/// <param name="Confidence">How sure the reader is of its least certain digit, from 0 to 1.</param>
public sealed record DisplayRead(double? Value, string Text, double Confidence);

/// <summary>
/// Reads the number on a machine's lit display from a photo, for machines with no way out. A small neural network reads each digit.
/// It knows one kind of display, the green one our practice camera draws. A person always confirms what it says.
/// </summary>
public sealed class DisplayReader(GlyphNet net)
{
    const string Allowed = "0123456789.-";

    public static DisplayReader Load() => new(GlyphNet.Load("display.bin"));

    public DisplayRead Read(byte[] photo)
    {
        using var bmp = Picture.Open(photo);
        using var ink = LitParts(bmp);
        var glyphs = Glyphs.Find(ink, new(0, 0, ink.Width, ink.Height));
        if (glyphs.Count is 0 or > 10)
            return new(null, "", 0);
        var text = "";
        var worst = 1.0;
        foreach (var g in glyphs)
        {
            var p = net.Predict(g.Pixels);
            var best = Allowed.MaxBy(ch => p[GlyphNet.Alphabet.IndexOf(ch)]);
            worst = Math.Min(worst, p[GlyphNet.Alphabet.IndexOf(best)]);
            text += best;
        }
        var ok = double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v);
        return new(ok ? v : null, text, ok ? Math.Round(worst, 2) : 0);
    }

    /// <summary>Keeps only the bright green digits, and draws them as blue ink, which is what the letter finder looks for.</summary>
    static SKBitmap LitParts(SKBitmap photo)
    {
        var to = new SKBitmap(new SKImageInfo(photo.Width, photo.Height, SKColorType.Bgra8888));
        var px = photo.Pixels;
        for (var i = 0; i < px.Length; i++)
        {
            var lit = Math.Clamp((px[i].Green - Math.Max(px[i].Blue, (byte)90) - 20) / 90f, 0, 1);
            px[i] = new((byte)(255 * (1 - lit)), 255, 255);
        }
        to.Pixels = px;
        return to;
    }
}

/// <summary>A made-up photo of a simple machine: a dark case, a lit number, and the slight tilt of a hand-held camera.</summary>
public static class DisplayCamera
{
    public static byte[] Shoot(string number, string unit, string label, int seed)
    {
        var rng = new Random(seed);
        using var s = SKSurface.Create(new SKImageInfo(900, 520));
        var c = s.Canvas;
        c.Clear(new SKColor(0xB9, 0xC1, 0xBC));
        c.RotateDegrees((float)(rng.NextDouble() * 3 - 1.5), 450, 260);
        using var body = new SKPaint { Color = new(0xE9, 0xED, 0xEA), IsAntialias = true };
        using var glass = new SKPaint { Color = new(0x14, 0x20, 0x1C), IsAntialias = true };
        using var lit = new SKPaint { Color = new(0xA8, 0xF0, 0x5E), IsAntialias = true };
        using var dim = new SKPaint { Color = new(0x6F, 0x86, 0x7B), IsAntialias = true };
        using var print = new SKPaint { Color = new(0x50, 0x60, 0x5A), IsAntialias = true };
        c.DrawRoundRect(70, 60, 760, 400, 34, 34, body);
        c.DrawRoundRect(120, 110, 660, 230, 16, 16, glass);
        using var digits = new SKFont(Fonts.Mono, 130);
        using var small = new SKFont(Fonts.Print, 34);
        c.DrawText(number, 600, 270, SKTextAlign.Right, digits, lit);
        c.DrawText(unit, 640, 270, SKTextAlign.Left, small, dim);
        c.DrawText(label, 120, 410, SKTextAlign.Left, small, print);
        using var img = s.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }
}

using SkiaSharp;

namespace Countersign.Imaging;

public sealed record PlateCount(bool PlateFound, int Colonies, List<Area> Where);

/// <summary>The practice camera. Draws a germ-test plate with a chosen number of colonies.</summary>
public static class PlateCamera
{
    public const int Size = 900;

    public static byte[] Shoot(int colonies, string stamp, int seed)
    {
        var rng = new Random(seed);
        using var s = SKSurface.Create(new SKImageInfo(Size, Size));
        var c = s.Canvas;
        c.Clear(new SKColor(0x23, 0x2A, 0x2C));
        using var rim = new SKPaint { Color = new(0xC4, 0xCB, 0xC6), IsAntialias = true };
        c.DrawCircle(450, 430, 372, rim);
        using var agar = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(new(400, 370), 420, [new(0xE7, 0xCF, 0x93), new(0xD3, 0xB4, 0x70)], SKShaderTileMode.Clamp),
        };
        c.DrawCircle(450, 430, 350, agar);

        var spots = new List<(float X, float Y, float R)>();
        for (var tries = 0; spots.Count < colonies && tries < 5000; tries++)
        {
            double a = rng.NextDouble() * Math.Tau,
                d = Math.Sqrt(rng.NextDouble()) * 295;
            float x = (float)(450 + Math.Cos(a) * d),
                y = (float)(430 + Math.Sin(a) * d),
                r = 9 + rng.Next(13);
            if (spots.Any(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y)) < p.R + r + 9))
                continue;
            spots.Add((x, y, r));
        }
        using var body = new SKPaint { Color = new(0xF7, 0xF4, 0xE8), IsAntialias = true };
        using var edge = new SKPaint
        {
            Color = new(0x9C, 0x7E, 0x45, 0x90),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2,
        };
        foreach (var (x, y, r) in spots)
        {
            c.DrawCircle(x, y, r, body);
            c.DrawCircle(x, y, r + 1, edge);
        }

        using var font = new SKFont(Fonts.Mono, 28);
        using var white = new SKPaint { Color = new(0xE6, 0xEC, 0xE8), IsAntialias = true };
        c.DrawText(stamp, 28, Size - 30, SKTextAlign.Left, font, white);
        using var img = s.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }
}

/// <summary>Burns the box's own clock into the picture before it is signed.</summary>
public static class PhotoStamp
{
    public static byte[] Add(byte[] photo, string text)
    {
        using var raw = Picture.Open(photo);
        // Every photo is stored and counted again at each check, so a phone's 12 megapixels would only cost time and space.
        var k = Math.Min(1f, 1600f / Math.Max(raw.Width, raw.Height));
        using var bmp = new SKBitmap(new SKImageInfo((int)(raw.Width * k), (int)(raw.Height * k)));
        using var c = new SKCanvas(bmp);
        using (var picture = SKImage.FromBitmap(raw))
            c.DrawImage(picture, new SKRect(0, 0, bmp.Width, bmp.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var size = bmp.Width / 32f;
        using var font = new SKFont(Fonts.Mono, size);
        using var band = new SKPaint { Color = new(0x16, 0x23, 0x1F) };
        using var white = new SKPaint { Color = new(0xE6, 0xEC, 0xE8), IsAntialias = true };
        c.DrawRect(0, bmp.Height - size * 2, bmp.Width, size * 2, band);
        c.DrawText(text, size, bmp.Height - size * 0.7f, SKTextAlign.Left, font, white);
        c.Flush();
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 88);
        return data.ToArray();
    }
}

/// <summary>Counts pale spots on a plate by grouping touching bright pixels. Plain image processing, so it runs offline.</summary>
public static class ColonyCounter
{
    public static PlateCount Count(byte[] photo)
    {
        using var raw = Picture.Open(photo);
        const int n = 450;
        using var bmp = raw.Resize(new SKImageInfo(n, n), new SKSamplingOptions(SKFilterMode.Linear));
        var px = bmp.Pixels;
        static bool Agar(SKColor p) => p.Red > 180 && p.Red - p.Blue > 55;
        static bool Pale(SKColor p) => p.Red > 225 && p.Blue > 195;

        var agar = px.Count(Agar);
        if (agar < n * n * 0.2)
            return new(false, 0, []);

        var seen = new bool[n * n];
        var where = new List<Area>();
        var stack = new Stack<int>();
        for (var i = 0; i < px.Length; i++)
        {
            if (seen[i] || !Pale(px[i]))
                continue;
            int minX = n,
                minY = n,
                maxX = 0,
                maxY = 0,
                area = 0;
            stack.Push(i);
            seen[i] = true;
            while (stack.TryPop(out var p))
            {
                int x = p % n,
                    y = p / n;
                area++;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
                foreach (var q in (ReadOnlySpan<int>)[x > 0 ? p - 1 : -1, x < n - 1 ? p + 1 : -1, p - n, p + n])
                    if (q >= 0 && q < px.Length && !seen[q] && Pale(px[q]))
                    {
                        seen[q] = true;
                        stack.Push(q);
                    }
            }
            float w = maxX - minX + 1,
                h = maxY - minY + 1;
            if (area < 25 || w / h is > 1.8f or < 0.55f)
                continue;
            where.Add(new((minX - 3f) / n, (minY - 3f) / n, (w + 6) / n, (h + 6) / n));
        }
        return new(true, where.Count, where);
    }
}

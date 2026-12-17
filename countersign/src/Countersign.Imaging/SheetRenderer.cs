using Countersign.Core;
using SkiaSharp;

namespace Countersign.Imaging;

public sealed record Area(float X, float Y, float W, float H);

/// <summary>Where each entry sits on the printed sheet. The printer, the reader and the screen all use this one layout.</summary>
public static class SheetLayout
{
    public const int Width = 1240;
    const float Left = 80,
        LabelW = 400,
        RowH = 104,
        Top = 330;

    public static int Height(TestMethod m) => (int)(Top + Rows(m).Count * RowH + 70);

    public static List<(FieldDef Main, FieldDef? Time)> Rows(TestMethod m)
    {
        var rows = new List<(FieldDef, FieldDef?)>();
        foreach (var f in m.Fields.Where(f => f.Kind != FieldKind.Time))
            rows.Add((f, f.Step is null ? null : m.Fields.FirstOrDefault(t => t.Kind == FieldKind.Time && t.Step == f.Step)));
        return rows;
    }

    public static Dictionary<string, Area> Boxes(TestMethod m)
    {
        var boxes = new Dictionary<string, Area>();
        var y = Top;
        foreach (var (main, time) in Rows(m))
        {
            var wide = time is null;
            boxes[main.Key] = new(Left + LabelW, y + 12, wide ? Width - Left * 2 - LabelW : 400, RowH - 24);
            if (time is not null)
                boxes[time.Key] = new(Left + LabelW + 480, y + 12, Width - Left * 2 - LabelW - 480, RowH - 24);
            y += RowH;
        }
        return boxes;
    }
}

/// <summary>Draws a lab sheet. With values it looks hand-filled; without them it is a blank form to print.</summary>
public static class SheetRenderer
{
    static readonly SKColor Paper = new(0xFB, 0xFA, 0xF5),
        Ink = new(0x1C, 0x2B, 0x28),
        Faint = new(0xC9, 0xCE, 0xC6),
        Pen = new(0x1B, 0x35, 0x8F);

    public static byte[] Draw(
        TestMethod m,
        string batch,
        string product,
        IReadOnlyDictionary<string, string?>? values,
        int seed = 1,
        string? smudge = null,
        IReadOnlyDictionary<string, StickerFace>? stickers = null
    )
    {
        var rng = new Random(seed);
        var h = SheetLayout.Height(m);
        using var surface = SKSurface.Create(new SKImageInfo(SheetLayout.Width, h));
        var c = surface.Canvas;
        c.Clear(Paper);

        using var line = new SKPaint
        {
            Color = Faint,
            StrokeWidth = 2,
            Style = SKPaintStyle.Stroke,
            IsAntialias = true,
        };
        using var ink = new SKPaint { Color = Ink, IsAntialias = true };
        using var pen = new SKPaint { Color = Pen, IsAntialias = true };
        using var title = new SKFont(Fonts.Print, 46) { Embolden = true };
        using var label = new SKFont(Fonts.Print, 28);
        using var small = new SKFont(Fonts.Print, 24);

        c.DrawText("Lab test sheet", 80, 110, SKTextAlign.Left, title, ink);
        c.DrawText(m.Name, 80, 160, SKTextAlign.Left, label, ink);
        c.DrawText($"Product: {product}", 80, 225, SKTextAlign.Left, small, ink);
        c.DrawText($"Batch: {batch}", 80, 262, SKTextAlign.Left, small, ink);
        c.DrawText($"Limit: {m.LimitText}", 660, 225, SKTextAlign.Left, small, ink);
        c.DrawText("Write in ink. Cross out mistakes once and sign.", 660, 262, SKTextAlign.Left, small, ink);

        var hand = Fonts.Hands[(uint)seed % Fonts.Hands.Length];
        var boxes = SheetLayout.Boxes(m);
        foreach (var (main, time) in SheetLayout.Rows(m))
        {
            var b = boxes[main.Key];
            c.DrawLine(80, b.Y - 12, SheetLayout.Width - 80, b.Y - 12, line);
            c.DrawText(main.Unit is null ? main.Label : $"{main.Label} ({main.Unit})", 80, b.Y + b.H / 2 + 10, SKTextAlign.Left, label, ink);
            if (stickers?.GetValueOrDefault(main.Key) is { } sticker) // it covers the number and the time
            {
                c.DrawRoundRect(b.X, b.Y, b.W, b.H, 6, 6, line);
                c.Save();
                c.RotateDegrees((float)(rng.NextDouble() * 1.6 - 0.8), b.X + 280, b.Y + 40);
                StickerArt.Draw(c, b.X + 4 + rng.Next(8), b.Y - 6 + rng.Next(4), sticker);
                c.Restore();
                if (sticker.SignedBy is { Length: > 0 } by) // half on the sticker, half on the paper
                {
                    using var font = new SKFont(hand, 32);
                    c.Save();
                    c.RotateDegrees(-7, b.X + 560, b.Y + 50);
                    c.DrawText(by, b.X + 568 - font.MeasureText(by) / 2, b.Y + 58, SKTextAlign.Left, font, pen);
                    c.Restore();
                }
                continue;
            }
            Entry(main.Key, b);
            if (time is null)
                continue;
            var t = boxes[time.Key];
            c.DrawText("at", t.X - 48, t.Y + t.H / 2 + 10, SKTextAlign.Left, small, ink);
            Entry(time.Key, t);
        }

        void Entry(string key, Area b)
        {
            c.DrawRoundRect(b.X, b.Y, b.W, b.H, 6, 6, line);
            if (values?.GetValueOrDefault(key) is not { Length: > 0 } text)
                return;
            using var font = new SKFont(hand, 46);
            while (text.Sum(ch => font.MeasureText(ch.ToString()) + 3) > b.W - 44 && font.Size > 18)
                font.Size -= 2;
            c.Save();
            c.RotateDegrees((float)(rng.NextDouble() * 1.2 - 0.6), b.X, b.Y);
            float x = b.X + 18 + rng.Next(14),
                y = b.Y + b.H / 2 + font.Size * 0.34f;
            foreach (var ch in text) // one letter at a time, so no two are quite alike
            {
                c.Save();
                c.RotateDegrees((float)(rng.NextDouble() * 6 - 3), x, y);
                c.DrawText(ch.ToString(), x, y + (float)(rng.NextDouble() * 4 - 2), SKTextAlign.Left, font, pen);
                c.Restore();
                x += font.MeasureText(ch.ToString()) + 3;
            }
            c.Restore();
            if (key != smudge)
                return;
            using var blot = new SKPaint
            {
                Color = Pen.WithAlpha(190),
                IsAntialias = true,
                StrokeWidth = 7,
                Style = SKPaintStyle.Stroke,
                StrokeCap = SKStrokeCap.Round,
            };
            c.DrawLine(b.X + 60, b.Y + b.H * 0.62f, b.X + 128, b.Y + b.H * 0.36f, blot);
        }

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}

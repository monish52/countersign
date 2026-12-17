using Countersign.Core;
using SkiaSharp;

namespace Countersign.Imaging;

public sealed record ReadEntry(string Key, string? Value, double Confidence);

/// <summary>
/// A small neural network that reads the sheet one letter at a time, on this machine, with no internet.
/// It works on flat scans of our own form. For photos of crumpled paper, use the Claude reader.
/// </summary>
public sealed class HandwritingReader(GlyphNet net)
{
    // Letters that look the same on their own. The entry's type decides which one it is.
    static readonly Dictionary<char, string> Twins = new()
    {
        ['0'] = "OoDQ",
        ['1'] = "lIi",
        ['2'] = "Zz",
        ['5'] = "Ss",
        ['6'] = "bG",
        ['8'] = "B",
        ['9'] = "gq",
        ['S'] = "s5",
        ['o'] = "O0",
        ['l'] = "I1",
        ['I'] = "l1",
    };

    public List<ReadEntry> Read(byte[] image, TestMethod method, IReadOnlyCollection<string> people)
    {
        using var bmp = Picture.Open(image);
        var scale = bmp.Width / (float)SheetLayout.Width;
        // Any other shape is not our form, and reading it would report every entry as blank.
        if (Math.Abs(bmp.Height / scale - SheetLayout.Height(method)) > SheetLayout.Height(method) * 0.03)
            throw new InvalidDataException("This isn't a flat scan of this test's form. The on-site reader can't read it.");
        var boxes = SheetLayout.Boxes(method);
        return [.. method.Fields.Select(f => ReadField(bmp, f, boxes[f.Key], scale, people))];
    }

    ReadEntry ReadField(SKBitmap bmp, FieldDef f, Area b, float scale, IReadOnlyCollection<string> people)
    {
        var glyphs = Glyphs.Find(bmp, new(b.X * scale, b.Y * scale, b.W * scale, b.H * scale));
        // The reader only sees blue pen. Black ink must not be taken for an empty box, so a person looks.
        if (glyphs.Count == 0)
            return new(f.Key, null, HasOtherInk(bmp, b, scale) ? 0.3 : 1);

        var allowed = f.Kind switch
        {
            FieldKind.Number => "0123456789.",
            FieldKind.Count => "0123456789",
            FieldKind.Time => "0123456789:",
            FieldKind.Code => "S-0123456789",
            _ => GlyphNet.Alphabet,
        };
        var text = "";
        var worst = 1.0;
        foreach (var g in glyphs)
        {
            var p = net.Predict(g.Pixels);
            var best = allowed.MaxBy(ch => p[GlyphNet.Alphabet.IndexOf(ch)]);
            var sure = p[GlyphNet.Alphabet.IndexOf(best)] + (Twins.GetValueOrDefault(best)?.Sum(t => p[GlyphNet.Alphabet.IndexOf(t)]) ?? 0);
            if (g.SpaceBefore && f.Kind is FieldKind.Person or FieldKind.Text && text.Length > 0)
                text += ' ';
            text += best;
            worst = Math.Min(worst, sure);
        }
        // A reason close to one the bench offers is that one, whatever happened to the dots on its i's.
        if (
            f.Kind == FieldKind.Text
            && Reasons.All.Select(r => (r, d: Distance(r.ToLowerInvariant(), text.ToLowerInvariant()))).MinBy(x => x.d) is var near
            && near.d <= near.r.Length / 3
        )
            return new(f.Key, near.r, Math.Round(1 - 0.5 * near.d / near.r.Length, 3));
        if (f.Kind != FieldKind.Person)
            return new(f.Key, text, Math.Round(Math.Min(1, worst), 3));

        // A signature is matched to the people who work here, so one wobbly letter doesn't matter.
        var (name, distance) = people.Select(p => (p, Distance(p.ToLowerInvariant(), text.ToLowerInvariant()))).MinBy(x => x.Item2);
        return distance <= name.Length / 3 ? new(f.Key, name, Math.Round(1 - 0.5 * distance / name.Length, 3)) : new(f.Key, text, 0.3);
    }

    static bool HasOtherInk(SKBitmap bmp, Area b, float scale)
    {
        int left = (int)((b.X + 8) * scale),
            right = Math.Min(bmp.Width, (int)((b.X + b.W - 8) * scale)),
            top = (int)((b.Y + 8) * scale),
            bottom = Math.Min(bmp.Height, (int)((b.Y + b.H - 8) * scale));
        var dark = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
            if (bmp.GetPixel(x, y) is var p && p.Red + p.Green + p.Blue < 330)
                dark++;
        return dark > 40 * scale * scale;
    }

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[^1];
    }
}

public sealed record Glyph(float[] Pixels, bool SpaceBefore);

/// <summary>Cuts an entry into single letters by following connected pen strokes.</summary>
public static class Glyphs
{
    public const int W = 16,
        H = 24,
        Inputs = W * H + 4;

    public static List<Glyph> Find(SKBitmap bmp, Area area)
    {
        int x0 = Math.Max(0, (int)area.X),
            y0 = Math.Max(0, (int)area.Y),
            w = Math.Min((int)area.W, bmp.Width - x0),
            h = Math.Min((int)area.H, bmp.Height - y0);
        var ink = new float[w * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var p = bmp.GetPixel(x0 + x, y0 + y);
            ink[y * w + x] = Math.Clamp((p.Blue - p.Red - 12) / 90f, 0, 1); // blue pen only, so printed lines vanish
        }

        var parts = Components(ink, w, h);
        if (parts.Count == 0)
            return [];
        parts.Sort((a, b) => a.Left.CompareTo(b.Left));
        var letters = new List<SKRectI>();
        foreach (var p in parts) // join dots to their letters: i, j and the colon
        {
            if (letters.Count > 0 && BelongTogether(letters[^1], p))
                letters[^1] = SKRectI.Union(letters[^1], p);
            else
                letters.Add(p);
        }
        int top = letters.Min(l => l.Top),
            bottom = letters.Max(l => l.Bottom);
        var list = new List<Glyph>();
        for (var i = 0; i < letters.Count; i++)
            list.Add(new(Normalise(ink, w, letters[i], top, bottom), i > 0 && letters[i].Left - letters[i - 1].Right > 0.28 * (bottom - top)));
        return list;
    }

    /// <summary>One mark above the other: the dot of an i, or the two dots of a colon. In slanted writing the dots don't quite line up.</summary>
    static bool BelongTogether(SKRectI a, SKRectI b)
    {
        var shared = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        var stacked = a.Bottom <= b.Top || b.Bottom <= a.Top;
        return shared > 0.5 * Math.Min(a.Width, b.Width) || (stacked && shared >= -2);
    }

    /// <summary>Shrinks a letter to a fixed size, and adds how tall, wide, high and low it sat on the line.</summary>
    public static float[] Normalise(float[] ink, int stride, SKRectI r, int top, int bottom)
    {
        var v = new float[Inputs];
        var k = Math.Min((W - 2f) / r.Width, (H - 2f) / r.Height);
        float ox = (W - r.Width * k) / 2,
            oy = (H - r.Height * k) / 2;
        for (var y = 0; y < H; y++)
        for (var x = 0; x < W; x++)
        {
            float sx = (x + 0.5f - ox) / k - 0.5f + r.Left,
                sy = (y + 0.5f - oy) / k - 0.5f + r.Top,
                sum = 0;
            var half = Math.Max(0.5f, 0.5f / k);
            var n = 0;
            for (var yy = (int)Math.Round(sy - half); yy <= (int)Math.Round(sy + half); yy++)
            for (var xx = (int)Math.Round(sx - half); xx <= (int)Math.Round(sx + half); xx++)
            {
                n++;
                if (xx >= r.Left && xx < r.Right && yy >= r.Top && yy < r.Bottom)
                    sum += ink[yy * stride + xx];
            }
            v[y * W + x] = sum / n;
        }
        float line = Math.Max(1, bottom - top);
        v[^4] = r.Height / line;
        v[^3] = Math.Min(2, r.Width / line);
        v[^2] = (r.Top - top) / line;
        v[^1] = (bottom - r.Bottom) / line;
        return v;
    }

    public static List<SKRectI> Components(float[] ink, int w, int h)
    {
        var seen = new bool[w * h];
        var found = new List<SKRectI>();
        var stack = new Stack<int>();
        for (var i = 0; i < ink.Length; i++)
        {
            if (seen[i] || ink[i] < 0.35f)
                continue;
            int l = w,
                t = h,
                r = 0,
                b = 0,
                area = 0;
            stack.Push(i);
            seen[i] = true;
            while (stack.TryPop(out var p))
            {
                int x = p % w,
                    y = p / w;
                area++;
                l = Math.Min(l, x);
                r = Math.Max(r, x);
                t = Math.Min(t, y);
                b = Math.Max(b, y);
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx,
                        ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h)
                        continue;
                    var q = ny * w + nx;
                    if (!seen[q] && ink[q] >= 0.35f)
                    {
                        seen[q] = true;
                        stack.Push(q);
                    }
                }
            }
            if (area >= 6)
                found.Add(new(l, t, r + 1, b + 1));
        }
        return found;
    }
}

/// <summary>One hidden layer, trained by tools/Countersign.Train. Small enough to read in one sitting.</summary>
public sealed class GlyphNet
{
    public const string Alphabet = "0123456789.:-ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    public const int Hidden = 160;
    public readonly float[] W1 = new float[Hidden * Glyphs.Inputs],
        B1 = new float[Hidden],
        W2 = new float[Alphabet.Length * Hidden],
        B2 = new float[Alphabet.Length];

    /// <param name="file">reader.bin for handwriting, display.bin for lit displays.</param>
    public static GlyphNet Load(string file = "reader.bin")
    {
        using var s = typeof(GlyphNet).Assembly.GetManifestResourceStream(file)
            ?? throw new FileNotFoundException($"{file} is missing. Run tools/Countersign.Train.");
        using var r = new BinaryReader(s);
        var net = new GlyphNet();
        foreach (var a in net.Parts)
            for (var i = 0; i < a.Length; i++)
                a[i] = (float)r.ReadHalf();
        return net;
    }

    public float[][] Parts => [W1, B1, W2, B2];

    public float[] Predict(float[] x) => Forward(x, new float[Hidden]);

    public float[] Forward(float[] x, float[] h)
    {
        for (var i = 0; i < Hidden; i++)
            h[i] = Math.Max(0, System.Numerics.Tensors.TensorPrimitives.Dot(W1.AsSpan(i * x.Length, x.Length), x) + B1[i]);
        var o = new float[Alphabet.Length];
        for (var i = 0; i < o.Length; i++)
            o[i] = System.Numerics.Tensors.TensorPrimitives.Dot(W2.AsSpan(i * Hidden, Hidden), h) + B2[i];
        var p = new float[o.Length];
        System.Numerics.Tensors.TensorPrimitives.SoftMax(o, p);
        return p;
    }
}

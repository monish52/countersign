// Trains the offline handwriting reader on letters drawn in several handwriting styles, then measures it
// on whole sheets it has never seen. Run from the countersign folder: dotnet run -c Release --project tools/Countersign.Train
// Add "display" at the end to train the reader of lit displays instead.
using System.Numerics.Tensors;
using Countersign.Core;
using Countersign.Imaging;
using SkiaSharp;

var rng = new Random(42);

// The two hands used on the practice sheets, and a third the sheets never use, so the network learns letters and not one font.
var display = args.Contains("display");
SKTypeface[] fonts = display ? [Fonts.Mono] : [.. Fonts.Hands, SKTypeface.FromFile("tools/Countersign.Train/Fonts/GochiHand.ttf")];
var samples = new List<(float[] X, int Y)>();
foreach (var font in fonts)
    for (var y = 0; y < GlyphNet.Alphabet.Length; y++)
    {
        var digit = y < (display ? 14 : 13);
        if (display && !"0123456789.-".Contains(GlyphNet.Alphabet[y]))
            continue;
        for (var n = 0; n < (digit ? 420 : 160); n++)
            if (Draw(font, GlyphNet.Alphabet[y]) is { } x)
                samples.Add((x, y));
    }
Console.WriteLine($"{samples.Count} letters drawn");

var net = new GlyphNet();
for (var i = 0; i < net.W1.Length; i++)
    net.W1[i] = Gauss() * 0.07f;
for (var i = 0; i < net.W2.Length; i++)
    net.W2[i] = Gauss() * 0.1f;
var speed = net.Parts.Select(p => new float[p.Length]).ToArray();
var grads = net.Parts.Select(p => new float[p.Length]).ToArray();
const int Batch = 32,
    Epochs = 14;
for (var epoch = 0; epoch < Epochs; epoch++)
{
    var order = samples.OrderBy(_ => rng.Next()).ToArray();
    var rate = 0.04f * (1 - epoch / (float)Epochs) + 0.002f;
    int right = 0;
    for (var start = 0; start + Batch <= order.Length; start += Batch)
    {
        foreach (var g in grads)
            Array.Clear(g);
        for (var i = start; i < start + Batch; i++)
        {
            var (x, y) = order[i];
            var h = new float[GlyphNet.Hidden];
            var p = net.Forward(x, h);
            if (Array.IndexOf(p, p.Max()) == y)
                right++;
            p[y] -= 1;
            var back = new float[GlyphNet.Hidden];
            for (var o = 0; o < p.Length; o++)
            {
                TensorPrimitives.MultiplyAdd(h, p[o], grads[2].AsSpan(o * h.Length, h.Length), grads[2].AsSpan(o * h.Length, h.Length));
                TensorPrimitives.MultiplyAdd(net.W2.AsSpan(o * h.Length, h.Length), p[o], back, back);
                grads[3][o] += p[o];
            }
            for (var j = 0; j < h.Length; j++)
            {
                if (h[j] <= 0)
                    continue;
                TensorPrimitives.MultiplyAdd(x, back[j], grads[0].AsSpan(j * x.Length, x.Length), grads[0].AsSpan(j * x.Length, x.Length));
                grads[1][j] += back[j];
            }
        }
        for (var k = 0; k < grads.Length; k++)
        {
            TensorPrimitives.Multiply(speed[k], 0.9f, speed[k]);
            TensorPrimitives.MultiplyAdd(grads[k], -rate / Batch, speed[k], speed[k]);
            TensorPrimitives.Add(net.Parts[k], speed[k], net.Parts[k]);
        }
    }
    Console.WriteLine($"round {epoch + 1}: {100.0 * right / order.Length:F2}%");
}
using (var w = new BinaryWriter(File.Create($"src/Countersign.Imaging/{(display ? "display" : "reader")}.bin")))
    foreach (var a in net.Parts)
    foreach (var v in a)
        w.Write((Half)v);

if (display)
{
    var eye = new DisplayReader(net);
    int right = 0,
        sureAndWrong = 0;
    for (var seed = 0; seed < 500; seed++)
    {
        var number = (rng.NextDouble() * 1400 - (seed % 9 == 0 ? 60 : 0)).ToString("F" + seed % 3, System.Globalization.CultureInfo.InvariantCulture);
        var r = eye.Read(DisplayCamera.Shoot(number, "uS/cm", "Meter", seed + 5000));
        if (r.Text == number)
            right++;
        else if (r.Confidence >= 0.85)
        {
            sureAndWrong++;
            Console.WriteLine($"  sure but wrong: {number} read as {r.Text} ({r.Confidence})");
        }
    }
    Console.WriteLine($"Displays right: {right}/500. Wrong without warning: {sureAndWrong}.");
    return;
}

// Whole sheets the network has not seen.
string[] people = ["Meera N", "Joseph T", "Kavya R", "Arjun S", "Farah A"];
var reader = new HandwritingReader(net);
int ok = 0,
    all = 0,
    wrongAndSure = 0,
    unsure = 0;
for (var seed = 1000; seed < 1100; seed++)
{
    var m = Methods.OnPaper[seed % 3];
    var values = m.Fields.ToDictionary(
        f => f.Key,
        f =>
            f.Kind switch
            {
                FieldKind.Number => (rng.NextDouble() * (f.Decimals == 4 ? 3 : 300)).ToString("F" + f.Decimals),
                FieldKind.Count => rng.Next(0, 60).ToString(),
                FieldKind.Time => $"{rng.Next(8, 19):00}:{rng.Next(60):00}",
                FieldKind.Code => $"S-{rng.Next(260000, 269999)}",
                FieldKind.Person => people[rng.Next(people.Length)],
                _ => (string?)null,
            }
    );
    foreach (var e in reader.Read(SheetRenderer.Draw(m, "B-1", "Test", values, seed), m, people))
    {
        all++;
        var good = e.Value == values[e.Key];
        if (good)
            ok++;
        if (e.Confidence < 0.85)
            unsure++;
        else if (!good)
        {
            wrongAndSure++;
            Console.WriteLine($"  sure but wrong: {values[e.Key]} read as {e.Value} ({e.Confidence})");
        }
    }
}
Console.WriteLine($"Entries right: {ok}/{all}. Sent to a person: {unsure}. Wrong without warning: {wrongAndSure}.");

float Gauss() => (float)(Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(Math.Tau * rng.NextDouble()));

float[]? Draw(SKTypeface font, char ch)
{
    const int S = 110;
    using var surface = SKSurface.Create(new SKImageInfo(S, S, SKColorType.Bgra8888));
    var c = surface.Canvas;
    c.Clear(SKColors.Black);
    using var f = new SKFont(font, 34 + rng.Next(22)) { Embolden = rng.Next(5) == 0 };
    using var p = new SKPaint { Color = SKColors.White, IsAntialias = true };
    c.Translate(35, 72);
    var tilt = display ? 0.35 : 1;
    c.RotateDegrees((float)((rng.NextDouble() * 14 - 7) * tilt));
    c.Skew((float)((rng.NextDouble() * 0.24 - 0.12) * tilt), 0);
    c.Scale((float)(0.88 + rng.NextDouble() * 0.24), 1);
    c.DrawText(ch.ToString(), 0, 0, SKTextAlign.Left, f, p);
    using var img = surface.Snapshot();
    using var bmp = SKBitmap.FromImage(img);
    var ink = bmp.Pixels.Select(q => Math.Clamp(q.Red / 255f * (float)(0.85 + 0.3 * rng.NextDouble()), 0, 1)).ToArray();
    var parts = Glyphs.Components(ink, S, S);
    if (parts.Count == 0)
        return null;
    var r = parts.Aggregate(SKRectI.Union);
    // Where the line of writing sits around this letter. It varies with the neighbours.
    f.MeasureText("0", out var cap);
    var top = Math.Min(r.Top, (int)(72 + cap.Top - rng.Next(6)));
    var bottom = Math.Max(r.Bottom, (int)(72 + cap.Bottom + (rng.Next(3) == 0 ? rng.Next(12) : rng.Next(4))));
    return Glyphs.Normalise(ink, S, r, top, bottom);
}

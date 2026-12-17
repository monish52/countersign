using System.Diagnostics;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Countersign.Core;
using Countersign.Imaging;
using SkiaSharp;

namespace Countersign.Server;

public sealed record EntryRead(string Key, string? Value, double Confidence, Area? Box);

public sealed record SheetRead(string Reader, long Ms, List<EntryRead> Entries, List<FoundSticker> Stickers, bool Flat)
{
    /// <param name="flat">A flat scan of our own form, where we know exactly where a sticker's edge is.</param>
    /// <summary>Square codes are read the same way whoever read the handwriting. An entry under a sticker is filled from the signed record later.</summary>
    public static SheetRead With(string reader, System.Diagnostics.Stopwatch clock, byte[] image, TestMethod m, List<EntryRead> entries, bool flat)
    {
        var stickers = StickerFinder.Find(image, m, entries.Where(e => e.Box is not null).ToDictionary(e => e.Key, e => e.Box!));
        foreach (var s in stickers)
        foreach (var f in m.Fields.Where(f => f.Key == s.Field || f.Kind == FieldKind.Time && f.Step == m.Field(s.Field).Step))
        {
            var i = entries.FindIndex(e => e.Key == f.Key);
            if (i >= 0)
                entries[i] = entries[i] with { Value = null, Confidence = 1, Box = s.Box };
        }
        return new(reader, clock.ElapsedMilliseconds, entries, stickers, flat);
    }
}

/// <summary>Turns a picture of a lab sheet into entries. It never judges them: the rules and the person do that.</summary>
public interface ISheetReader
{
    string Name { get; }
    Task<SheetRead> Read(byte[] image, TestMethod method, IReadOnlyCollection<string> people, CancellationToken ct);
}

/// <summary>Our own small network. Works offline on flat scans of our form.</summary>
public sealed class OfflineReader(HandwritingReader reader) : ISheetReader
{
    public string Name => "On-site reader";

    public Task<SheetRead> Read(byte[] image, TestMethod method, IReadOnlyCollection<string> people, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var boxes = SheetLayout.Boxes(method);
        float h = SheetLayout.Height(method);
        var entries = reader
            .Read(image, method, people)
            .Select(e => new EntryRead(
                e.Key,
                e.Value,
                e.Confidence,
                boxes[e.Key] is var b ? new Area(b.X / SheetLayout.Width, b.Y / h, b.W / SheetLayout.Width, b.H / h) : null
            ))
            .ToList();
        return Task.FromResult(SheetRead.With(Name, clock, image, method, entries, flat: true));
    }
}

/// <summary>Claude reads real photos: tilted, shadowed, crossed out. Used when an API key is set.</summary>
public sealed class ClaudeReader(AnthropicClient client) : ISheetReader
{
    public const string ModelId = "claude-opus-5-5";
    public string Name => "Claude";

    public async Task<SheetRead> Read(byte[] image, TestMethod method, IReadOnlyCollection<string> people, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var (bytes, w, h) = Fit(image);
        var fields = string.Join(
            '\n',
            method.Fields.Select(f =>
                $"- {f.Key}: \"{f.Label}\"{(f.Step is not null && f.Kind == FieldKind.Time ? $", the clock time written beside the {f.Step} entry" : "")}{(f.Unit is null ? "" : $", in {f.Unit}")}"
            )
        );
        var prompt = $"""
            This is a photo of a handwritten lab sheet for "{method.Name}". Copy what is written for each entry below. A printed sticker with a square code may cover an entry: copy its number, and give the sticker's box.

            {fields}

            The result is compared with instrument records to find mistakes, so copy exactly what the pen wrote, even if it looks wrong. Don't correct, round or complete anything. Use null for an empty entry. If an entry was crossed out and rewritten, copy the final version. Write times as HH:MM.
            Staff names that may appear: {string.Join(", ", people)}.
            Use confidence "low" whenever a character could be read two ways, so that a person checks it.
            Give each entry's box in absolute pixels of this {w} x {h} image.
            """;
        var schema = new Dictionary<string, JsonElement>
        {
            ["type"] = Json("object"),
            ["additionalProperties"] = Json(false),
            ["required"] = Json(new[] { "entries" }),
            ["properties"] = Json(
                new
                {
                    entries = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            additionalProperties = false,
                            required = new[] { "key", "value", "confidence", "x", "y", "width", "height" },
                            properties = new
                            {
                                key = new { type = "string", @enum = method.Fields.Select(f => f.Key).ToArray() },
                                value = new { type = new[] { "string", "null" } },
                                confidence = new { type = "string", @enum = new[] { "high", "medium", "low" } },
                                x = new { type = "number" },
                                y = new { type = "number" },
                                width = new { type = "number" },
                                height = new { type = "number" },
                            },
                        },
                    },
                }
            ),
        };

        var text = await ClaudeCall.Text(
            client,
            new MessageCreateParams
            {
                Model = ModelId,
                MaxTokens = 16000,
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.Low,
                    Format = new BetaJsonOutputFormat { Schema = schema },
                },
                Messages =
                [
                    new BetaUserMessageParam
                    {
                        Content = new List<BetaContentBlockParam>
                        {
                            new BetaImageBlockParam
                            {
                                Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(bytes), MediaType = MediaType.ImageJpeg },
                            },
                            new BetaTextBlockParam { Text = prompt },
                        },
                    },
                ],
            },
            ct
        );

        using var doc = JsonDocument.Parse(text);
        var got = doc
            .RootElement.GetProperty("entries")
            .EnumerateArray()
            .GroupBy(e => e.GetProperty("key").GetString()!)
            .ToDictionary(g => g.Key, g => g.First());
        var entries = method
            .Fields.Select(f =>
            {
                if (!got.TryGetValue(f.Key, out var e))
                    return new EntryRead(f.Key, null, 0.3, null);
                float N(string k) => (float)e.GetProperty(k).GetDouble();
                var sure = e.GetProperty("confidence").GetString() switch
                {
                    "high" => 0.98,
                    "medium" => 0.8,
                    _ => 0.4,
                };
                return new EntryRead(f.Key, e.GetProperty("value").GetString(), sure, new Area(N("x") / w, N("y") / h, N("width") / w, N("height") / h));
            })
            .ToList();
        return SheetRead.With(Name, clock, bytes, method, entries, flat: false);
    }

    static JsonElement Json(object v) => JsonSerializer.SerializeToElement(v);

    /// <summary>Keeps the photo under the model's size limit, so the boxes it returns line up with what we sent.</summary>
    static (byte[] Bytes, int W, int H) Fit(byte[] image)
    {
        using var bmp = SKBitmap.Decode(image) ?? throw new InvalidDataException("That file is not a picture.");
        var k = Math.Min(1.0, 1700.0 / Math.Max(bmp.Width, bmp.Height));
        int w = (int)(bmp.Width * k),
            h = (int)(bmp.Height * k);
        using var small = bmp.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var data = small.Encode(SKEncodedImageFormat.Jpeg, 92);
        return (data.ToArray(), w, h);
    }
}

public static class ClaudeCall
{
    public static async Task<string> Text(AnthropicClient client, MessageCreateParams request, CancellationToken ct)
    {
        var reply = await client.Beta.Messages.Create(request, cancellationToken: ct);
        if (reply.StopReason?.Raw() == "refusal")
            throw new InvalidOperationException("Claude declined this request.");
        if (reply.StopReason?.Raw() == "max_tokens")
            throw new InvalidOperationException("Claude's answer was cut off.");
        return string.Concat(reply.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
    }
}

/// <summary>Uses Claude when it is set up and falls back to the on-site reader if the call fails.</summary>
public sealed class ReaderChoice(OfflineReader offline, ClaudeReader? claude, ILogger<ReaderChoice> log)
{
    public bool ClaudeReady => claude is not null;

    public async Task<SheetRead> Read(string? want, byte[] image, TestMethod m, IReadOnlyCollection<string> people, CancellationToken ct)
    {
        if (claude is not null && want != "onsite")
        {
            try
            {
                return await claude.Read(image, m, people, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Claude could not read the sheet. Using the on-site reader.");
            }
        }
        return await offline.Read(image, m, people, ct);
    }
}

using Countersign.Core;
using Countersign.Imaging;
using SkiaSharp;

namespace Countersign.Tests;

public class StickerTests
{
    static BoxEvent Reading(long seq, string step, double value)
    {
        var e = new BoxEvent
        {
            BoxId = "BOX-01",
            Seq = seq,
            Type = EventTypes.Weight,
            SampleId = "S-1",
            Step = step,
            Value = value,
            Unit = "g",
        };
        e.Hash = EventChain.HashOf(e);
        return e;
    }

    [Fact]
    public void A_code_survives_the_round_trip_and_fits_only_its_own_record()
    {
        var e = Reading(48213, "after", 1.9725);
        var code = StickerCode.Parse(StickerCode.For(e, 2).ToString())!;
        Assert.Equal((48213L, 2), (code.Seq, code.Print));
        Assert.True(code.Fits(e));
        Assert.False(code.Fits(Reading(48213, "after", 1.9726)));
        Assert.Null(StickerCode.Parse("https://example.com"));
    }

    /// <summary>Thirty sheets, each with two crooked stickers, saved the way a scanner would save them.</summary>
    [Fact]
    public void Stickers_on_a_flat_scan_are_read()
    {
        var m = Methods.Water;
        float w = SheetLayout.Width,
            h = SheetLayout.Height(m);
        var where = SheetLayout.Boxes(m).ToDictionary(b => b.Key, b => new Area(b.Value.X / w, b.Value.Y / h, b.Value.W / w, b.Value.H / h));
        for (var seed = 1; seed <= 30; seed++)
        {
            BoxEvent before = Reading(100 + seed, "before", 2.01),
                after = Reading(40_000 + seed, "after", 1.97);
            var png = SheetRenderer.Draw(
                m,
                "B-1",
                "Tablets",
                new Dictionary<string, string?> { ["sample"] = "S-1" },
                seed,
                null,
                new Dictionary<string, StickerFace>
                {
                    ["before"] = StickerFace.Of(before, 1, 4, DateTime.Now) with { SignedBy = seed % 2 == 0 ? "Meera N 16/12/26" : "Joseph T 16/12/26" },
                    ["after"] = StickerFace.Of(after, 1, 4, DateTime.Now),
                }
            );
            using var bmp = SKBitmap.Decode(png);
            using var img = SKImage.FromBitmap(bmp);
            var found = StickerFinder.Find(img.Encode(SKEncodedImageFormat.Jpeg, 70).ToArray(), m, where);
            Assert.Equal([StickerCode.For(before, 1).ToString(), StickerCode.For(after, 1).ToString()], found.Select(f => f.Text));
            Assert.Equal([true, false], found.Select(f => f.Signed));
        }
    }

    /// <summary>An honest reason has to survive the reader, or an honest person looks like a cheat.</summary>
    [Fact]
    public void Every_reason_the_bench_offers_is_read_back()
    {
        var reader = new HandwritingReader(GlyphNet.Load());
        foreach (var reason in Reasons.All)
            for (var seed = 1; seed <= 10; seed++)
            {
                var sheet = SheetRenderer.Draw(Methods.Water, "B-1", "Tablets", new Dictionary<string, string?> { ["remarks"] = reason }, seed);
                Assert.Equal(reason, reader.Read(sheet, Methods.Water, []).Single(e => e.Key == "remarks").Value);
            }
    }

    [Fact]
    public void A_sheet_without_stickers_finds_none()
    {
        var m = Methods.Strength;
        float w = SheetLayout.Width,
            h = SheetLayout.Height(m);
        var png = SheetRenderer.Draw(
            m,
            "B-1",
            "Tablets",
            new Dictionary<string, string?>
            {
                ["std"] = "50.12",
                ["smp"] = "250.35",
                ["result"] = "99.6",
            }
        );
        Assert.Empty(
            StickerFinder.Find(png, m, SheetLayout.Boxes(m).ToDictionary(b => b.Key, b => new Area(b.Value.X / w, b.Value.Y / h, b.Value.W / w, b.Value.H / h)))
        );
    }
}

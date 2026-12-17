using System.Security.Cryptography;
using Countersign.Core;
using Countersign.Imaging;

namespace Countersign.Tests;

public class EvidenceTests
{
    static (List<BoxEvent> Log, ECDsa Key) FiveRecords()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var box = new BoxLog("BOX-01", key);
        return ([.. Enumerable.Range(1, 5).Select(i => box.Record(EventTypes.Weight, 1000 * i, "S-1", "std", 50 + i / 100.0, "mg"))], key);
    }

    [Fact]
    public void An_untouched_log_verifies()
    {
        var (log, key) = FiveRecords();
        Assert.Empty(EventChain.Verify(log, key));
    }

    [Fact]
    public void Editing_a_number_is_noticed_even_if_the_hash_is_fixed_up()
    {
        var (log, key) = FiveRecords();
        log[2].Value = 99;
        Assert.Contains(EventChain.Verify(log, key), p => p is { Kind: ChainProblemKind.Edited, Seq: 3 });
        log[2].Hash = EventChain.HashOf(log[2]); // a careful cheat repairs the hash, but can't sign
        var problems = EventChain.Verify(log, key);
        Assert.Contains(problems, p => p is { Kind: ChainProblemKind.Edited, Seq: 3 });
        Assert.Contains(problems, p => p is { Kind: ChainProblemKind.Broken, Seq: 4 });
    }

    [Fact]
    public void Deleting_a_record_is_noticed()
    {
        var (log, key) = FiveRecords();
        log.RemoveAt(2);
        Assert.Equal((ChainProblemKind.Missing, 3L), Assert.Single(EventChain.Verify(log, key)) is var p ? (p.Kind, p.Seq) : default);
    }

    [Fact]
    public void Another_boxs_key_cannot_sign_for_this_one()
    {
        var (log, _) = FiveRecords();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(5, EventChain.Verify(log, other).Count);
    }

    [Theory]
    [InlineData("S S      50.12 mg", true, 50.12, "mg")]
    [InlineData("S D     250.3 mg", false, 250.3, "mg")]
    [InlineData("S S     -0.0003 g", true, -0.0003, "g")]
    public void Scale_text_is_understood(string line, bool stable, double value, string unit) =>
        Assert.Equal(new ScaleLine(stable, value, unit), ScaleProtocol.Parse(line));

    [Theory]
    [InlineData("S I")] // "busy, no weight now"
    [InlineData("S +")] // overloaded
    [InlineData("ES")] // error
    [InlineData("")]
    public void Scale_text_that_is_not_a_weight_is_ignored(string line) => Assert.Null(ScaleProtocol.Parse(line));

    [Fact]
    public void Colonies_are_counted()
    {
        for (var n = 0; n <= 30; n++)
        {
            var count = ColonyCounter.Count(PlateCamera.Shoot(n, "test", n + 90));
            Assert.True(count.PlateFound);
            Assert.Equal(n, count.Colonies);
        }
    }

    [Fact]
    public void Stamping_a_photo_does_not_change_the_count() =>
        Assert.Equal(12, ColonyCounter.Count(PhotoStamp.Add(PlateCamera.Shoot(12, "", 4), "S-1 2026-12-16 10:00 BOX-01")).Colonies);

    [Fact]
    public void A_picture_of_something_else_is_not_counted()
    {
        var sheet = SheetRenderer.Draw(Methods.Germs, "B", "P", null);
        Assert.False(ColonyCounter.Count(sheet).PlateFound);
    }

    [Fact]
    public void The_offline_reader_reads_a_sheet_and_doubts_a_smudge()
    {
        var reader = new HandwritingReader(GlyphNet.Load());
        Dictionary<string, string?> v = new()
        {
            ["sample"] = "S-261207",
            ["std"] = "50.12",
            ["std_time"] = "10:42",
            ["smp"] = "250.35",
            ["smp_time"] = "10:47",
            ["result"] = "99.6",
            ["result_time"] = "11:20",
            ["analyst"] = "Meera N",
            ["checker"] = null,
        };
        string[] people = ["Meera N", "Joseph T"];
        var clean = reader.Read(SheetRenderer.Draw(Methods.Strength, "B", "P", v, 5), Methods.Strength, people);
        Assert.All(clean, e => Assert.Equal(v.GetValueOrDefault(e.Key), e.Value));
        Assert.All(clean, e => Assert.True(e.Confidence > 0.85));

        var smudged = reader.Read(SheetRenderer.Draw(Methods.Strength, "B", "P", v, 5, "smp"), Methods.Strength, people);
        Assert.True(smudged.First(e => e.Key == "smp").Confidence < 0.85);
    }

    [Fact]
    public void A_name_that_could_blur_the_signed_text_is_refused()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var box = new BoxLog("BOX-01", key);
        Assert.Throws<ArgumentException>(() => box.Record(EventTypes.Scan, 1, "S-1|std", null));
        Assert.Throws<ArgumentException>(() => box.Record(EventTypes.Weight, 1, "S-1", "std", double.NaN, "mg"));
        Assert.Equal(0, box.LastSeq);
    }

    [Fact]
    public void A_picture_that_is_not_our_form_is_refused_instead_of_read_as_blank()
    {
        var reader = new HandwritingReader(GlyphNet.Load());
        Assert.Throws<InvalidDataException>(() => reader.Read(PlateCamera.Shoot(3, "", 1), Methods.Strength, ["Meera N"]));
    }

    [Fact]
    public void Black_ink_is_doubted_and_not_called_blank()
    {
        using var bmp = SkiaSharp.SKBitmap.Decode(SheetRenderer.Draw(Methods.Strength, "B", "P", null));
        var b = SheetLayout.Boxes(Methods.Strength)["smp"];
        using (var c = new SkiaSharp.SKCanvas(bmp))
        using (var font = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.Default, 46))
        using (var black = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black, IsAntialias = true })
            c.DrawText("250.35", b.X + 20, b.Y + 55, SkiaSharp.SKTextAlign.Left, font, black);
        using var png = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        var read = new HandwritingReader(GlyphNet.Load()).Read(png.ToArray(), Methods.Strength, ["Meera N"]);
        Assert.True(read.First(e => e.Key == "smp").Confidence < 0.85);
        Assert.Equal(1, read.First(e => e.Key == "std").Confidence); // truly empty
    }
}

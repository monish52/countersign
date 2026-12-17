using Countersign.Core;

namespace Countersign.Tests;

/// <summary>Tests done without paper. The readings come from the machines, and a person may only say which ones don't count.</summary>
public class DirectCheckerTests
{
    long seq;

    BoxEvent Saw(string type, string step, double? value = null, string? unit = null) =>
        new()
        {
            BoxId = "BOX-01",
            Seq = ++seq,
            Type = type,
            At = 1_000 * 60 * seq,
            SampleId = "S-1",
            Step = step,
            Value = value,
            Unit = unit,
        };

    static DirectResult Check(TestMethod m, BoxEvent[] events, SetAside[]? notUsed = null, TypedIn[]? typed = null) =>
        DirectChecker.Check(new("S-1", m, events, notUsed ?? [], typed ?? [], ms => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime));

    static SetAside Not(BoxEvent e, string why) => new(RecordRef.Of(e), why, "Meera N");

    [Fact]
    public void Honest_work_raises_nothing_and_the_result_is_worked_out()
    {
        var r = Check(
            Methods.Water,
            [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.Weight, "before", 2.0092, "g"), Saw(EventTypes.Weight, "after", 1.9611, "g")]
        );
        Assert.Empty(r.Findings);
        Assert.Empty(r.Missing);
        Assert.Equal(2.39, r.Result);
    }

    [Fact]
    public void A_step_with_no_reading_is_named_as_missing()
    {
        var r = Check(Methods.Water, [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.Weight, "before", 2.0092, "g")]);
        Assert.Equal("after", Assert.Single(r.Missing).Key);
        Assert.Null(r.Result);
    }

    [Fact]
    public void A_reading_left_out_in_silence_is_always_reported()
    {
        var first = Saw(EventTypes.Weight, "before", 1.8892, "g");
        var r = Check(
            Methods.Water,
            [Saw(EventTypes.Scan, "scan"), first, Saw(EventTypes.Weight, "before", 2.0092, "g"), Saw(EventTypes.Weight, "after", 1.9611, "g")]
        );
        var f = Assert.Single(r.Findings);
        Assert.Equal((Rules.UnreportedRepeat, Severity.Critical), (f.Rule, f.Severity));
        Assert.Equal([RecordRef.Of(first)], f.Events);
        Assert.Equal(2.0092, r.Used["before"].Value); // the newest one counts
    }

    [Fact]
    public void A_reason_makes_it_a_small_matter_and_the_officer_still_sees_it()
    {
        var spilled = Saw(EventTypes.Weight, "before", 1.9900, "g");
        var r = Check(
            Methods.Water,
            [Saw(EventTypes.Scan, "scan"), spilled, Saw(EventTypes.Weight, "before", 2.0092, "g"), Saw(EventTypes.Weight, "after", 1.9611, "g")],
            [Not(spilled, "Spilled some powder")]
        );
        var f = Assert.Single(r.Findings);
        Assert.Equal(Severity.Minor, f.Severity);
        Assert.Contains("Spilled some powder", f.Detail);
    }

    [Fact]
    public void A_reason_never_hides_a_reading_that_would_have_failed()
    {
        var bad = Saw(EventTypes.Run, "run", 95.7, "%");
        BoxEvent[] events =
        [
            Saw(EventTypes.Scan, "scan"),
            Saw(EventTypes.Weight, "std", 50.12, "mg"),
            Saw(EventTypes.Weight, "smp", 250.35, "mg"),
            bad,
            Saw(EventTypes.Run, "run", 99.6, "%"),
        ];
        var f = Assert.Single(Check(Methods.Strength, events, [Not(bad, "Machine was cold")]).Findings);
        Assert.Equal((Severity.Critical, "The reading that was left out would have failed"), (f.Severity, f.Title));
    }

    [Fact]
    public void It_also_works_out_a_failure_that_only_shows_in_the_sum()
    {
        var wet = Saw(EventTypes.Weight, "after", 1.9300, "g"); // 3.94 % water, over the limit of 3
        BoxEvent[] events = [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.Weight, "before", 2.0092, "g"), wet, Saw(EventTypes.Weight, "after", 1.9611, "g")];
        Assert.Equal(Severity.Critical, Assert.Single(Check(Methods.Water, events, [Not(wet, "Spilled")]).Findings).Severity);
    }

    [Fact]
    public void Setting_the_newest_aside_brings_the_older_one_back()
    {
        var good = Saw(EventTypes.Weight, "before", 2.0092, "g");
        var slip = Saw(EventTypes.Weight, "before", 2.5000, "g");
        var r = Check(Methods.Water, [Saw(EventTypes.Scan, "scan"), good, slip, Saw(EventTypes.Weight, "after", 1.9611, "g")], [Not(slip, "Wrong dish")]);
        Assert.Equal((good, 2.39), (r.Used["before"], r.Result));
    }

    [Fact]
    public void A_weight_that_was_only_looked_at_is_reported_until_it_is_explained()
    {
        var looked = Saw(EventTypes.WeightUnsaved, "before", 2.1100, "g");
        BoxEvent[] events = [Saw(EventTypes.Scan, "scan"), looked, Saw(EventTypes.Weight, "before", 2.0092, "g"), Saw(EventTypes.Weight, "after", 1.9611, "g")];
        var silent = Assert.Single(Check(Methods.Water, events).Findings);
        Assert.Equal((Rules.UnsavedWeighing, Severity.Critical), (silent.Rule, silent.Severity));
    }

    [Fact]
    public void A_typed_number_counts_but_is_marked_as_unproven()
    {
        var r = Check(Methods.Water, [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.Weight, "before", 2.0092, "g")], typed: [new("after", 1.9611, "Meera N")]);
        Assert.Equal((2.39, Rules.TypedByHand), (r.Result, Assert.Single(r.Findings).Rule));
        Assert.Empty(r.Missing);
    }

    [Fact]
    public void A_machine_reading_beats_a_typed_one()
    {
        BoxEvent[] events = [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.Weight, "before", 2.0092, "g"), Saw(EventTypes.Weight, "after", 1.9611, "g")];
        var r = Check(Methods.Water, events, typed: [new("after", 1.5, "Meera N")]);
        Assert.Equal(2.39, r.Result);
        Assert.Empty(r.Findings);
    }

    [Fact]
    public void A_result_outside_the_limit_and_a_missing_scan_are_both_reported()
    {
        var r = Check(Methods.Water, [Saw(EventTypes.Weight, "before", 2.0, "g"), Saw(EventTypes.Weight, "after", 1.9, "g")]);
        Assert.Equal([Rules.OutsideLimit, Rules.NeverScanned], r.Findings.Select(f => f.Rule));
    }
}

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

    // ---- A plate's journey: label, room, air, incubator, count

    const long Hour = 3_600_000;

    static BoxEvent At(double hour, string type, string? step, double? value = null, string? unit = null, long seq = 0) =>
        new()
        {
            BoxId = "BOX-01",
            Seq = seq == 0 ? (long)(hour * 10) + 1 : seq,
            Type = type,
            At = (long)(hour * Hour) + Hour,
            SampleId = step is null ? null : "S-1",
            Step = step,
            Value = value,
            Unit = unit,
        };

    /// <summary>An honest plate: collected, warmed for three days, then counted.</summary>
    static List<BoxEvent> Plate(double countedAfter = 72, double spots = 3) =>
        [
            At(0, EventTypes.PlateLabel, "label"),
            At(0.5, EventTypes.Scan, "collect"),
            At(0.6, EventTypes.Run, "air", 1000, "L"),
            At(1, EventTypes.Scan, "warm"),
            At(1 + countedAfter, EventTypes.Photo, "plate", spots, "spots"),
        ];

    static List<BoxEvent> Heat(double degrees = 32.4) =>
        [.. Enumerable.Range(0, 20).Select(i => At(1 + i * 4, EventTypes.Temperature, null, degrees, "°C", 1000 + i))];

    static DirectResult CheckPlate(List<BoxEvent> events, List<BoxEvent>? heat = null, TypedIn[]? typed = null) =>
        DirectChecker.Check(
            new("S-1", Methods.AirPlate, events, [], typed ?? [], ms => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime, heat ?? Heat())
        );

    [Fact]
    public void An_honest_plate_raises_nothing()
    {
        var r = CheckPlate(Plate());
        Assert.Empty(r.Findings);
        Assert.Equal(3, r.Result);
    }

    [Fact]
    public void The_air_drawn_is_always_part_of_the_sum()
    {
        var events = Plate(spots: 6);
        events[2].Value = 500; // half the air, so twice as many germs for each litre
        var r = CheckPlate(events);
        Assert.Equal(12, r.Result);
        Assert.Equal(Rules.OutsideLimit, Assert.Single(r.Findings).Rule);
    }

    [Fact]
    public void A_count_for_a_plate_nobody_collected_is_caught()
    {
        // What a regulator found: logged, counted, and never collected.
        var r = CheckPlate([At(0, EventTypes.PlateLabel, "label")], typed: [new("air", 1000, "Meera N"), new("plate", 2, "Meera N")]);
        var critical = r.Findings.Where(f => f.Severity == Severity.Critical).Select(f => f.Title).ToList();
        Assert.Equal(["This plate was never collected", "This plate never went into the incubator"], critical);
        Assert.Equal(2, r.Findings.Count(f => f.Rule == Rules.TypedByHand));
    }

    [Theory]
    [InlineData(47, true)]
    [InlineData(48, false)]
    public void A_plate_counted_before_two_days_is_too_soon(double hours, bool tooSoon) =>
        Assert.Equal(tooSoon, CheckPlate(Plate(hours)).Findings.Any(f => f.Rule == Rules.CountedTooSoon));

    [Theory]
    [InlineData(29.9, "The incubator was too cold")]
    [InlineData(35.1, "The incubator was too hot")]
    [InlineData(30, null)]
    [InlineData(35, null)]
    public void One_bad_temperature_is_enough(double degrees, string? title)
    {
        var heat = Heat();
        heat[5].Value = degrees;
        Assert.Equal(title, CheckPlate(Plate(), heat).Findings.FirstOrDefault()?.Title);
    }

    [Fact]
    public void Heat_from_before_the_plate_went_in_does_not_count()
    {
        var early = At(0.2, EventTypes.Temperature, null, 12, "°C", 999);
        Assert.Empty(CheckPlate(Plate(), [early, .. Heat()]).Findings);
    }

    [Fact]
    public void An_incubator_that_said_nothing_is_reported() => Assert.Equal(Rules.IncubatorNotWatched, Assert.Single(CheckPlate(Plate(), []).Findings).Rule);

    [Fact]
    public void Warming_a_plate_before_it_was_in_the_room_makes_no_sense()
    {
        var events = Plate();
        events[1].At = events[3].At + Hour;
        Assert.Contains(CheckPlate(events).Findings, f => f.Rule == Rules.WrongOrder);
    }

    [Fact]
    public void A_leak_test_that_was_run_again_shows_the_one_that_failed()
    {
        var r = Check(Methods.Leak, [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.File, "report", 92.5, "Pa"), Saw(EventTypes.File, "report", 14, "Pa")]);
        Assert.Equal((14, Severity.Critical), (r.Result, Assert.Single(r.Findings).Severity));
    }

    [Fact]
    public void A_reading_that_fits_no_step_is_never_lost()
    {
        var stray = Saw(EventTypes.Value, null!, 6.8, "pH");
        stray.Step = null;
        var r = Check(
            Methods.Water,
            [Saw(EventTypes.Scan, "scan"), Saw(EventTypes.Weight, "before", 2.0092, "g"), stray, Saw(EventTypes.Weight, "after", 1.9611, "g")]
        );
        Assert.Equal("A reading came in that fits no step", Assert.Single(r.Findings).Title);
    }

    [Fact]
    public void Every_test_explains_its_machines_in_plain_words()
    {
        foreach (var m in Methods.All)
        {
            Assert.All(m.Steps, s => Assert.False(string.IsNullOrWhiteSpace(s.Help)));
            Assert.Contains(m.Fields, f => f.Key == m.ResultField);
            Assert.All(m.Fields.Where(f => f.Step is not null), f => Assert.Contains(m.Steps, s => s.Key == f.Step));
        }
    }
}

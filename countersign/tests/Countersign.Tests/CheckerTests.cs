using Countersign.Core;

namespace Countersign.Tests;

public class CheckerTests
{
    static readonly DateTime Morning = new(2026, 12, 16, 10, 0, 0);

    static long At(int minutes) => minutes; // one "millisecond" stands for a minute in these tests

    static DateTime ToLocal(long m) => Morning.AddMinutes(m);

    static Dictionary<string, string?> HonestSheet() =>
        new()
        {
            ["sample"] = "S-1",
            ["std"] = "50.12",
            ["std_time"] = "10:05",
            ["smp"] = "250.35",
            ["smp_time"] = "10:10",
            ["result"] = "99.6",
            ["result_time"] = "10:40",
            ["analyst"] = "Meera N",
            ["checker"] = "Joseph T",
            ["remarks"] = null,
        };

    static List<BoxEvent> HonestEvents() =>
        [
            new()
            {
                Seq = 1,
                Type = EventTypes.Scan,
                Step = "scan",
                At = At(1),
            },
            new()
            {
                Seq = 2,
                Type = EventTypes.Weight,
                Step = "std",
                At = At(4),
                Value = 50.12,
                Unit = "mg",
            },
            new()
            {
                Seq = 3,
                Type = EventTypes.Weight,
                Step = "smp",
                At = At(9),
                Value = 250.35,
                Unit = "mg",
            },
            new()
            {
                Seq = 4,
                Type = EventTypes.Run,
                Step = "run",
                At = At(38),
                Value = 99.6,
                Unit = "%",
            },
        ];

    static List<Finding> Check(Dictionary<string, string?> sheet, List<BoxEvent> events, TestMethod? m = null, double[]? earlier = null) =>
        Checker.Check(new("S-1", m ?? Methods.Strength, [.. sheet.Select(x => new SheetEntry(x.Key, x.Value))], events, ToLocal, earlier));

    static BoxEvent Label(long seq, int print = 1) =>
        new()
        {
            Seq = 90 + seq * 10 + print,
            Type = EventTypes.Label,
            Value = seq,
            Unit = $"print {print}",
            At = At(50),
        };

    /// <summary>The sample weight is on a sticker. Everything else is written by hand.</summary>
    static List<Finding> CheckStuck(List<BoxEvent> events, BoxEvent? record, int print = 1, bool late = false) =>
        Checker.Check(
            new(
                "S-1",
                Methods.Strength,
                [.. HonestSheet().Select(x => new SheetEntry(x.Key, x.Value))],
                events,
                ToLocal,
                null,
                [new("smp", record is null ? null : StickerCode.For(record, print), late ? null : record, late)]
            )
        );

    static List<BoxEvent> Named(List<BoxEvent> events)
    {
        foreach (var e in events)
        {
            e.SampleId = "S-1";
            e.Hash = EventChain.HashOf(e);
        }
        return events;
    }

    [Fact]
    public void A_sticker_in_its_own_row_raises_nothing()
    {
        var events = Named([.. HonestEvents(), Label(3)]);
        Assert.Empty(CheckStuck(events, events[2]));
    }

    [Fact]
    public void Stickers_that_prove_nothing_are_caught()
    {
        var events = Named([.. HonestEvents(), Label(3)]);
        string Rule(BoxEvent? r, bool late = false) => Assert.Single(CheckStuck(events, r, late: late)).Rule;
        Assert.Equal("STICKER_UNKNOWN", Rule(null)); // not our kind of code
        Assert.Equal("STICKER_UNKNOWN", Rule(events[2], late: true)); // not sent yet
        Assert.Equal("STICKER_WRONG_ROW", Rule(events[1]));
        Assert.Equal(
            "STICKER_WRONG_SAMPLE",
            Rule(
                new()
                {
                    Seq = 7,
                    Type = EventTypes.Weight,
                    Step = "smp",
                    SampleId = "S-9",
                    Value = 250.35,
                }
            )
        );
    }

    [Fact]
    public void A_reprint_and_an_unused_sticker_are_small_questions()
    {
        var events = Named([.. HonestEvents(), Label(3), Label(3, 2)]);
        var again = Assert.Single(CheckStuck(events, events[2], print: 2));
        Assert.Equal(("STICKER_REPRINTED", Severity.Minor), (again.Rule, again.Severity));
        var byHand = Assert.Single(Check(HonestSheet(), events));
        Assert.Equal(("STICKER_LEFT_OFF", Severity.Minor), (byHand.Rule, byHand.Severity));
    }

    [Fact]
    public void Writing_another_number_names_the_sticker_that_was_left_off()
    {
        var sheet = HonestSheet();
        sheet["smp"] = "250.00";
        Assert.Contains("Sticker 3 was printed and left off", Assert.Single(Check(sheet, Named([.. HonestEvents(), Label(3)]))).Detail);
    }

    [Fact]
    public void Honest_work_raises_nothing() => Assert.Empty(Check(HonestSheet(), HonestEvents()));

    [Fact]
    public void A_weight_that_the_scale_never_showed_is_caught()
    {
        var sheet = HonestSheet();
        sheet["std"] = "50.00";
        var f = Assert.Single(Check(sheet, HonestEvents()));
        Assert.Equal(("VALUE_DIFFERS", Severity.Critical, "std"), (f.Rule, f.Severity, f.Field));
    }

    [Fact]
    public void Writing_a_pass_over_a_machine_fail_says_so()
    {
        var events = HonestEvents();
        events[3].Value = 96.4;
        Assert.Contains("failing result", Assert.Single(Check(HonestSheet(), events)).Detail);
    }

    [Fact]
    public void A_repeat_left_out_is_caught_and_a_remark_lowers_it()
    {
        var events = HonestEvents();
        events.Add(
            new()
            {
                Seq = 5,
                Type = EventTypes.Run,
                Step = "run",
                At = At(25),
                Value = 99.1,
                Unit = "%",
            }
        );
        var hidden = Assert.Single(Check(HonestSheet(), events));
        Assert.Equal(("UNREPORTED_REPEAT", Severity.Critical), (hidden.Rule, hidden.Severity));
        Assert.Equal([5L], hidden.Events.Select(x => x.Seq));

        var sheet = HonestSheet();
        sheet["remarks"] = "First run stopped, air bubble";
        Assert.Equal(Severity.Minor, Assert.Single(Check(sheet, events)).Severity);
    }

    [Fact]
    public void A_weight_with_no_weighing_is_caught()
    {
        var events = HonestEvents();
        events.RemoveAll(e => e.Step == "smp");
        Assert.Equal("NO_PROOF", Assert.Single(Check(HonestSheet(), events)).Rule);
    }

    [Fact]
    public void A_sample_that_was_never_scanned_is_caught()
    {
        var events = HonestEvents();
        events.RemoveAt(0);
        Assert.Equal("NEVER_SCANNED", Assert.Single(Check(HonestSheet(), events)).Rule);
    }

    [Theory]
    [InlineData("10:48", 0)] // ten minutes is normal delay
    [InlineData("10:49", 1)]
    [InlineData("10:27", 1)]
    public void Times_may_drift_ten_minutes(string written, int expected)
    {
        var sheet = HonestSheet();
        sheet["result_time"] = written;
        Assert.Equal(expected, Check(sheet, HonestEvents()).Count(f => f.Rule == "TIME_DIFFERS"));
    }

    [Theory]
    [InlineData("23:55", 0)] // five minutes before midnight, for work done at 00:04
    [InlineData("22:30", 1)]
    public void Midnight_does_not_confuse_the_time_check(string written, int expected)
    {
        var sheet = HonestSheet();
        sheet["std_time"] = written;
        (sheet["smp_time"], sheet["result_time"]) = ("00:09", "00:38");
        var found = Checker.Check(
            new("S-1", Methods.Strength, [.. sheet.Select(x => new SheetEntry(x.Key, x.Value))], HonestEvents(), m => new DateTime(2026, 12, 17).AddMinutes(m))
        );
        Assert.Equal(expected, found.Count);
        Assert.All(found, f => Assert.Contains("earlier", f.Title));
    }

    [Fact]
    public void A_weight_taken_off_without_saving_is_caught()
    {
        var events = HonestEvents();
        events.Add(
            new()
            {
                Seq = 5,
                Type = EventTypes.WeightUnsaved,
                Step = "smp",
                At = At(7),
                Value = 244.1,
                Unit = "mg",
            }
        );
        Assert.Equal("UNSAVED_WEIGHING", Assert.Single(Check(HonestSheet(), events)).Rule);
    }

    [Fact]
    public void People_problems_are_caught_from_paper_alone()
    {
        var sheet = HonestSheet();
        sheet["checker"] = "meera n";
        Assert.Equal(("SAME_PERSON", Needs.Paper), Assert.Single(Check(sheet, HonestEvents())) is var f ? (f.Rule, f.Needs) : default);
        sheet["checker"] = null;
        Assert.Equal("SIGNATURE_MISSING", Assert.Single(Check(sheet, HonestEvents())).Rule);
    }

    [Fact]
    public void A_sum_that_does_not_work_out_is_caught()
    {
        Dictionary<string, string?> sheet = new()
        {
            ["sample"] = "S-1",
            ["before"] = "2.0000",
            ["before_time"] = "10:04",
            ["after"] = "1.9500",
            ["after_time"] = "10:09",
            ["result"] = "2.50",
            ["analyst"] = "Meera N",
            ["checker"] = "Joseph T",
        };
        List<BoxEvent> events =
        [
            new()
            {
                Seq = 1,
                Type = EventTypes.Scan,
                Step = "scan",
                At = At(1),
            },
            new()
            {
                Seq = 2,
                Type = EventTypes.Weight,
                Step = "before",
                At = At(4),
                Value = 2.0,
                Unit = "g",
            },
            new()
            {
                Seq = 3,
                Type = EventTypes.Weight,
                Step = "after",
                At = At(9),
                Value = 1.95,
                Unit = "g",
            },
        ];
        Assert.Empty(Check(sheet, events, Methods.Water));
        sheet["result"] = "2.10";
        Assert.Equal("SUM_IS_WRONG", Assert.Single(Check(sheet, events, Methods.Water)).Rule);
    }

    [Fact]
    public void An_honest_failing_result_is_raised_without_calling_the_record_false()
    {
        var sheet = HonestSheet();
        sheet["result"] = "96.4";
        var events = HonestEvents();
        events[3].Value = 96.4;
        Assert.Equal("OUTSIDE_LIMIT", Assert.Single(Check(sheet, events)).Rule);
    }

    [Fact]
    public void A_photo_with_no_plate_in_it_goes_to_a_person()
    {
        Dictionary<string, string?> sheet = new()
        {
            ["sample"] = "S-1",
            ["result"] = "3",
            ["result_time"] = "10:05",
            ["analyst"] = "Meera N",
            ["checker"] = "Joseph T",
        };
        List<BoxEvent> events =
        [
            new()
            {
                Seq = 1,
                Type = EventTypes.Scan,
                Step = "scan",
                At = At(1),
            },
            new()
            {
                Seq = 2,
                Type = EventTypes.Photo,
                Step = "plate",
                At = At(5),
                PhotoSha = "x",
            },
        ];
        Assert.Equal("PHOTO_UNCLEAR", Assert.Single(Check(sheet, events, Methods.Germs)).Rule);
    }

    [Fact]
    public void The_same_result_five_times_running_is_raised()
    {
        Assert.Equal("TOO_PERFECT", Assert.Single(Check(HonestSheet(), HonestEvents(), earlier: [99.6, 99.6, 99.6, 99.6])).Rule);
        Assert.Empty(Check(HonestSheet(), HonestEvents(), earlier: [99.6, 99.5, 99.6, 99.6]));
    }

    [Theory]
    [InlineData("smp", "see note", "This entry isn't a number")]
    [InlineData("smp_time", "noon", "This entry isn't a time")]
    public void An_entry_nobody_can_parse_is_reported_and_not_skipped(string key, string written, string title)
    {
        var sheet = HonestSheet();
        sheet[key] = written;
        var f = Assert.Single(Check(sheet, HonestEvents()));
        Assert.Equal(("UNREADABLE_ENTRY", title), (f.Rule, f.Title));
    }

    [Fact]
    public void The_same_number_in_another_unit_does_not_match()
    {
        var events = HonestEvents();
        events[1].Unit = "g"; // 50.12 g on the scale, 50.12 mg on paper
        var f = Assert.Single(Check(HonestSheet(), events));
        Assert.Equal("VALUE_DIFFERS", f.Rule);
        Assert.Contains("50.12 g", f.Device);
        (events[1].Value, events[1].Unit) = (0.05012, "g"); // the same weight, shown in grams
        Assert.Empty(Check(HonestSheet(), events));
    }

    [Fact]
    public void One_colony_either_way_is_fine_unless_it_turns_a_fail_into_a_pass()
    {
        List<Finding> Counted(string paper, double photo) =>
            Check(
                new()
                {
                    ["sample"] = "S-1",
                    ["result"] = paper,
                    ["result_time"] = "10:04",
                    ["analyst"] = "Meera N",
                    ["checker"] = "Joseph T",
                },
                [
                    new()
                    {
                        Seq = 1,
                        Type = EventTypes.Scan,
                        Step = "scan",
                        At = At(1),
                    },
                    new()
                    {
                        Seq = 2,
                        Type = EventTypes.Photo,
                        Step = "plate",
                        At = At(4),
                        Value = photo,
                    },
                ],
                Methods.Germs
            );
        Assert.Empty(Counted("5", 6));
        Assert.Contains(Counted("10", 11), f => f.Rule == "VALUE_DIFFERS"); // the limit is 10
    }

    [Fact]
    public void A_remark_never_softens_a_failing_run_that_was_left_out()
    {
        var sheet = HonestSheet();
        sheet["remarks"] = "ok";
        var events = HonestEvents();
        events.Insert(
            3,
            new()
            {
                Seq = 9,
                Type = EventTypes.Run,
                Step = "run",
                At = At(20),
                Value = 95.1,
                Unit = "%",
            }
        );
        Assert.Equal(("UNREPORTED_REPEAT", Severity.Critical), Assert.Single(Check(sheet, events)) is var f ? (f.Rule, f.Severity) : default);
    }

    [Fact]
    public void Spoiling_an_entry_does_not_hide_a_repeat()
    {
        var sheet = HonestSheet();
        sheet["result"] = "see note";
        var events = HonestEvents();
        events.Insert(
            3,
            new()
            {
                Seq = 9,
                Type = EventTypes.Run,
                Step = "run",
                At = At(20),
                Value = 95.1,
                Unit = "%",
            }
        );
        Assert.Equal(["UNREADABLE_ENTRY", "UNREPORTED_REPEAT"], Check(sheet, events).Select(f => f.Rule).Order());
    }
}

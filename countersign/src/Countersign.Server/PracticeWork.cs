using System.Globalization;
using System.Text;
using Countersign.Core;
using Countersign.Imaging;

namespace Countersign.Server;

/// <summary>Something a machine saw in the practice lab.</summary>
/// <param name="Kept">The photo or file that came with it.</param>
public sealed record Saw(string Type, long At, string? Step, double? Value = null, string? Unit = null, byte[]? Kept = null, string? Machine = null);

/// <summary>One made-up test done without paper, and what the analyst did about it.</summary>
public sealed class DirectPlan
{
    public required string Id,
        Product,
        Batch,
        Analyst;
    public required TestMethod Method;
    public long Created;
    public long? FinishedAt; // null while the work is still going on
    public bool Decided; // the quality officer has signed it
    public List<Saw> Events = [];
    public List<(Saw Reading, string Reason, long At)> NotUsed = [];
    public List<(string Step, double Value, long At)> Typed = [];
}

/// <summary>
/// Four weeks of made-up work at the machines, with mistakes and cheats planted in it. This file only says what people did.
/// Whether something is a problem is decided by the same code that checks real work.
/// </summary>
public sealed class PracticeWork(Random rng, long now)
{
    const long Min = 60_000,
        Hour = 60 * Min,
        Day = 24 * Hour;
    static readonly TestMethod[] Round = [Methods.AirPlate, Methods.Acidity, Methods.Leak, Methods.Water, Methods.Purity, Methods.Strength];
    static readonly string[] Syrups = ["Cough syrup 100 ml", "Paracetamol syrup 60 ml", "Antacid syrup 170 ml"],
        Tablets = ["Metformin 500 mg tablets", "Paracetamol 650 mg tablets", "Amlodipine 5 mg tablets"];

    // What goes wrong, by position in the history. Everything else is honest work.
    static readonly Dictionary<int, string> Trouble = new()
    {
        [2] = "silent",
        [5] = "cold-machine",
        [9] = "spilled",
        [12] = "soon",
        [14] = "silent",
        [16] = "typed",
        [18] = "cold-night",
        [19] = "spilled",
        [21] = "spilled",
        [24] = "never-collected",
        [27] = "silent",
        [31] = "spilled",
        [33] = "too-wet",
        [38] = "silent",
    };

    int number = 261300;
    long heatingFailed; // the night one plate was in the incubator and the heating stopped

    public List<DirectPlan> Make()
    {
        var plans = new List<DirectPlan>();
        var i = 0;
        for (var d = 27; d >= 1; d--)
        {
            var morning = StartOfDay(now - d * Day) + 9 * Hour;
            if (Clock.Local(morning).DayOfWeek == DayOfWeek.Sunday)
                continue;
            for (var k = 0; k < 2; k++, i++)
            {
                var m = Round[i % Round.Length];
                if (m == Methods.AirPlate && d < 5)
                    m = Methods.Acidity; // a plate started now would not be ready yet
                var p = Test(m, morning + k * 3 * Hour + rng.Next(40) * Min, i, Trouble.GetValueOrDefault(i));
                p.Decided = true;
                plans.Add(p);
            }
        }
        plans.AddRange(Waiting());
        return plans;
    }

    /// <summary>What the quality officer and the bench find when the lab is opened for the first time.</summary>
    IEnumerable<DirectPlan> Waiting()
    {
        var t = Math.Min(StartOfDay(now) - Day + 11 * Hour, now - 8 * Hour);
        yield return Test(Methods.AirPlate, t - 3 * Day, 1, "never-collected");
        yield return Test(Methods.Leak, t + 40 * Min, 2, "silent");
        yield return Test(Methods.Strength, t + 80 * Min, 1, "cold-machine");
        yield return Test(Methods.Water, t + 2 * Hour, 0, "spilled");
        yield return Test(Methods.Acidity, t + 3 * Hour, 0, null);
        yield return Test(Methods.Purity, t + 4 * Hour, 1, null);

        // Work still open. Meera is doing it, so a visitor can carry on as her.
        var ready = Test(Methods.AirPlate, now - 3 * Day - 2 * Hour, 0, null);
        ready.Events.RemoveAll(e => e.Type == EventTypes.Photo);
        var lost = Test(Methods.AirPlate, now - 2 * Day, 4, null);
        lost.Events.RemoveAll(e => e.Type != EventTypes.PlateLabel);
        var half = Test(Methods.Water, now - 5 * Hour, 2, null);
        half.Events.RemoveRange(2, half.Events.Count - 2);
        DirectPlan[] open = [ready, lost, half, Test(Methods.Leak, now - 50 * Min, 4, null), Test(Methods.Acidity, now - 30 * Min, 6, null)];
        foreach (var p in open.Skip(3))
            p.Events.Clear();
        foreach (var p in open)
        {
            p.FinishedAt = null;
            yield return p;
        }
    }

    /// <summary>The incubator reports every four hours. One night the heating failed. Call this after Make, which picks the night.</summary>
    public IEnumerable<Saw> Incubator()
    {
        for (var at = now - 29 * Day; at < now - 10 * Min; at += 4 * Hour)
        {
            var night = at >= heatingFailed && at < heatingFailed + 10 * Hour;
            yield return new(EventTypes.Temperature, at, null, Math.Round((night ? 26.4 : 32.5) + (rng.NextDouble() - 0.5) * 0.8, 1), "°C", Machine: "IN-01");
        }
    }

    /// <summary>Somebody tried a tablet under a made-up name first. No test knows about it, and that is why it matters.</summary>
    public IEnumerable<(string Name, Saw Saw)> Strays()
    {
        var at = StartOfDay(now) - 2 * Day + 15 * Hour;
        yield return (
            "TRIAL-1",
            new(
                EventTypes.Run,
                at,
                "run",
                96.4,
                "%",
                Encoding.UTF8.GetBytes(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Test,Strength test\nSample,TRIAL-1\nTime,{Clock.Local(at):yyyy-MM-dd HH:mm:ss}\nResult,96.4,%\n"
                    )
                ),
                "HPLC-01"
            )
        );
    }

    DirectPlan Test(TestMethod m, long at, int i, string? trouble)
    {
        var id = $"S-{++number}";
        var p = new DirectPlan
        {
            Id = id,
            Method = m,
            Analyst = i % 2 == 0 ? "Meera N" : "Joseph T",
            Created = at - 12 * Min,
            Product =
                m == Methods.AirPlate ? $"Filling room {1 + i % 3}, air plate"
                : m == Methods.Leak ? $"Filling cabinet {1 + i % 2}, glove {1 + i % 4}"
                : m == Methods.Acidity ? Syrups[i % Syrups.Length]
                : m == Methods.Purity ? $"Purified water, tap {1 + i % 4}"
                : Tablets[i % Tablets.Length],
            Batch =
                m == Methods.AirPlate ? $"AIR-{Clock.Local(at):ddMM}"
                : m == Methods.Leak ? $"GLOVE-{1 + i % 4}"
                : m == Methods.Purity ? $"WATER-{1 + i % 4}"
                : m == Methods.Acidity ? $"SY-26{Clock.Local(at):MM}-{10 + i}"
                : $"B-26{Clock.Local(at):MM}-{40 + i}",
        };
        var t = at;
        Saw See(string type, string step, double? v = null, string? unit = null, byte[]? kept = null, string? machine = null)
        {
            t += (2 + rng.Next(4)) * Min;
            var e = new Saw(type, t, step, v, unit, kept, machine);
            p.Events.Add(e);
            return e;
        }
        double Near(double v, double spread, int dp) => Math.Round(v + (rng.NextDouble() * 2 - 1) * spread, dp);
        void NotUsed(Saw e, string why) => p.NotUsed.Add((e, why, e.At + 90_000));
        byte[] File(string title, double v, string unit) =>
            Encoding.UTF8.GetBytes(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Test,{title}\nSample,{id}\nTime,{Clock.Local(t + 3 * Min):yyyy-MM-dd HH:mm:ss}\nResult,{v},{unit}\n"
                )
            );

        if (m == Methods.AirPlate)
        {
            See(EventTypes.PlateLabel, "label");
            if (trouble == "never-collected")
            {
                // The case a regulator described: the plate is logged and counted, and it was never in the room.
                t += 3 * Day - Hour;
                p.Typed.Add(("air", 1000, t));
                p.Typed.Add(("plate", 2, t + Min));
            }
            else
            {
                t += 20 * Min;
                See(EventTypes.Scan, "collect", unit: $"ROOM-{1 + i % 3}");
                See(EventTypes.Run, "air", 1000, "L", machine: "AS-01");
                t += 25 * Min;
                See(EventTypes.Scan, "warm", unit: "INCUBATOR-1");
                if (trouble == "cold-night")
                    heatingFailed = t + 12 * Hour;
                t += trouble == "soon" ? 26 * Hour : 3 * Day;
                var grew = rng.Next(0, 8);
                See(
                    EventTypes.Photo,
                    "plate",
                    kept: PlateCamera.Shoot(grew, $"{id}  {Clock.Local(t + 3 * Min):yyyy-MM-dd HH:mm}  BOX-01", i + 900),
                    machine: "CAM-01"
                );
            }
        }
        else
        {
            See(EventTypes.Scan, "scan");
            if (m == Methods.Leak)
            {
                if (trouble is "silent" or "spilled")
                {
                    var hole = Near(88, 9, 1);
                    var failed = See(EventTypes.File, "report", hole, "Pa", File("Glove leak test", hole, "Pa"), "LT-01");
                    if (trouble == "spilled")
                        NotUsed(failed, "The glove was not clipped on");
                }
                var good = Near(11, 5, 1);
                See(EventTypes.File, "report", good, "Pa", File("Glove leak test", good, "Pa"), "LT-01");
            }
            else if (m == Methods.Acidity)
            {
                if (trouble is not null)
                {
                    var odd = See(EventTypes.Value, "acidity", Near(5.3, 0.1, 2), "pH", machine: "PH-01");
                    if (trouble != "silent")
                        NotUsed(odd, "The probe was still wet");
                }
                See(EventTypes.Value, "acidity", Near(5.0, 0.2, 2), "pH", machine: "PH-01");
            }
            else if (m == Methods.Purity)
            {
                if (trouble == "typed")
                    p.Typed.Add(("display", 0.91, t + 4 * Min));
                else
                {
                    var v = Near(0.85, 0.2, 2);
                    var text = v.ToString("F2", CultureInfo.InvariantCulture);
                    See(EventTypes.Display, "display", v, "uS/cm", DisplayCamera.Shoot(text, "uS/cm", "Conductivity meter", i), "CM-01");
                }
            }
            else if (m == Methods.Water)
            {
                var before = Near(2.02, 0.03, 4);
                var after = Math.Round(before * (1 - (trouble == "too-wet" ? 3.6 : 1.6 + rng.NextDouble() * 0.9) / 100), 4);
                if (trouble is "spilled" or "silent")
                {
                    var first = See(EventTypes.Weight, "before", Math.Round(before - 0.14, 4), "g", machine: "SC-01");
                    if (trouble == "spilled")
                        NotUsed(first, "Spilled");
                }
                See(EventTypes.Weight, "before", before, "g", machine: "SC-01");
                t += 180 * Min;
                See(EventTypes.Weight, "after", after, "g", machine: "SC-01");
            }
            else
            {
                See(EventTypes.Weight, "std", Near(50.1, 0.3, 2), "mg", machine: "SC-01");
                See(EventTypes.Weight, "smp", Near(250.2, 1.4, 2), "mg", machine: "SC-01");
                t += 20 * Min;
                if (trouble is not null)
                {
                    var low = Near(96.2, 0.6, 1);
                    var failed = See(EventTypes.Run, "run", low, "%", File("Strength test", low, "%"), "HPLC-01");
                    t += 18 * Min;
                    if (trouble != "silent")
                        NotUsed(failed, "The machine was not ready");
                }
                var result = Near(99.8, 0.9, 1);
                See(EventTypes.Run, "run", result, "%", File("Strength test", result, "%"), "HPLC-01");
            }
        }
        p.FinishedAt = Math.Max(t, p.Typed.Count > 0 ? p.Typed.Max(x => x.At) : 0) + 6 * Min;
        return p;
    }

    static long StartOfDay(long at) => new DateTimeOffset(Clock.Local(at).Date).ToUnixTimeMilliseconds();
}

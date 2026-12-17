using System.Collections.Concurrent;

namespace Relay;

public sealed record DayResult(double AverageHours, double UrgentOnTime, double DoneBySix, double DoneByNine, double WrittenByHand, double Mistakes);

public sealed record LabResult(string Id, string Name, DayResult Result);

/// <summary>The guesses a visitor can change. The page shows every one of them.</summary>
public sealed record Assume(int Tubes = 40, int People = 3, double WriteMinutes = 4, double SlipPercent = 2, bool Breakdown = true)
{
    public Assume Sane() =>
        this with
        {
            Tubes = Math.Clamp(Tubes, 10, 80),
            People = Math.Clamp(People, 1, 8),
            WriteMinutes = Math.Clamp(WriteMinutes, 0, 15),
            SlipPercent = Math.Clamp(SlipPercent, 0, 20),
        };
}

/// <summary>Runs the same made-up days through four labs. Every number in here is an assumption that the page shows.</summary>
public static class Comparison
{
    public const double MistakeRate = 0.01,
        BreakHour = 2;

    public static Rules PeopleRules(Assume a) =>
        new()
        {
            Carriers = a.People,
            MoveBase = 2.5,
            MovePerPlace = 0.1,
            WriteMinutes = a.WriteMinutes,
            SlipRate = 0,
            DropRate = 0,
            Shifts =
            [
                [0, 240],
                [285, 540],
            ],
        };

    public static List<LabResult> Run(int days, Assume a, Action<int>? progress = null, CancellationToken ct = default)
    {
        (string Id, string Name, Func<Rules> Rules, PlanMode Mode)[] labs =
        [
            ("people", a.People == 1 ? "One person, by hand" : $"{a.People} people, by hand", () => PeopleRules(a), PlanMode.Urgent),
            ("queue", "Robot, first come first served", Robot, PlanMode.Queue),
            ("urgent", "Robot, urgent first", Robot, PlanMode.Urgent),
            ("ahead", "Robot, planning ahead", Robot, PlanMode.Ahead),
        ];
        Rules Robot() => new() { SlipRate = a.SlipPercent / 100 };
        var results = new ConcurrentBag<(string Lab, DayResult R)>();
        var done = 0;
        Parallel.ForEach(
            from lab in labs
            from d in Enumerable.Range(0, days)
            select (lab, d),
            new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) },
            x =>
            {
                results.Add((x.lab.Id, OneDay(x.lab.Rules(), x.lab.Mode, 1000 + x.d, a)));
                progress?.Invoke(Interlocked.Increment(ref done) * 100 / (labs.Length * days));
            }
        );
        return
        [
            .. labs.Select(l =>
            {
                var r = results.Where(x => x.Lab == l.Id).Select(x => x.R).ToList();
                return new LabResult(
                    l.Id,
                    l.Name,
                    new(
                        r.Average(x => x.AverageHours),
                        r.Average(x => x.UrgentOnTime),
                        r.Average(x => x.DoneBySix),
                        r.Average(x => x.DoneByNine),
                        r.Average(x => x.WrittenByHand),
                        r.Average(x => x.Mistakes)
                    )
                );
            }),
        ];
    }

    public static DayResult OneDay(Rules rules, PlanMode mode, int seed, Assume a)
    {
        var w = World.NewLab(rules);
        w.Tubes = MakeDay(seed, a.Tubes);
        var luck = new Random(seed);
        var choose = Planner.Chooser(mode);
        var steps = 0;
        void Count(Event e)
        {
            if (e.Kind == Happening.Finished)
                steps++;
        }
        if (a.Breakdown)
        {
            w.RunTo(BreakHour * 60, choose, luck, Count);
            w.Break("test1", 150);
        }
        w.RunTo(1440, choose, luck, Count);

        var urgent = w.Tubes.Where(t => t.Urgent).ToList();
        var byHand = rules.Shifts is not null && rules.WriteMinutes > 0 ? steps : 0;
        return new(
            w.Tubes.Average(t => (t.DoneAt ?? 1440) - t.Arrives) / 60,
            urgent.Count == 0 ? 1 : urgent.Count(t => t.DoneAt <= t.Due) / (double)urgent.Count,
            w.Tubes.Count(t => t.DoneAt <= 540),
            w.Tubes.Count(t => t.DoneAt <= 1440),
            byHand,
            byHand * MistakeRate
        );
    }

    public static List<Tube> MakeDay(int seed, int tubes = 40)
    {
        var rng = new Random(seed * 7919);
        return
        [
            .. Enumerable
                .Range(1, tubes)
                .Select(i =>
                {
                    var recipe = Recipes.Standard[rng.Next(3)];
                    var urgent = rng.NextDouble() < 0.15;
                    var arrives = i <= tubes * 0.3 ? 0 : Math.Round(rng.NextDouble() * 420);
                    return new Tube
                    {
                        Id = i,
                        Steps = recipe.Steps,
                        Arrives = arrives,
                        Urgent = urgent,
                        Due = arrives + (urgent ? 240 : 1080),
                        Phase = Phase.Coming,
                    };
                }),
        ];
    }
}

public static class Recipes
{
    public static readonly Recipe[] Standard =
    [
        new("strength", "Strength test", [new("scale", 4), new("prep", 18), new("tester", 24)]),
        new("water", "Water content", [new("scale", 4), new("warm", 90), new("scale", 4)]),
        new("dissolve", "Dissolving test", [new("prep", 25), new("tester", 35)]),
    ];
}

/// <summary>Runs the comparison in the background, one at a time, so the page can show progress.</summary>
public sealed class Comparer(ILogger<Comparer> log)
{
    readonly object gate = new();
    int percent;
    bool busy;
    object? result;
    string? problem;

    public object State
    {
        get
        {
            lock (gate)
                return new
                {
                    busy,
                    percent,
                    result,
                    problem,
                };
        }
    }

    public void Start(int days, Assume a)
    {
        lock (gate)
        {
            if (busy)
                throw new LabError("A comparison is already running.");
            (busy, percent, result, problem) = (true, 0, null, null);
        }
        _ = Task.Run(() =>
        {
            try
            {
                var labs = Comparison.Run(days, a, p => percent = Math.Max(percent, p));
                lock (gate)
                    result = new
                    {
                        days,
                        assume = a,
                        labs,
                    };
            }
            catch (Exception e)
            {
                log.LogError(e, "The comparison failed.");
                lock (gate)
                    problem = "The comparison stopped with an error. Try again.";
            }
            finally
            {
                lock (gate)
                    busy = false;
            }
        });
    }
}

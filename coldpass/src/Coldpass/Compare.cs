using System.Collections.Concurrent;

namespace Coldpass;

public sealed record Averages(
    double RedMade,
    double PlateletsMade,
    double RedExpired,
    double PlateletsExpired,
    double Refused,
    double Spoiled,
    double WarmUnnoticed,
    double Asked,
    double Unmet,
    double Trips,
    double BackInUse,
    double Lost
)
{
    public double Wasted => RedExpired + PlateletsExpired + Refused + Spoiled;
}

/// <summary>The lowest and highest of the runs, so nobody takes a small difference for a real one.</summary>
public sealed record Range(double Low, double High);

public sealed record MethodResult(string Id, string Name, Averages Result, Range LostRange, Range UnmetRange);

/// <summary>The same made-up months under four ways of working. Every rate is a guess the page shows.</summary>
public static class Comparison
{
    public const int WarmUp = 70,
        Days = 90;

    public static readonly (string Id, string Name, Method Method)[] Methods =
    [
        ("paper", "Paper and phone calls", new(false, false)),
        ("proof", "Proof of cold only", new(false, true)),
        ("stock", "Shared stock only", new(true, false)),
        ("both", "Both together", new(true, true)),
    ];

    public static List<MethodResult> Run(int runs, Guess? guess = null, Action<int>? progress = null)
    {
        var bag = new ConcurrentBag<(string Id, Tally T)>();
        var done = 0;
        Parallel.ForEach(
            from m in Methods
            from r in Enumerable.Range(0, runs)
            select (m, r),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) },
            x =>
            {
                bag.Add((x.m.Id, One(x.m.Method, 100 + x.r, guess)));
                progress?.Invoke(Interlocked.Increment(ref done) * 100 / (Methods.Length * runs));
            }
        );
        return
        [
            .. Methods.Select(m =>
            {
                var t = bag.Where(x => x.Id == m.Id).Select(x => x.T).ToList();
                return new MethodResult(
                    m.Id,
                    m.Name,
                    new(
                        t.Average(x => x.RedMade),
                        t.Average(x => x.PlateletsMade),
                        t.Average(x => x.RedExpired),
                        t.Average(x => x.PlateletsExpired),
                        t.Average(x => x.Refused),
                        t.Average(x => x.Spoiled),
                        t.Average(x => x.WarmUnnoticed),
                        t.Average(x => x.Asked),
                        t.Average(x => x.Unmet),
                        t.Average(x => x.Trips),
                        t.Average(x => x.BackInUse),
                        t.Average(x => x.Lost)
                    ),
                    new(t.Min(x => x.Lost), t.Max(x => x.Lost)),
                    new(t.Min(x => x.Unmet), t.Max(x => x.Unmet))
                );
            }),
        ];
    }

    public static Tally One(Method method, int seed, Guess? guess = null)
    {
        var n = Network.Start(seed, method, guess);
        // The network isn't told the true demand. Its first idea of each site is up to 40% wrong, the same way under every method.
        var wrong = new Random(seed * 13);
        foreach (var s in City.Sites)
            n.Belief[s.Id] = 0.6 + wrong.NextDouble() * 0.8;
        n.RunTo(WarmUp * 1440, 10); // shelves fill up before counting starts
        n.Tally = new();
        n.RunTo((WarmUp + Days) * 1440, 10);
        return n.Tally;
    }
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

    public void Start(int runs, Guess guess)
    {
        lock (gate)
        {
            if (busy)
                throw new NetworkError("A comparison is already running.");
            (busy, percent, result, problem) = (true, 0, null, null);
        }
        _ = Task.Run(() =>
        {
            try
            {
                var methods = Comparison.Run(runs, guess, p => percent = Math.Max(percent, p));
                lock (gate)
                    result = new
                    {
                        runs,
                        days = Comparison.Days,
                        guess,
                        methods,
                        City.RedPrice,
                        City.PlateletPrice,
                        City.TripCost,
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

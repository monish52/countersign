namespace Relay;

public enum PlanMode
{
    Ahead,
    Urgent,
    Queue,
}

public sealed record Option(Move Move, double Cost);

public sealed record Choice(Move Move, List<Option> Options);

public sealed record Block(string Station, int Tube, double From, double To);

/// <summary>
/// Picks the robot's next move. "Ahead" copies the lab, tries each possible move, plays the rest of the day
/// forward in the copy and keeps the move with the best ending. The other two modes are simple rules to compare with.
/// </summary>
public static class Planner
{
    const int Width = 8; // how many moves to try
    const double Horizon = 900; // how many minutes to look ahead

    public static Func<World, List<Move>, Move> Chooser(PlanMode mode, Action<World, Choice>? explain = null) =>
        mode switch
        {
            PlanMode.Queue => static (w, o) => o.MinBy(m => (w.Tube(m.Tube).Arrives, m.Tube))!,
            PlanMode.Urgent => Simple,
            _ => (w, o) =>
            {
                var c = LookAhead(w, o);
                explain?.Invoke(w, c);
                return c.Move;
            },
        };

    /// <summary>Urgent first, then whatever is due soonest, then whatever is nearly finished.</summary>
    public static Move Simple(World w, List<Move> options)
    {
        var best = options[0];
        var key = Key(w, best);
        for (var i = 1; i < options.Count; i++)
            if (Key(w, options[i]) is var k && k.CompareTo(key) < 0)
                (best, key) = (options[i], k);
        return best;

        static (bool, double, int, int) Key(World w, Move m)
        {
            var t = w.Tube(m.Tube);
            return (!t.Urgent, t.Due, t.StepsLeft, t.Id);
        }
    }

    public static Choice LookAhead(World now, List<Move> options)
    {
        var known = now.WhatIsKnown();
        var rest = new List<Move>(options);
        var tried = new List<Option>();
        while (rest.Count > 0 && tried.Count < Width)
        {
            var m = Simple(now, rest);
            rest.Remove(m);
            var future = known.Copy();
            future.Begin(m);
            future.RunTo(now.T + Horizon, Simple);
            tried.Add(new(m, Cost(future)));
        }
        tried.Sort((a, b) => a.Cost.CompareTo(b.Cost));
        return new(tried[0].Move, tried);
    }

    /// <summary>Minutes in the lab, plus a penalty for each minute late. Urgent work counts far more.</summary>
    public static double Cost(World w)
    {
        double cost = 0;
        foreach (var t in w.Tubes)
        {
            if (t.Phase == Phase.Held)
                continue;
            var end = t.DoneAt ?? w.T + 120 * (t.StepsLeft + 1);
            cost += (t.Urgent ? 4 : 1) * (end - t.Arrives) + (t.Urgent ? 40 : 6) * Math.Max(0, end - t.Due);
        }
        return cost;
    }

    /// <summary>
    /// A quick estimate for the timeline and the finish times. It plays forward with one simple rule, because a full look-ahead
    /// for every future move would be far too slow. So it is close to what the robot will do, and not a promise.
    /// </summary>
    public static (List<Block> Blocks, Dictionary<int, double> Finish) Forecast(World now, PlanMode mode = PlanMode.Ahead)
    {
        var blocks = new List<Block>();
        var finish = new Dictionary<int, double>();
        foreach (var t in now.Tubes.Where(t => t.Phase == Phase.Running))
            blocks.Add(new(t.At, t.Id, t.Since, t.FinishAt));
        var future = now.Copy();
        future.RunTo(now.T + Horizon, Chooser(mode == PlanMode.Ahead ? PlanMode.Urgent : mode), null, e =>
        {
            if (e.Kind == Happening.Started)
                blocks.Add(new(e.Station, e.Tube!.Value, e.At, e.At + e.Step!.Minutes));
            if (e.Kind == Happening.Completed)
                finish[e.Tube!.Value] = e.At;
        });
        return (blocks, finish);
    }
}

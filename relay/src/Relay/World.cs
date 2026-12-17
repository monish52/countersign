namespace Relay;

/// <summary>One step of a test: which kind of station does it, and for how long.</summary>
public sealed record RecipeStep(string Kind, double Minutes);

public sealed record Recipe(string Id, string Name, RecipeStep[] Steps);

public enum Phase
{
    Coming,
    Ready,
    Waiting,
    Running,
    Moving,
    Done,
    Held,
}

public sealed class Tube
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string OrderId { get; set; } = "";
    public RecipeStep[] Steps { get; set; } = [];
    public int Step { get; set; } // the next step to do
    public string At { get; set; } = World.In;
    public Phase Phase { get; set; }
    public double Since { get; set; } // when this phase began
    public double FinishAt { get; set; }
    public double Arrives { get; set; }
    public double Due { get; set; }
    public bool Urgent { get; set; }
    public double? DoneAt { get; set; }
    public double Strength { get; set; } = 99.8; // what is really in the tube. Only the practice machines know it
    public int Retests { get; set; }
    public bool OnHold { get; set; } // a person stopped it. The robot puts it on the finished rack, untested
    public double? HeldAt { get; set; }
    public int StepsLeft => OnHold ? 0 : Steps.Length - Step;

    public Tube Copy() => (Tube)MemberwiseClone();
}

public sealed class Station
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public int Slots { get; set; } = 1;
    public bool AllAtOnce { get; set; } // a warm cabinet works on everything inside it; a tester does one at a time
    public bool Down { get; set; }
    public double? RepairAt { get; set; }

    public Station Copy() => (Station)MemberwiseClone();
}

/// <summary>Whatever carries tubes: the robot, or a person in the comparison.</summary>
public sealed class Carrier
{
    public int? Tube { get; set; }
    public string At { get; set; } = World.In;
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public double Start { get; set; }
    public double End { get; set; }
    public bool Slipped { get; set; }

    public Carrier Copy() => (Carrier)MemberwiseClone();
}

public sealed record Move(int Tube, string From, string To);

public enum Happening
{
    Arrived,
    Picked,
    Placed,
    Started,
    Finished,
    Completed,
    Slipped,
    Dropped,
    Broke,
    Repaired,
}

public sealed record Event(Happening Kind, double At, int? Tube, string Station, RecipeStep? Step = null, double Started = 0);

/// <summary>How the lab behaves. The robot lab and the people's lab are the same code with different rules.</summary>
public sealed class Rules
{
    public int Carriers { get; set; } = 1;
    public double MoveBase { get; set; } = 1.2; // minutes to grip, scan and place
    public double MovePerPlace { get; set; } = 0.25; // extra minutes for each place along the rail
    public double WriteMinutes { get; set; } // a person writes each step down
    public double SlipRate { get; set; } = 0.02;
    public double DropRate { get; set; } = 0.002;
    public double[][]? Shifts { get; set; } // minutes after 09:00. Null means day and night
}

/// <summary>
/// The whole lab as plain data plus the rules that move it forward. It knows nothing about the web, the
/// database or real time. The planner copies it to try out futures, so planning and running can't drift apart.
/// </summary>
public sealed class World
{
    public const string In = "in",
        Out = "out",
        Floor = "floor";
    public static readonly string[] Places = [In, "scale", "prep1", "prep2", "warm", "test1", "test2", Out];

    public double T { get; set; } // minutes after 09:00 on day one
    public List<Tube> Tubes { get; set; } = [];
    public List<Station> Stations { get; set; } = [];
    public List<Carrier> Carriers { get; set; } = [];
    public Rules Rules { get; set; } = new();
    public int MovesMade { get; set; }

    public static World NewLab(Rules? rules = null)
    {
        var w = new World { Rules = rules ?? new() };
        w.Stations =
        [
            new()
            {
                Id = "scale",
                Kind = "scale",
                Name = "Scale",
            },
            new()
            {
                Id = "prep1",
                Kind = "prep",
                Name = "Prep 1",
            },
            new()
            {
                Id = "prep2",
                Kind = "prep",
                Name = "Prep 2",
            },
            new()
            {
                Id = "warm",
                Kind = "warm",
                Name = "Warm cabinet",
                Slots = 8,
                AllAtOnce = true,
            },
            new()
            {
                Id = "test1",
                Kind = "tester",
                Name = "Tester 1",
                Slots = 4,
            },
            new()
            {
                Id = "test2",
                Kind = "tester",
                Name = "Tester 2",
                Slots = 4,
            },
        ];
        for (var i = 0; i < w.Rules.Carriers; i++)
            w.Carriers.Add(new());
        return w;
    }

    public World Copy() =>
        new()
        {
            T = T,
            Rules = Rules,
            MovesMade = MovesMade,
            Stations = [.. Stations.Select(s => s.Copy())],
            Carriers = [.. Carriers.Select(c => c.Copy())],
            Tubes = [.. Tubes.Where(t => t.Phase is not (Phase.Done or Phase.Held)).Select(t => t.Copy())], // finished work can't change the future
        };

    /// <summary>
    /// A copy holding only what the lab could know now: no tubes that haven't arrived, and no hint of when a broken machine
    /// comes back. Without this the planner would win its own comparison by seeing the future.
    /// </summary>
    public World WhatIsKnown()
    {
        var w = Copy();
        w.Tubes.RemoveAll(t => t.Phase == Phase.Coming);
        foreach (var s in w.Stations)
            s.RepairAt = null;
        return w;
    }

    public Station? StationAt(string id) => Stations.FirstOrDefault(s => s.Id == id);

    public Tube Tube(int id) => Tubes.First(t => t.Id == id);

    public bool AllDone => Tubes.All(t => t.Phase is Phase.Done or Phase.Held);

    /// <summary>Runs the lab up to a moment, asking <paramref name="choose"/> for every move.</summary>
    public void RunTo(double until, Func<World, List<Move>, Move> choose, Random? luck = null, Action<Event>? tell = null)
    {
        Decide(choose, tell);
        while (NextEvent() is { } next && next <= until)
        {
            T = Math.Max(T, next);
            Settle(luck, tell);
            Decide(choose, tell);
        }
        T = Math.Max(T, until);
    }

    double? NextEvent()
    {
        var next = double.MaxValue;
        foreach (var t in Tubes)
        {
            if (t.Phase == Phase.Running)
                next = Math.Min(next, t.FinishAt);
            else if (t.Phase == Phase.Coming)
                next = Math.Min(next, t.Arrives);
        }
        foreach (var c in Carriers)
            if (c.Tube is not null)
                next = Math.Min(next, c.End);
        foreach (var s in Stations)
            if (s.RepairAt is { } r)
                next = Math.Min(next, r);
        if (Rules.Shifts is not null && Candidates().Count > 0)
            next = Math.Min(next, NextShift());
        return next == double.MaxValue ? null : next;
    }

    void Settle(Random? luck, Action<Event>? tell)
    {
        foreach (var s in Stations.Where(s => s.RepairAt <= T).ToList())
            Repair(s.Id, tell);
        foreach (var t in Tubes)
        {
            if (t.Phase == Phase.Coming && t.Arrives <= T)
            {
                (t.Phase, t.Since) = (Phase.Ready, T);
                tell?.Invoke(new(Happening.Arrived, T, t.Id, In));
            }
            else if (t.Phase == Phase.Running && t.FinishAt <= T)
            {
                var done = t.Steps[t.Step];
                var began = t.Since;
                t.Step++;
                (t.Phase, t.Since) = (Phase.Ready, T);
                tell?.Invoke(new(Happening.Finished, T, t.Id, t.At, done, began));
            }
        }
        foreach (var c in Carriers.Where(c => c.Tube is not null && c.End <= T))
            Land(c, luck, tell);
        foreach (var s in Stations)
            StartNext(s, tell);
    }

    void Land(Carrier c, Random? luck, Action<Event>? tell)
    {
        var t = Tube(c.Tube!.Value);
        if (luck is not null && !c.Slipped && luck.NextDouble() < Rules.SlipRate)
        {
            // The gripper felt the tube move. It stops, grips again and carries on.
            (c.Slipped, c.End) = (true, T + 1.5);
            tell?.Invoke(new(Happening.Slipped, T, t.Id, c.To));
            return;
        }
        c.Tube = null;
        c.At = c.To;
        if (luck is not null && luck.NextDouble() < Rules.DropRate)
        {
            (t.At, t.Phase, t.Since, t.HeldAt) = (Floor, Phase.Held, T, T);
            tell?.Invoke(new(Happening.Dropped, T, t.Id, c.To));
            return;
        }
        (t.At, t.Since) = (c.To, T);
        if (c.To == Out)
        {
            if (t.OnHold)
                (t.Phase, t.HeldAt) = (Phase.Held, T);
            else
                (t.Phase, t.DoneAt) = (Phase.Done, T);
            tell?.Invoke(new(Happening.Completed, T, t.Id, Out));
        }
        else if (c.To == In)
            t.Phase = Phase.Ready;
        else
        {
            t.Phase = Phase.Waiting;
            tell?.Invoke(new(Happening.Placed, T, t.Id, c.To));
        }
    }

    void StartNext(Station s, Action<Event>? tell)
    {
        if (s.Down)
            return;
        while (true)
        {
            Tube? next = null;
            foreach (var t in Tubes)
            {
                if (t.At != s.Id)
                    continue;
                if (t.Phase == Phase.Running && !s.AllAtOnce)
                    return;
                if (t.Phase == Phase.Waiting && !t.OnHold && (next is null || (t.Urgent, -t.Since).CompareTo((next.Urgent, -next.Since)) > 0))
                    next = t;
            }
            if (next is null)
                return;
            (next.Phase, next.Since, next.FinishAt) = (Phase.Running, T, T + next.Steps[next.Step].Minutes);
            tell?.Invoke(new(Happening.Started, T, next.Id, s.Id, next.Steps[next.Step]));
        }
    }

    void Decide(Func<World, List<Move>, Move> choose, Action<Event>? tell)
    {
        foreach (var s in Stations)
            StartNext(s, tell);
        while (InShift(T) && Carriers.FirstOrDefault(c => c.Tube is null) is { } free)
        {
            var options = Candidates();
            if (options.Count == 0)
                return;
            Begin(options.Count == 1 ? options[0] : choose(this, options), free, tell);
        }
    }

    public void Begin(Move m, Carrier? by = null, Action<Event>? tell = null)
    {
        var c = by ?? Carriers.First(x => x.Tube is null);
        var t = Tube(m.Tube);
        var far = Math.Abs(Array.IndexOf(Places, c.At) - Array.IndexOf(Places, m.From)) + Math.Abs(Array.IndexOf(Places, m.From) - Array.IndexOf(Places, m.To));
        (c.Tube, c.From, c.To, c.Start, c.End, c.Slipped) = (t.Id, m.From, m.To, T, T + Rules.MoveBase + far * Rules.MovePerPlace + Rules.WriteMinutes, false);
        (t.Phase, t.Since) = (Phase.Moving, T);
        MovesMade++;
        tell?.Invoke(new(Happening.Picked, T, t.Id, m.From));
    }

    /// <summary>Every move that makes sense now. One per tube: the emptier of two equal stations.</summary>
    public List<Move> Candidates()
    {
        var load = new Dictionary<string, int>();
        foreach (var t in Tubes)
            if (t.Phase is Phase.Ready or Phase.Waiting or Phase.Running)
                load[t.At] = load.GetValueOrDefault(t.At) + 1;
        foreach (var c in Carriers)
            if (c.Tube is not null)
                load[c.To] = load.GetValueOrDefault(c.To) + 1;

        var list = new List<Move>();
        foreach (var t in Tubes)
        {
            var stranded = t.Phase == Phase.Waiting && (t.OnHold || StationAt(t.At) is { Down: true });
            if (t.Phase != Phase.Ready && !stranded)
                continue;
            if (t.StepsLeft == 0)
            {
                list.Add(new(t.Id, t.At, Out));
                continue;
            }
            Station? best = null;
            foreach (var s in Stations)
                if (
                    s.Kind == t.Steps[t.Step].Kind
                    && !s.Down
                    && s.Id != t.At
                    && load.GetValueOrDefault(s.Id) < s.Slots
                    && (best is null || load.GetValueOrDefault(s.Id) < load.GetValueOrDefault(best.Id))
                )
                    best = s;
            if (best is not null)
                list.Add(new(t.Id, t.At, best.Id));
        }
        // Two full stations can wait for each other for ever. Then one tube steps back to the rack.
        if (
            list.Count == 0
            && Carriers.All(c => c.Tube is null)
            && Tubes.All(t => t.Phase != Phase.Running)
            && Tubes.FirstOrDefault(t => t.Phase == Phase.Ready && t.At != In) is { } stuck
            && Stations.Any(s => !s.Down && s.Kind == stuck.Steps[stuck.Step].Kind)
        )
            list.Add(new(stuck.Id, stuck.At, In));
        return list;
    }

    /// <summary>Stops every unfinished tube of an order. A step that is already running finishes first, because a machine can't be emptied halfway.</summary>
    public void Hold(string orderId)
    {
        foreach (var t in Tubes.Where(t => t.OrderId == orderId && t.Phase is not (Phase.Done or Phase.Held)))
        {
            t.OnHold = true;
            if (t.Phase == Phase.Coming)
                (t.Phase, t.HeldAt) = (Phase.Held, T);
        }
    }

    public void Break(string id, double repairAfter, Action<Event>? tell = null)
    {
        if (StationAt(id) is not { Down: false } s)
            return;
        (s.Down, s.RepairAt) = (true, T + repairAfter);
        // Work that was cut off doesn't count. Those tubes do the step again.
        foreach (var t in Tubes.Where(t => t.At == id && t.Phase == Phase.Running))
            (t.Phase, t.Since) = (Phase.Waiting, T);
        tell?.Invoke(new(Happening.Broke, T, null, id));
    }

    public void Repair(string id, Action<Event>? tell = null)
    {
        if (StationAt(id) is not { Down: true } s)
            return;
        (s.Down, s.RepairAt) = (false, null);
        tell?.Invoke(new(Happening.Repaired, T, null, id));
    }

    bool InShift(double t) => Rules.Shifts is null || Rules.Shifts.Any(s => t % 1440 >= s[0] && t % 1440 < s[1]);

    double NextShift()
    {
        if (InShift(T))
            return double.MaxValue;
        var day = Math.Floor(T / 1440) * 1440;
        return Rules.Shifts!.Select(s => day + s[0]).Append(day + 1440 + Rules.Shifts![0][0]).Where(t => t > T).Min();
    }
}

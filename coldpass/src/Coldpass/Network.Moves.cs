namespace Coldpass;

/// <summary>Deciding which bags should travel, and sending them.</summary>
public sealed partial class Network
{
    /// <summary>Each morning the main centre tops up its storage sites. Every method does this.</summary>
    void Supply()
    {
        foreach (var s in City.Sites.Where(s => !s.Collects))
        foreach (var kind in Enum.GetValues<Kind>())
        {
            var load = new List<Bag>();
            for (var g = 0; g < 8; g++)
            {
                var rate = Rate(s.Id, kind, g);
                var want = kind == Kind.Red ? (int)Math.Ceiling(rate * 8) + (g < 4 ? 1 : 0) : (int)Math.Round(rate * 3);
                var have = Bags.Count(b =>
                    b.Kind == kind && b.Group == g && ((b.Site == s.Id && b.State == BagState.Stored) || Trips.Any(t => t.To == s.Id && t.Bags.Contains(b.Id)))
                );
                if (have > want * 0.5)
                    continue;
                var keep = (int)Math.Ceiling(Rate("main", kind, g) * (kind == Kind.Red ? 3 : 1));
                var free = Bags.Where(b =>
                        b.Site == "main" && b.Kind == kind && b.Group == g && Usable(b) && !Planned(b.Id) && DaysLeft(b) > (kind == Kind.Red ? 12 : 1.5)
                    )
                    .OrderBy(b => b.Expires)
                    .ToList();
                load.AddRange(free.Take(Math.Max(0, Math.Min(want - have, free.Count - keep))));
            }
            if (load.Count > 0)
                Send("main", s.Id, kind, load, "supply");
        }
    }

    void Morning()
    {
        Plans.RemoveAll(p => p.Why != "urgent");
        if (Method.SeesStock)
        {
            Plans.AddRange(Suggest());
            if (Shortage() is { } help)
                Plans.Add(help);
            if (!ByHand)
                foreach (var p in Plans.Where(p => p.Why != "urgent").ToArray())
                    Approve(p.Id);
        }
        else if (Method.HasProof)
            // Nobody sees the whole network, but a storekeeper who notices an old bag can now send it back.
            foreach (
                var g in Bags.Where(b => !City.At(b.Site).Collects && Usable(b) && DaysLeft(b) < (b.Kind == Kind.Red ? 10 : 2) && luck.NextDouble() < 0.4)
                    .GroupBy(b => (b.Site, b.Kind))
                    .ToArray()
            )
                Send(g.Key.Site, "main", g.Key.Kind, [.. g], "return");
    }

    /// <summary>The chance that a bag is used before it expires, if <paramref name="ahead"/> older bags go first.</summary>
    public double Chance(string site, Kind kind, int group, int ahead, double days)
    {
        if (days <= 0)
            return 0;
        var need = ahead + 1 - (kind == Kind.Red ? Booked(site, group, days) : 0);
        if (need <= 0)
            return 1;
        double mean = Rate(site, kind, group) * days,
            term = Math.Exp(-mean),
            below = 0;
        for (var i = 0; i < need; i++)
        {
            below += term;
            term *= mean / (i + 1);
        }
        return Math.Clamp(1 - below, 0, 1);
    }

    /// <summary>
    /// Finds bags that will probably expire where they are and probably be used somewhere else.
    /// Takes the best single move, updates both queues, and repeats until no move is worth it.
    /// </summary>
    public List<Plan> Suggest()
    {
        const double LeastGain = 0.3,
            LeastTrip = 2 * City.TripCost; // the blood a trip should save must be worth twice what it costs
        var picked = new List<(Bag Bag, string To, double Here, double There)>();
        foreach (var kind in Enum.GetValues<Kind>())
            for (var g = 0; g < 8; g++)
            {
                var queues = City.Sites.ToDictionary(
                    s => s.Id,
                    s => Bags.Where(b => b.Site == s.Id && b.Kind == kind && b.Group == g && Usable(b) && !Planned(b.Id)).OrderBy(b => b.Expires).ToList()
                );
                var moved = new HashSet<int>();
                for (var round = 0; round < 40; round++)
                {
                    (Bag Bag, string To, double Here, double There)? best = null;
                    foreach (var (site, queue) in queues)
                        for (var i = 0; i < queue.Count; i++)
                        {
                            var b = queue[i];
                            var left = DaysLeft(b);
                            if (left > (kind == Kind.Red ? 14 : 3.2))
                                break;
                            if (moved.Contains(b.Id))
                                continue;
                            var here = Chance(site, kind, g, i, left);
                            if (here > 0.65)
                                continue;
                            foreach (var to in City.Sites)
                            {
                                if (to.Id == site || !MayMove(b, to.Id))
                                    continue;
                                var there = Chance(
                                    to.Id,
                                    kind,
                                    g,
                                    queues[to.Id].Count(x => x.Expires <= b.Expires),
                                    left - (City.Minutes(site, to.Id) + 10) / Day
                                );
                                if (there - here > LeastGain && (best is null || there - here > best.Value.There - best.Value.Here))
                                    best = (b, to.Id, here, there);
                            }
                        }
                    if (best is not { } m)
                        break;
                    queues[m.Bag.Site].Remove(m.Bag);
                    var q = queues[m.To];
                    q.Insert(q.Count(x => x.Expires <= m.Bag.Expires), m.Bag);
                    moved.Add(m.Bag.Id);
                    picked.Add(m);
                }
            }
        return
        [
            .. picked
                .GroupBy(m => (From: m.Bag.Site, m.To, m.Bag.Kind))
                .Where(x => x.Sum(m => m.There - m.Here) * (x.Key.Kind == Kind.Red ? City.RedPrice : City.PlateletPrice) >= LeastTrip)
                .Select(x => new Plan
                {
                    Id = NextId++,
                    From = x.Key.From,
                    To = x.Key.To,
                    Kind = x.Key.Kind,
                    MadeAt = T,
                    Minutes = City.Minutes(x.Key.From, x.Key.To),
                    Items = [.. x.Select(m => new PlanItem(m.Bag.Id, m.Bag.Code, m.Bag.Group, DaysLeft(m.Bag), m.Here, m.There))],
                })
                .OrderByDescending(p => p.Saves),
        ];
    }

    /// <summary>The main centre feeds three other sites. If it will run out of a group soon and the charity centre has plenty, ask for some now.</summary>
    Plan? Shortage()
    {
        const double Low = 3,
            Plenty = 12,
            Aim = 6;
        var items = new List<PlanItem>();
        var reasons = new List<string>();
        for (var g = 0; g < 8; g++)
        {
            List<Bag> At(string site) =>
                Bags.Where(b => b.Site == site && b.Kind == Kind.Red && b.Group == g && Usable(b) && !Planned(b.Id)).OrderBy(b => b.Expires).ToList();
            var need = City.Sites.Where(s => s.Group == "hospital").Sum(s => Rate(s.Id, Kind.Red, g));
            var have = At("main");
            if (have.Count / need >= Low || need < 0.4)
                continue;
            var theirs = At("charity");
            var rate = Rate("charity", Kind.Red, g) + Booked("charity", g, 14) / 14.0;
            var spare = theirs
                .Where(b => !b.Crossed && DaysLeft(b) > 10)
                .Take((int)Math.Max(0, theirs.Count - rate * Plenty))
                .Take((int)Math.Ceiling(need * Aim - have.Count))
                .ToList();
            if (spare.Count < 2)
                continue;
            reasons.Add($"{Blood.Groups[g]} for {have.Count / need:0.0} days");
            items.AddRange(spare.Select(b => new PlanItem(b.Id, b.Code, g, DaysLeft(b), Chance("charity", Kind.Red, g, theirs.IndexOf(b), DaysLeft(b)), 1)));
        }
        return items.Count == 0
            ? null
            : new()
            {
                Id = NextId++,
                From = "charity",
                To = "main",
                Kind = Kind.Red,
                Why = "shortage",
                MadeAt = T,
                Minutes = City.Minutes("charity", "main"),
                Items = items,
                Reason = $"The main hospital has only enough {string.Join(", ", reasons)}. The charity centre has plenty.",
            };
    }

    public Trip Approve(int plan)
    {
        var p = Plans.Find(x => x.Id == plan) ?? throw new NetworkError("That suggestion is no longer there.");
        Plans.Remove(p);
        var bags = p.Items.Select(i => Bag(i.Bag)).Where(Usable).ToList();
        if (bags.Count == 0)
            throw new NetworkError("Those bags have already been used.");
        if (p.Why != "urgent")
            Tally.Rescued += bags.Count;
        return Send(p.From, p.To, p.Kind, bags, p.Why);
    }

    public Trip Send(string from, string to, Kind kind, List<Bag> bags, string why)
    {
        var id = NextId++;
        var number = Enumerable.Range(1, 999).First(i => Colds.All(c => c.Id != $"box-{i}")); // the first box that isn't on the road
        var box = new Cold
        {
            Id = $"box-{number}",
            Name = $"Box {number}",
            Site = from,
            For = kind,
            Travels = true,
            Set = kind == Kind.Red ? 4 : 22,
            Temp = kind == Kind.Red ? 4.5 : 22,
            Top = kind == Kind.Red ? Limits.BoxTop : Limits.PlateletTop,
        };
        Colds.Add(box);
        var t = new Trip
        {
            Id = id,
            Box = box.Id,
            From = from,
            To = to,
            Kind = kind,
            Why = why,
            Bags = [.. bags.Select(b => b.Id)],
            Leaves = T + 10,
            Arrives = T + 10 + City.Minutes(from, to),
        };
        Trips.Add(t);
        Tally.Trips++;
        foreach (var b in bags)
        {
            Take(b);
            (b.State, b.Gap) = (BagState.Travelling, 0);
            if (!City.SameOwner(from, to))
                b.Crossed = true;
            if (!Method.HasProof)
                b.Proven = false;
            Put(b, box.Id);
        }
        if (!ByHand && Method.HasProof && luck.NextDouble() < 0.02)
        {
            if (luck.NextDouble() < 0.5)
                box.SensorOff = true;
            else
                box.Fault = "open";
        } // now and then a box is badly packed
        return t;
    }

    void Arrive(Trip t)
    {
        Trips.Remove(t);
        var box = Cold(t.Box);
        foreach (var id in t.Bags)
        {
            var b = Bag(id);
            Take(b);
            (b.Site, b.State) = (t.To, BagState.Stored);
            Put(b, HomeFor(t.To, b.Kind, b.Id));
            if (!Method.HasProof)
                continue;
            if (b.Gap > Limits.GapAllowed)
                Hold(b, $"{b.Gap:0} minutes of its trip have no reading");
            else if (b.Worst > Limits.AskAfter)
                Hold(b, $"It was above {box.Top} °C for {b.Worst:0} minutes on the road");
        }
        Colds.Remove(box);
        Alarms.RemoveAll(a => a.Cold == box.Id);
        var held = t.Bags.Count(id => Bag(id).Held is not null);
        Say?.Invoke(
            held > 0 ? "ask" : "good",
            held > 0
                ? $"{box.Name} reached {City.At(t.To).Name}. {held} of {t.Bags.Count} {(t.Bags.Count == 1 ? "bag" : "bags")} must wait for a decision."
                : $"{box.Name} reached {City.At(t.To).Name} with full proof, so it opened. {t.Bags.Count} {(t.Bags.Count == 1 ? "bag is" : "bags are")} on the shelf."
        );
        Fill(t.To, t.Kind);
    }

    /// <summary>After loading from disk, chance starts again from a fresh point. Nothing else is lost.</summary>
    public void Reseed(int seed) => luck = new Random(seed);
}

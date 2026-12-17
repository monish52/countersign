namespace Coldpass;

/// <summary>
/// The whole blood network as plain data, plus the rules that move it forward. The live server and the 90-day
/// comparison run this same code. It knows nothing about the web, the database or real time.
/// </summary>
public sealed partial class Network
{
    const double Day = 1440,
        Outside = 31;

    public double T { get; set; } // minutes since midnight on day 0
    public int Seed { get; set; } = 1;
    public Method Method { get; set; } = new(true, true);
    public Guess Guess { get; set; } = new(); // 1.6% of bags coming back gives about the 1.5% loss one Delhi study found
    public bool ByHand { get; set; } // true when a person approves and answers; false when the model does
    public bool Detailed { get; set; } // keeps each bag's history. Too heavy for the comparison
    public double KeepDays { get; set; } = 1e9; // how long a finished bag stays in memory when detailed
    public List<Bag> Bags { get; set; } = [];
    public List<Cold> Colds { get; set; } = [];
    public List<Trip> Trips { get; set; } = [];
    public List<Plan> Plans { get; set; } = [];
    public List<Need> Needs { get; set; } = [];
    public List<WardBag> Ward { get; set; } = [];
    public List<Alarm> Alarms { get; set; } = [];
    public List<Arrival> Today { get; set; } = [];
    public int NextArrival { get; set; }
    public int NextId { get; set; } = 1;
    public int NextBag { get; set; } = 20001;
    public Tally Tally { get; set; } = new();
    public List<int> GivenUp { get; set; } = []; // emergencies, once for each bag they never got
    public Dictionary<string, double> Belief { get; set; } = []; // how wrong the network's first idea of each site's demand is. 1 is right
    public Dictionary<string, double> Seek { get; set; } = []; // recent requests by site, kind and group, fading over 60 days

    Random luck = new(1);
    public Action<Seen>? Tell;
    public Action<string, string>? Say; // kind, text: for the live page

    public static Network Start(int seed, Method method, Guess? guess = null)
    {
        var n = new Network
        {
            Seed = seed,
            Method = method,
            Guess = guess ?? new(),
            luck = new Random(seed * 31 + 5),
        };
        foreach (var s in City.Sites)
        {
            for (var i = 1; i <= s.Fridges; i++)
                n.Colds.Add(
                    new()
                    {
                        Id = $"{s.Id}-{i}",
                        Name = s.Fridges == 1 ? $"{s.Name} fridge" : $"{s.Name} fridge {i}",
                        Site = s.Id,
                        For = Kind.Red,
                        Set = 4,
                        Temp = 4,
                        Top = Limits.FridgeTop,
                    }
                );
            n.Colds.Add(
                new()
                {
                    Id = $"{s.Id}-p",
                    Name = $"{s.Name} platelet shaker",
                    Site = s.Id,
                    For = Kind.Platelets,
                    Set = 22,
                    Temp = 22,
                    Top = Limits.PlateletTop,
                }
            );
        }
        n.PlanDay(0);
        return n;
    }

    public Cold Cold(string id) => Colds.Find(c => c.Id == id) ?? throw new NetworkError("There is no such fridge or box.");

    public Bag Bag(int id) => Bags.Find(b => b.Id == id) ?? throw new NotFound("This bag is gone. It was used, or thrown away.");

    // ------------------------------------------------------------------ time

    public void RunTo(double until, double step)
    {
        while (T < until - 1e-9)
            Step(Math.Min(step, until - T));
    }

    public void Step(double dt)
    {
        var before = T;
        T += dt;
        if (Math.Floor(T / Day) > Math.Floor(before / Day))
            PlanDay((int)Math.Floor(T / Day));
        while (NextArrival < Today.Count && Today[NextArrival].At <= T)
        {
            var a = Today[NextArrival++];
            if (a.Donation)
                Collect(a);
            else
                Ask(a.Site, a.Kind, a.Group, booked: a.Booked);
        }
        foreach (var c in Colds.ToArray())
            Warm(c, dt);
        foreach (var t in Trips.Where(t => t.Arrives <= T).ToArray())
            Arrive(t);
        foreach (var w in Ward.Where(w => w.Until <= T).ToArray())
            LeaveWard(w);
        if (Crossed(before, 60, 0))
            EveryHour();
        if (Crossed(before, Day, 7 * 60))
            Supply();
        if (Crossed(before, Day, 7.5 * 60))
            Morning();
    }

    bool Crossed(double before, double every, double at) => Math.Floor((T - at) / every) > Math.Floor((before - at) / every);

    /// <summary>Donations and requests for one day. They depend only on the seed and the day, so every method faces the same ones.</summary>
    void PlanDay(int d)
    {
        var r = new Random(Seed * 100_003 + d);
        var list = new List<Arrival>();
        double At(double from, double to) => d * Day + (from + r.NextDouble() * (to - from)) * 60;
        foreach (var s in City.Sites)
        {
            var give = Poisson(r, s.DonationsADay) + (d % 7 == 5 ? Poisson(r, s.Camp) : 0);
            for (var i = 0; i < give; i++)
                list.Add(new(At(9, 17), s.Id, true, Kind.Red, Pick(r), r.NextDouble() < s.SplitShare, false));
            for (var i = Poisson(r, s.RedADay); i > 0; i--)
                list.Add(new(At(8, 22), s.Id, false, Kind.Red, Pick(r), false, false));
            for (var i = Poisson(r, s.PlateletsADay); i > 0; i--)
                list.Add(new(At(8, 22), s.Id, false, Kind.Platelets, Pick(r), false, false));
            for (var p = 0; p < s.BookedPatients; p++)
                if (DueDay(p) == d % 21)
                    for (var k = 0; k < 2; k++)
                        list.Add(new(d * Day + 600, s.Id, false, Kind.Red, PatientGroup(p), false, true));
        }
        list.Sort((a, b) => a.At.CompareTo(b.At));
        (Today, NextArrival) = (list, 0);
    }

    // Regular patients with an inherited blood disorder: two bags every three weeks, known in advance.
    static int DueDay(int patient) => patient * 13 % 21;

    static int PatientGroup(int patient) =>
        (patient * 7 % 10) switch
        {
            < 4 => 0,
            < 7 => 1,
            < 9 => 2,
            _ => 3,
        };

    int Booked(string site, int group, double days)
    {
        var today = (int)(T / Day);
        var n = 0;
        for (var p = 0; p < City.At(site).BookedPatients; p++)
        {
            var wait = ((DueDay(p) - today) % 21 + 21) % 21;
            if (PatientGroup(p) == group && wait <= days && !(wait == 0 && T % Day > 600))
                n += 2;
        }
        return n;
    }

    static int Poisson(Random r, double mean)
    {
        if (mean <= 0)
            return 0;
        double l = Math.Exp(-mean),
            p = 1;
        var k = 0;
        do
        {
            k++;
            p *= r.NextDouble();
        } while (p > l);
        return k - 1;
    }

    static int Pick(Random r)
    {
        var x = r.NextDouble();
        for (var i = 0; i < 7; i++)
            if ((x -= Blood.Mix[i]) < 0)
                return i;
        return 7;
    }

    // ------------------------------------------------------------------ bags

    void Collect(Arrival a)
    {
        Make(Kind.Red);
        if (a.Split)
            Make(Kind.Platelets);
        void Make(Kind k)
        {
            var b = new Bag
            {
                Id = NextBag++,
                Kind = k,
                Group = a.Group,
                Site = a.Site,
                Born = T,
                Ready = T + Day,
                Expires = T + Blood.LifeDays(k) * Day,
            };
            Bags.Add(b);
            Put(b, HomeFor(a.Site, k, b.Id));
            if (k == Kind.Red)
                Tally.RedMade++;
            else
                Tally.PlateletsMade++;
        }
    }

    string HomeFor(string site, Kind k, int id) => k == Kind.Platelets ? $"{site}-p" : $"{site}-{1 + id % City.At(site).Fridges}";

    void Put(Bag b, string place)
    {
        (b.Place, b.Spell) = (place, 0);
        if (!Detailed)
            return;
        b.Stays.Add(new() { Place = place, From = T });
        Tell?.Invoke(new(SeenTypes.In, T, place, b.Code));
    }

    void Take(Bag b)
    {
        if (!Detailed)
            return;
        if (b.Stays.Count > 0)
            b.Stays[^1].To = T;
        Tell?.Invoke(new(SeenTypes.Out, T, b.Place, b.Code));
    }

    void Finish(Bag b, BagState how, string why)
    {
        if (b.State is BagState.Stored or BagState.Travelling)
            Take(b);
        (b.State, b.End, b.EndWhy, b.Held) = (how, T, why, null);
        foreach (var p in Plans)
            p.Items.RemoveAll(i => i.Bag == b.Id);
        Plans.RemoveAll(p => p.Items.Count == 0);
        if (!Detailed)
            Bags.Remove(b);
    }

    void Lose(Bag b) => Tally.Lost += b.Kind == Kind.Red ? City.RedPrice : City.PlateletPrice;

    public bool Usable(Bag b) => b.State == BagState.Stored && b.Held is null && b.Ready <= T && b.Expires > T;

    /// <summary>The oldest bag that fits, at one site. Exact group first, then a group that suits.</summary>
    Bag? Oldest(string site, Kind kind, int group, bool exact, double minLife = 0)
    {
        Bag? best = null;
        foreach (var b in Bags)
            if (
                b.Site == site
                && b.Kind == kind
                && Usable(b)
                && b.Expires > T + minLife
                && (b.Group == group || (!exact && kind == Kind.Red && Blood.Suits(b.Group, group)))
                && (best is null || b.Expires < best.Expires)
            )
                best = b;
        return best;
    }

    void EveryHour()
    {
        foreach (var b in Bags.Where(b => b.State == BagState.Stored && b.Expires <= T).ToArray())
        {
            if (b.Kind == Kind.Red)
                Tally.RedExpired++;
            else
                Tally.PlateletsExpired++;
            Lose(b);
            Finish(b, BagState.Expired, "Expired on the shelf");
        }
        foreach (var n in Needs.Where(n => T - n.At > Limits.GiveUp).ToArray())
        {
            Forget(n);
            if (n.Emergency is { } e)
                GivenUp.Add(e);
            Tally.Unmet++;
            Say?.Invoke("bad", $"{City.At(n.Site).Name} never got the {Blood.Groups[n.Group]} it asked for.");
        }
        // Ask again for anything still missing, in case a suggestion was turned down or its bag went to someone nearer.
        foreach (var n in Needs.Where(n => n.Coming is null || (!Planned(n.Coming.Value) && Trips.All(t => !t.Bags.Contains(n.Coming.Value)))).ToArray())
        {
            n.Coming = null;
            if (Method.SeesStock)
                Find(n);
        }
        if (Detailed)
            Bags.RemoveAll(b => b.End < T - KeepDays * Day);
        if (!ByHand)
        {
            var hour = T % Day / 60;
            var fate = new Random(Seed * 1_000_003 + (int)(T / 60)); // the same fridges fail at the same hour under every method
            foreach (var c in Colds.Where(c => !c.Travels && c.For == Kind.Red))
            {
                double chance = fate.NextDouble(),
                    sort = fate.NextDouble();
                if (c.Fault is null && chance < Guess.FaultsAYear / 365 / 24)
                {
                    (c.Fault, c.FaultSince) = (sort < 0.75 ? "open" : "broken", T);
                    c.FixAt = Method.HasProof ? T + 10 + AnswerTime(hour) : NextRound();
                }
            }
            foreach (var b in Bags.Where(b => b.Held is not null && b.State == BagState.Stored && T - b.HeldSince > 60).ToArray())
                Decide(b.Id, b.Worst <= Limits.ThrowAfter && luck.NextDouble() < 0.8);
        }
    }

    double AnswerTime(double hour) =>
        12 * (hour is < 8 or > 20 ? 1.8 : 1) * Math.Exp(0.7 * Math.Sqrt(-2 * Math.Log(1 - luck.NextDouble())) * Math.Cos(Math.Tau * luck.NextDouble()));

    double NextRound()
    {
        var start = Math.Floor(T / Day) * Day;
        return new[] { start + 540, start + 1260, start + Day + 540 }.First(x => x > T);
    } // with paper, someone looks at 09:00 and 21:00
}

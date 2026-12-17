namespace Coldpass;

/// <summary>What hospitals ask for, and what happens on the wards.</summary>
public sealed partial class Network
{
    static string Key(string site, Kind k, int g) => $"{site}|{(int)k}|{g}";

    public void Ask(string site, Kind kind, int group, int? emergency = null, bool booked = false)
    {
        Tally.Asked++;
        if (!booked)
            Count(site, kind, group); // booked patients are known in advance, so counting them here would count them twice
        var b = Oldest(site, kind, group, true) ?? Oldest(site, kind, group, false);
        if (b is not null)
        {
            Issue(b);
            return;
        }
        var need = new Need
        {
            Id = NextId++,
            Site = site,
            Kind = kind,
            Group = group,
            At = T,
            Emergency = emergency,
        };
        Needs.Add(need);
        Find(need);
    }

    void Count(string site, Kind kind, int group)
    {
        var key = Key(site, kind, group);
        var last = Seek.GetValueOrDefault(key + "|t", T);
        Seek[key] = Seek.GetValueOrDefault(key) * Math.Exp(-(T - last) / (60 * Day)) + 1;
        Seek[key + "|t"] = T;
    }

    /// <summary>Requests a day for one group at one site: what was seen lately, steadied by the site's long-run average.</summary>
    public double Rate(string site, Kind kind, int group)
    {
        var s = City.At(site);
        var usual = (kind == Kind.Red ? s.RedADay : s.PlateletsADay) * Blood.Mix[group] * Belief.GetValueOrDefault(site, 1);
        var key = Key(site, kind, group);
        var seen = Seek.GetValueOrDefault(key) * Math.Exp(-(T - Seek.GetValueOrDefault(key + "|t", T)) / (60 * Day));
        // Old requests fade away, so they are divided by the number of days that are left after the same fading.
        var days = 60 * (1 - Math.Exp(-T / Day / 60));
        return (seen + usual * 30) / (days + 30);
    }

    /// <summary>Looks for a bag elsewhere. With shared stock the network answers; without it somebody has to phone round.</summary>
    void Find(Need n)
    {
        if (!Method.SeesStock && luck.NextDouble() > Guess.PhonePercent / 100)
            return;
        var best = Bags.Where(b =>
                b.Kind == n.Kind
                && b.Site != n.Site
                && Usable(b)
                && MayMove(b, n.Site)
                && !Planned(b.Id)
                && (b.Group == n.Group || (n.Kind == Kind.Red && Blood.Suits(b.Group, n.Group)))
            )
            .Where(b => b.Expires > T + City.Minutes(b.Site, n.Site) + 60)
            .OrderBy(b => City.Minutes(b.Site, n.Site) + (b.Group == n.Group ? 0 : 15))
            .ThenBy(b => b.Expires)
            .FirstOrDefault();
        if (best is null)
            return;
        n.Coming = best.Id;
        var plan = Plans.Find(p => p.Why == "urgent" && p.From == best.Site && p.To == n.Site && p.Kind == n.Kind);
        if (plan is null)
            Plans.Add(
                plan = new()
                {
                    Id = NextId++,
                    From = best.Site,
                    To = n.Site,
                    Kind = n.Kind,
                    Why = "urgent",
                    MadeAt = T,
                    Minutes = City.Minutes(best.Site, n.Site),
                }
            );
        plan.Items.Add(new(best.Id, best.Code, best.Group, DaysLeft(best), 0, 1));
        if (!ByHand)
            Approve(plan.Id);
    }

    public bool Planned(int bag) => Plans.Any(p => p.Items.Any(i => i.Bag == bag));

    public double DaysLeft(Bag b) => (b.Expires - T) / Day;

    /// <summary>Whether a bag may go to another site at all, under the rules and the proof it carries.</summary>
    public bool MayMove(Bag b, string to)
    {
        if (!City.SameOwner(b.Site, to))
            return !b.Crossed;
        // A centre takes back a bag it sent out only if someone can show it stayed cold.
        return City.At(b.Site).Collects || (Method.HasProof && b.Proven);
    }

    void Issue(Bag b)
    {
        if (b.Worst > Limits.AskAfter && !Method.HasProof)
            Tally.WarmUnnoticed++;
        var fate = new Random(HashOf(Seed, b.Id, b.TimesOut++)); // the same bags come back under every method
        var back = fate.NextDouble() < Guess.ReturnPercent / 100;
        Take(b);
        (b.State, b.Place) = (BagState.Ward, $"{b.Site}-ward");
        Ward.Add(
            new()
            {
                Bag = b.Id,
                Out = T,
                ComesBack = back,
                Until = T + (back ? 20 + fate.NextDouble() * 160 : 60 + fate.NextDouble() * 120),
            }
        );
    }

    static int HashOf(int a, int b, int c) => unchecked(((a * 7_000_003 + b) * 486_187_739) + c * 104_729);

    void LeaveWard(WardBag w)
    {
        Ward.Remove(w);
        var b = Bag(w.Bag);
        if (!w.ComesBack)
        {
            Finish(b, BagState.Used, $"Given to a patient at {City.At(b.Site).Name}");
            return;
        }
        Return(b, T - w.Out, Method.HasProof);
    }

    /// <summary>A ward didn't need the bag. In a ward box with a sensor it can go back on the shelf. Without one it can't.</summary>
    void Return(Bag b, double minutes, bool inBox)
    {
        var name = City.At(b.Site).Name;
        if (!inBox && minutes > Limits.ReturnWindow)
        {
            Tally.Refused++;
            Lose(b);
            Finish(b, BagState.Discarded, $"Back from a ward after {minutes:0} minutes with no proof it stayed cold");
            Say?.Invoke("bad", $"{b.Code} came back to {name} with no proof it stayed cold, so it was thrown away.");
            return;
        }
        if (Detailed && inBox)
        {
            // The ward box's own readings, every ten minutes while the bag was out.
            var box = $"{b.Site}-wardbox";
            Tell?.Invoke(new(SeenTypes.In, T - minutes, box, b.Code));
            for (var at = T - minutes; at <= T; at += 10)
                Tell?.Invoke(new(SeenTypes.Reading, at, box, b.Code, Math.Round(4.2 + (b.Id * 7 + (int)at) % 16 / 10.0, 1), "°C"));
            Tell?.Invoke(new(SeenTypes.Out, T, box, b.Code));
            b.Stays.Add(
                new()
                {
                    Place = box,
                    From = T - minutes,
                    To = T,
                }
            );
        }
        b.State = BagState.Stored;
        Put(b, HomeFor(b.Site, b.Kind, b.Id));
        Tally.BackInUse++;
        if (inBox)
            Say?.Invoke("good", $"{b.Code} came back to {name} unused. Its box proved it stayed cold, so it is on the shelf again.");
        Fill(b.Site, b.Kind);
    }

    /// <summary>
    /// For the live page: a ward sends back the bag it has had longest, with or without the box. If that was only minutes ago,
    /// the clock moves on to 45 minutes after it left, because a bag back within half an hour needs no proof.
    /// </summary>
    public Bag SendBack(bool inBox)
    {
        var w = Ward.Where(w => Bag(w.Bag).Kind == Kind.Red).OrderBy(w => w.Out).FirstOrDefault()
            ?? throw new NetworkError("No ward has a bag right now. Wait for the next request.");
        Ward.Remove(w);
        if (T < w.Out + 45)
            RunTo(w.Out + 45, 1);
        var b = Bag(w.Bag);
        Return(b, T - w.Out, inBox);
        return b;
    }

    /// <summary>Closes a request, met or not. A suggestion made only for it goes too, so nobody ships blood that isn't needed any more.</summary>
    void Forget(Need n)
    {
        Needs.Remove(n);
        foreach (var p in Plans.Where(p => p.Why == "urgent"))
            p.Items.RemoveAll(i => i.Bag == n.Coming);
        Plans.RemoveAll(p => p.Items.Count == 0);
    }

    void Fill(string site, Kind kind)
    {
        foreach (var n in Needs.Where(n => n.Site == site && n.Kind == kind).OrderBy(n => n.At).ToArray())
        {
            var b = Oldest(site, kind, n.Group, true) ?? Oldest(site, kind, n.Group, false);
            if (b is null)
                continue;
            Forget(n);
            Issue(b);
        }
    }
}

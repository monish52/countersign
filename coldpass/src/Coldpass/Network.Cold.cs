namespace Coldpass;

/// <summary>Fridges, boxes and their sensors: how they warm up, what they sign, and when a bag has to wait for a person.</summary>
public sealed partial class Network
{
    void Warm(Cold c, double dt)
    {
        if (c.FixAt <= T)
            Close(c);
        var (goal, rate) = c.Fault switch
        {
            "open" => (Outside, 0.02),
            "broken" => (Outside, 0.004),
            _ => (c.Set + 0.5 * Math.Sin(T / 83 + c.Id.Length * 2 + c.Id[^1]) + 0.25 * Math.Sin(T / 19 + c.Id[0]), 0.08),
        }; // the gentle swing of a real compressor
        c.Temp += (goal - c.Temp) * (1 - Math.Exp(-rate * dt));
        c.Peak = Math.Max(c.Peak, c.Temp);
        var hot = c.Temp > c.Top;
        c.Hot = hot ? c.Hot + dt : 0;
        if (hot || c.SensorOff)
            foreach (var b in Bags)
            {
                if (b.Place != c.Id || b.State is not (BagState.Stored or BagState.Travelling))
                    continue;
                if (hot)
                {
                    b.Spell += dt;
                    b.Worst = Math.Max(b.Worst, b.Spell);
                }
                if (c.SensorOff)
                    b.Gap += dt;
                // A box is judged when it arrives. A shelf has no arrival, so it is judged all the time.
                if (c.Travels || !Method.HasProof || b.Held is not null)
                    continue;
                if (b.Spell > Limits.AskAfter)
                    Hold(b, $"It was above {c.Top} °C for over {Limits.AskAfter} minutes in {c.Name}");
                else if (c.SensorOff && b.Gap > Limits.GapAllowed && T - c.LastSigned > Limits.FridgeReads + Limits.GapAllowed)
                    Hold(b, $"{c.Name} has sent no reading for over an hour");
            }

        if (Detailed && !c.SensorOff && T - c.LastSigned >= (c.Travels ? Limits.BoxReads : Limits.FridgeReads) - 1e-6)
        {
            Tell?.Invoke(new(SeenTypes.Reading, T, c.Id, null, Math.Round(c.Peak, 1), "°C"));
            (c.LastSigned, c.Peak) = (T, c.Temp);
        }
        if (ByHand)
            Watch(c, hot);
    }

    void Watch(Cold c, bool hot)
    {
        var a = Alarms.Find(x => x.Cold == c.Id);
        if (c.Fault is null && !c.SensorOff)
        {
            if (a is not null && !hot)
                Alarms.Remove(a);
            return;
        }
        if (a is null)
        {
            if (!hot && !c.SensorOff)
                return;
            Alarms.Add(
                new()
                {
                    Id = NextId++,
                    Cold = c.Id,
                    Since = T,
                    Text = c.SensorOff ? $"{c.Name} has stopped sending readings" : $"{c.Name} is above {c.Top} °C",
                }
            );
            Say?.Invoke("bad", c.SensorOff ? $"{c.Name} has stopped sending readings." : $"{c.Name} went above {c.Top} °C.");
        }
        else if (a.Level < 2 && T - a.Since > 10 * (a.Level + 1))
        {
            a.Level++;
            Say?.Invoke("bad", $"Nobody answered for {c.Name}. Asking the {(a.Level == 1 ? "medical officer" : "manager on call")}.");
        }
    }

    public void Open(string cold, string fault = "open")
    {
        var c = Cold(cold);
        if (c.Fault is not null)
            return;
        (c.Fault, c.FaultSince) = (fault, T);
        if (fault == "open")
            Tell?.Invoke(new(SeenTypes.Opened, T, c.Id, null, Math.Round(c.Temp, 1), "°C"));
    }

    public void Close(Cold c)
    {
        if (c.Fault is null)
        {
            c.FixAt = null;
            return;
        }
        (c.Fault, c.FixAt) = (null, null);
        Tell?.Invoke(new(SeenTypes.Closed, T, c.Id, null, Math.Round(c.Temp, 1), "°C"));
    }

    public void Unplug(string cold)
    {
        var c = Cold(cold);
        if (c.SensorOff)
            return;
        c.SensorOff = true;
        Tell?.Invoke(new(SeenTypes.Lost, T, c.Id));
    }

    public void Replug(Cold c)
    {
        if (!c.SensorOff)
            return;
        c.SensorOff = false;
        c.LastSigned = -1e9;
        c.Peak = c.Temp;
        Tell?.Invoke(new(SeenTypes.Back, T, c.Id));
    }

    /// <param name="quiet">When many bags are held for one reason, the caller says so once.</param>
    public void Hold(Bag b, string why, bool quiet = false)
    {
        (b.Held, b.HeldSince, b.Proven) = (why, T, false);
        if (!quiet)
            Say?.Invoke("ask", $"{b.Code} is held: {Lower(why)}.");
    }

    static string Lower(string s) => char.ToLowerInvariant(s[0]) + s[1..];

    public void Decide(int bag, bool release)
    {
        var b = Bag(bag);
        if (b.Held is null)
            throw new NetworkError("Someone already decided this bag.");
        Tell?.Invoke(new(SeenTypes.Decided, T, b.Place, b.Code, release ? 1 : 0, "released"));
        if (release)
        {
            (b.Held, b.Worst, b.Gap, b.Spell) = (null, 0, 0, 0);
            Fill(b.Site, b.Kind);
        }
        else
        {
            Tally.Spoiled++;
            Lose(b);
            Finish(b, BagState.Discarded, b.Held);
        }
    }
}

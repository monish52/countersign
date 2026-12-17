using System.Diagnostics;
using Countersign.Core;
using Microsoft.AspNetCore.SignalR;

namespace Coldpass;

public sealed class NetworkHub : Hub;

/// <summary>Runs the network against the clock, signs what each fridge and box saw, and tells the screens.</summary>
public sealed class Engine : BackgroundService
{
    const int WarmUpDays = 70,
        SignedDays = 44;
    readonly object gate = new();
    readonly Store store;
    readonly IHubContext<NetworkHub> hub;
    readonly ILogger<Engine> log;
    readonly List<BoxEvent> fresh = [];
    readonly Dictionary<string, List<double[]>> trails = [];
    Saved s = new();
    long records;
    bool notSaving;

    public Engine(Store store, IHubContext<NetworkHub> hub, ILogger<Engine> log)
    {
        (this.store, this.hub, this.log) = (store, hub, log);
        if (store.Load() is { } saved)
        {
            s = saved;
            s.Network.Reseed(Environment.TickCount);
            Listen();
            records = store.CountRecords();
        }
        else
            Reset();
    }

    Network N => s.Network;

    long Real(double t) => s.DayZero + (long)Math.Round(t * 60_000);

    double Unreal(long ms) => (ms - s.DayZero) / 60_000.0;

    void Listen()
    {
        N.Tell = e =>
        {
            fresh.Add(store.Sign(e.Place, e.Type, Real(e.At), e.Bag, e.Value, e.Unit));
            records++;
            if (e.Type == SeenTypes.Reading && e.Place.StartsWith("box-"))
            {
                if (!trails.TryGetValue(e.Place, out var t))
                    trails[e.Place] = t = [];
                t.Add([e.At, e.Value!.Value]);
            }
        };
        N.Say = (kind, text) =>
        {
            s.Notes.Insert(
                0,
                new()
                {
                    Id = s.NextNote++,
                    At = N.T,
                    Kind = kind,
                    Text = text,
                }
            );
            if (s.Notes.Count > 60)
                s.Notes.RemoveRange(60, s.Notes.Count - 60);
        };
    }

    /// <summary>Plays ten weeks of ordinary work first, so shelves, histories and proofs are real. Then switches on shared stock.</summary>
    public void Reset()
    {
        lock (gate)
        {
            log.LogInformation("Setting up the practice network. This takes a few seconds.");
            store.Clear();
            fresh.Clear();
            trails.Clear();
            records = 0;
            var speed = s.Speed;
            var n = Network.Start(6, new(false, true)); // picked from 60 tries because its first morning shows every kind of move
            (n.Detailed, n.KeepDays) = (true, 1);
            s = new()
            {
                Network = n,
                Speed = speed,
                DayZero = new DateTimeOffset(DateTime.Today.AddDays(-WarmUpDays)).ToUnixTimeMilliseconds(),
            };
            n.RunTo((WarmUpDays - SignedDays) * 1440, 5);
            Listen();
            n.RunTo(WarmUpDays * 1440 + 6 * 60, 5);
            n.ByHand = true; // from here on, faults and answers come from people
            n.RunTo(WarmUpDays * 1440 + 7 * 60 + 25, 5);
            (n.Method, n.Tally) = (new(true, true), new());
            // Anything still waiting for the model's own answer now waits for a person.
            foreach (var c in n.Colds)
                c.FixAt = null;
            s.Notes.Clear();
            s.OpenedAt = n.T;
            N.Say!("good", "Shared stock was switched on this morning. The first suggestions arrive at 07:30.");
            Save();
            log.LogInformation("Ready: {Bags} bags and {Records} signed records.", n.Bags.Count, records);
        }
    }

    void Save()
    {
        store.Save(s, fresh);
        fresh.Clear();
        notSaving = false;
    }

    public void Advance(double minutes)
    {
        lock (gate)
        {
            N.RunTo(N.T + minutes, 1);
            if (s.Emergency is not { Done: null } e || N.Needs.Any(x => x.Emergency == e.Id))
                return;
            (e.Done, e.Missed) = (N.T, N.GivenUp.Count(x => x == e.Id));
            N.GivenUp.RemoveAll(x => x == e.Id);
            var name = City.At(e.Site).Name;
            if (e.Missed == 0)
                N.Say!("good", $"The emergency at {name} has all {e.Units} bags.");
            else
                N.Say!("bad", $"The emergency at {name} got {e.Units - e.Missed} of {e.Units} bags. {e.Missed} never came.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var clock = Stopwatch.StartNew();
        var last = clock.Elapsed;
        for (var tick = 1; !stop.IsCancellationRequested; tick++)
        {
            await Task.Delay(80, stop).ContinueWith(_ => { }, CancellationToken.None);
            var passed = Math.Min(0.5, (clock.Elapsed - last).TotalSeconds);
            last = clock.Elapsed;
            object view;
            try
            {
                lock (gate)
                {
                    if (s.Running)
                        Advance(passed * Pace());
                    foreach (var gone in trails.Keys.Where(k => N.Colds.All(c => c.Id != k)).ToList())
                        trails.Remove(gone);
                    if (tick % 12 == 0)
                        Save();
                    if (tick % 3 != 0)
                        continue;
                    view = View();
                }
                await hub.Clients.All.SendAsync("network", view, stop);
            }
            catch (OperationCanceledException) { } // the program is closing
            catch (Exception e)
            {
                // One bad moment must not stop the network. Unsaved records stay in memory and are tried again.
                notSaving = fresh.Count > 0;
                log.LogError(e, "The network loop failed. {Count} records are waiting to be saved.", fresh.Count);
                await Task.Delay(1000, stop).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
        lock (gate)
            Save();
    }

    /// <summary>Left alone, time slows down while something needs watching and speeds up when nothing does.</summary>
    double Pace() =>
        s.Speed > 0 ? s.Speed
        : N.Alarms.Count > 0 ? 1.5
        : N.Trips.Count > 0 || N.Plans.Count > 0 ? 3
        : 20;

    T Do<T>(Func<T> work)
    {
        lock (gate)
        {
            var r = work();
            Save();
            return r;
        }
    }

    void Do(Action work) =>
        Do(() =>
        {
            work();
            return 0;
        });

    // ---------------------------------------------------------------- what people can do

    public void Clock(bool? running, double? speed) =>
        Do(() =>
        {
            s.Running = running ?? s.Running;
            s.Speed = Math.Clamp(speed ?? s.Speed, 0, 120);
        });

    public void Approve(int plan) =>
        Do(() =>
        {
            var t = N.Approve(plan);
            N.Say!(
                "good",
                $"{N.Cold(t.Box).Name} is leaving {City.At(t.From).Name} for {City.At(t.To).Name} with {t.Bags.Count} {(t.Bags.Count == 1 ? "bag" : "bags")}."
            );
        });

    public void Decline(int plan) =>
        Do(() =>
        {
            if (N.Plans.RemoveAll(p => p.Id == plan) == 0)
                throw new NetworkError("That suggestion is no longer there.");
        });

    /// <summary>Approves everything of one kind. A suggestion whose bags were used in the meantime is dropped, and the rest still go.</summary>
    public int ApproveAll(string why) =>
        Do(() =>
        {
            var sent = 0;
            foreach (var p in N.Plans.Where(p => why == "all" || p.Why == why).ToArray())
                try
                {
                    N.Approve(p.Id);
                    sent++;
                }
                catch (NetworkError e)
                {
                    log.LogInformation("A suggestion was skipped: {Reason}", e.Message);
                }
            return sent;
        });

    public void Open(string cold) => Do(() => N.Open(cold));

    public void Break(string cold) => Do(() => N.Open(cold, "broken"));

    public void Unplug(string cold) => Do(() => N.Unplug(cold));

    public void Answer(string cold) =>
        Do(() =>
        {
            var c = N.Cold(cold);
            var was = c.Fault;
            N.Close(c);
            N.Replug(c);
            N.Alarms.RemoveAll(a => a.Cold == cold && c.Temp <= c.Top);
            N.Say!(
                "good",
                was is null ? $"{c.Name} is sending readings again."
                    : was == "open" ? $"Someone closed {c.Name}. It is cooling down."
                    : $"{c.Name} was repaired. It is cooling down."
            );
        });

    public string SendBack(bool inBox) => Do(() => N.SendBack(inBox).Code);

    /// <summary>Decides every held bag that has the same reason as this one: usually everything from one box.</summary>
    public void DecideAlike(int bag, bool release)
    {
        lock (gate)
        {
            var b = N.Bag(bag);
            foreach (var id in N.Bags.Where(x => x.Held is not null && x.Held == b.Held && x.Site == b.Site).Select(x => x.Id).ToList())
                Decide(id, release);
        }
    }

    public void Decide(int bag, bool release) =>
        Do(() =>
        {
            if (release && WasChanged(N.Bag(bag)))
                throw new NetworkError("A record for this bag was changed after it was signed. It can't be released until someone explains that.");
            var code = N.Bag(bag).Code;
            N.Decide(bag, release);
            N.Say!(release ? "good" : "bad", release ? $"The medical officer released {code}." : $"The medical officer discarded {code}.");
        });

    public void StartEmergency(string site, int group, int units) =>
        Do(() =>
        {
            City.At(site); // throws before anything is changed, because a request from nowhere could never be met or removed
            if (units is < 1 or > 20 || group is < 0 or > 7)
                throw new NetworkError("Ask for 1 to 20 bags of one group.");
            if (s.Emergency is { Done: null })
                throw new NetworkError("One emergency is already open.");
            var id = s.NextNote++;
            for (var i = 0; i < units; i++)
                N.Ask(site, Kind.Red, group, id);
            var missing = N.Needs.Count(n => n.Emergency == id);
            s.Emergency = new()
            {
                Id = id,
                Site = site,
                Group = group,
                Units = units,
                Here = units - missing,
                At = N.T,
            };
            N.Say!("ask", $"Emergency at {City.At(site).Name}: {units} bags that suit {Blood.Groups[group]}. {units - missing} were on the shelf.");
        });

    public void Tamper(string device, long seq, double value)
    {
        lock (gate)
        {
            Save();
            store.Tamper(device, seq, value);
        }
    }

    public object Verify()
    {
        Dictionary<string, string> keys;
        lock (gate)
        {
            Save();
            keys = store.CopyKeys();
        }
        var (count, problems) = store.Verify(keys);
        // A changed record proves nothing, so every bag that leans on one is taken off the shelf.
        lock (gate)
        {
            var devices = problems.Select(p => p.Device).ToHashSet();
            var suspect = N
                .Bags.Where(b => b.State == BagState.Stored && b.Held is null && b.Stays.Any(x => devices.Contains(x.Place)))
                .ToList()
                .Where(WasChanged)
                .ToList();
            foreach (var b in suspect)
                N.Hold(b, "One of its records was changed after it was signed", quiet: true);
            if (suspect.Count > 0)
                N.Say!(
                    "bad",
                    $"Records were changed after they were signed. {suspect.Count} {(suspect.Count == 1 ? "bag leans" : "bags lean")} on them and came off the shelf."
                );
        }
        return new
        {
            count,
            problems = problems
                .Take(20)
                .Select(p => new
                {
                    device = Passport.NameOf(p.Device),
                    p.Problem.Seq,
                    p.Problem.Detail,
                }),
            more = Math.Max(0, problems.Count - 20),
        };
    }

    // ---------------------------------------------------------------- what the screens see

    bool WasChanged(Bag b) => Proof(b) is var p && (p.Legs.Any(l => !l.Signed) || p.Problems.Any(x => x.Contains("changed after")));

    PassportView Proof(Bag b) =>
        Passport.Build(b, N.T, store.Moves(b.Code), (place, from, to) => store.Between(place, Real(from), Real(to)), store.Fits, Real, Unreal);

    public object Bag(int id)
    {
        lock (gate)
        {
            Save();
            var b = N.Bag(id);
            return new
            {
                bag = Row(b),
                b.EndWhy,
                b.End,
                b.HeldSince,
                passport = Proof(b),
                now = N.T,
            };
        }
    }

    object Row(Bag b) =>
        new
        {
            b.Id,
            b.Code,
            kind = b.Kind == Kind.Red ? "red" : "platelets",
            group = Blood.Groups[b.Group],
            b.Site,
            place = b.State is BagState.Stored or BagState.Travelling ? Passport.NameOf(b.Place) : "",
            state = b.State.ToString().ToLowerInvariant(),
            left = Math.Round(N.DaysLeft(b), 2),
            b.Born,
            b.Expires,
            testing = b.Ready > N.T,
            held = b.Held,
            b.Crossed,
            life = Blood.LifeDays(b.Kind),
            chance = b.State == BagState.Stored && b.Held is null
                ? (double?)
                    Math.Round(
                        N.Chance(
                            b.Site,
                            b.Kind,
                            b.Group,
                            N.Bags.Count(x =>
                                x.Site == b.Site
                                && x.Kind == b.Kind
                                && x.Group == b.Group
                                && x.State == BagState.Stored
                                && (x.Expires < b.Expires || (x.Expires == b.Expires && x.Id < b.Id))
                            ),
                            N.DaysLeft(b)
                        ),
                        2
                    )
                : null,
        };

    public object Stock()
    {
        lock (gate)
            return N.Bags.Where(b => b.State is BagState.Stored or BagState.Travelling).OrderBy(b => b.Expires).Select(Row).ToList();
    }

    public object View()
    {
        lock (gate)
        {
            var t = N.T;
            return new
            {
                t,
                s.DayZero,
                s.Running,
                s.Speed,
                pace = s.Running ? Pace() : 0,
                s.OpenedAt,
                records,
                notSaving,
                sites = City
                    .Sites.Select(x =>
                    {
                        var here = N.Bags.Where(b => b.Site == x.Id && b.State == BagState.Stored).ToList();
                        return new
                        {
                            x.Id,
                            x.Name,
                            owner = x.Group,
                            x.X,
                            x.Y,
                            red = here.Count(b => b.Kind == Kind.Red),
                            platelets = here.Count(b => b.Kind == Kind.Platelets),
                            old = here.Count(b => N.DaysLeft(b) < (b.Kind == Kind.Red ? 7 : 1.5)),
                            held = here.Count(b => b.Held is not null),
                            waiting = N.Needs.Count(n => n.Site == x.Id),
                            colds = N.Colds.Where(c => c.Site == x.Id && !c.Travels).Select(Show).ToList(),
                        };
                    })
                    .ToList(),
                trips = N
                    .Trips.Select(p => new
                    {
                        p.Id,
                        box = Show(N.Cold(p.Box)),
                        p.From,
                        p.To,
                        kind = p.Kind == Kind.Red ? "red" : "platelets",
                        p.Why,
                        p.Leaves,
                        p.Arrives,
                        bags = p.Bags.Count,
                        gap = p.Bags.Max(i => N.Bag(i).Gap),
                        trail = trails.GetValueOrDefault(p.Box, []).ToList(),
                    })
                    .ToList(),
                plans = N
                    .Plans.Select(p => new
                    {
                        p.Id,
                        p.From,
                        p.To,
                        kind = p.Kind == Kind.Red ? "red" : "platelets",
                        p.Why,
                        p.Reason,
                        p.Minutes,
                        p.MadeAt,
                        p.Saves,
                        items = p
                            .Items.Select(i => new
                            {
                                i.Bag,
                                i.Code,
                                group = Blood.Groups[i.Group],
                                i.DaysLeft,
                                i.Here,
                                i.There,
                            })
                            .ToList(),
                    })
                    .ToList(),
                alarms = N
                    .Alarms.Select(a => new
                    {
                        a.Id,
                        a.Cold,
                        a.Text,
                        a.Since,
                        a.Level,
                    })
                    .ToList(),
                held = N.Bags.Where(b => b.Held is not null && b.State == BagState.Stored).Select(Row).ToList(),
                wards = N.Ward.Count(w => N.Bag(w.Bag).Kind == Kind.Red),
                needs = N.Needs.Count,
                emergency = s.Emergency is { } e
                    ? new
                    {
                        e.Id,
                        e.Site,
                        group = Blood.Groups[e.Group],
                        e.Units,
                        e.Here,
                        e.At,
                        e.Done,
                        e.Missed,
                        missing = N.Needs.Count(n => n.Emergency == e.Id),
                        coming = N.Trips.Count(p => p.Why == "urgent" && p.To == e.Site),
                    }
                    : null,
                tally = N.Tally with
                { },
                notes = s.Notes.Take(14).ToList(),
            };
        }
    }

    static object Show(Cold c) =>
        new
        {
            c.Id,
            c.Name,
            kind = c.For == Kind.Red ? "red" : "platelets",
            temp = Math.Round(c.Temp, 1),
            c.Top,
            c.Fault,
            c.SensorOff,
            hot = Math.Round(c.Hot),
        };
}

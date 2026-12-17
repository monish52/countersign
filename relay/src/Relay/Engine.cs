using System.Diagnostics;
using System.Globalization;
using Countersign.Core;
using Microsoft.AspNetCore.SignalR;

namespace Relay;

public sealed class LabHub : Hub;

public sealed class LabError(string message) : Exception(message);

/// <summary>Runs the lab against the clock, signs what each station did, and tells the screens.</summary>
public sealed partial class Engine : BackgroundService
{
    const int MostTubes = 200; // several times a normal day, and few enough to plan for on a small host

    readonly object gate = new();
    readonly Store store;
    readonly IHubContext<LabHub> hub;
    readonly ILogger<Engine> log;
    readonly Random luck = new();
    readonly List<BoxEvent> unsaved = [];
    BoxLog chain = null!;
    Saved s = new();
    List<Block> plan = [];
    Dictionary<int, double> finish = [];
    bool stale = true,
        notSaving;

    public Engine(Store store, IHubContext<LabHub> hub, ILogger<Engine> log)
    {
        (this.store, this.hub, this.log) = (store, hub, log);
        if (store.Load() is { } saved)
        {
            s = saved;
            OpenLog();
            log.LogInformation("Carrying on from {Time}.", TimeSpan.FromMinutes(540 + s.World.T).ToString(@"hh\:mm", CultureInfo.InvariantCulture));
        }
        else
            Reset();
    }

    void OpenLog()
    {
        var (seq, hash) = store.Head();
        chain = new("RELAY-1", store.Key(), seq, hash);
    }

    public void Reset()
    {
        lock (gate)
        {
            store.Clear();
            unsaved.Clear();
            OpenLog();
            s = new()
            {
                World = World.NewLab(),
                DayStart = new DateTimeOffset(DateTime.Today.AddHours(9)).ToUnixTimeMilliseconds(),
                Speed = s.Speed,
            };
            AddOrder("strength", 8, "B-2612-20", false, 540, 0, weakTube: 1); // one tube in this batch is too weak on purpose
            AddOrder("water", 5, "B-2612-21", false, 600, 0);
            AddOrder("dissolve", 4, "B-2612-18", true, 210, 12);
            AddOrder("strength", 6, "B-2612-22", false, 720, 95);
            stale = true;
            Save();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var clock = Stopwatch.StartNew();
        var last = clock.Elapsed;
        for (var tick = 1; !stop.IsCancellationRequested; tick++)
        {
            await Task.Delay(80, stop).ContinueWith(_ => { }, CancellationToken.None);
            var passed = Math.Min(1, (clock.Elapsed - last).TotalSeconds);
            last = clock.Elapsed;
            object view;
            try
            {
                lock (gate)
                {
                    if (s.Running)
                        Advance(passed * s.Speed / 60);
                    if (unsaved.Count > 0 || tick % 60 == 0)
                        Save();
                    if (tick % 3 != 0)
                        continue;
                    view = View();
                }
                await hub.Clients.All.SendAsync("lab", view, stop);
            }
            catch (OperationCanceledException) { } // the program is closing
            catch (Exception e)
            {
                // One bad moment must not stop the lab. Unsaved records stay in memory and are tried again.
                notSaving = unsaved.Count > 0;
                log.LogError(e, "The lab loop failed. {Count} records are waiting to be saved.", unsaved.Count);
                await Task.Delay(1000, stop).ContinueWith(_ => { }, CancellationToken.None);
            }
        }
        lock (gate)
            Save();
    }

    /// <summary>Moves the lab forward. With nothing to do its clock waits, so the day doesn't slip away while people talk.</summary>
    public void Advance(double minutes)
    {
        lock (gate)
            if (!s.World.AllDone)
                s.World.RunTo(s.World.T + minutes, Planner.Chooser(s.Mode, Explain), luck, Happened);
    }

    void Save()
    {
        store.Save(s, unsaved);
        unsaved.Clear();
        notSaving = false;
    }

    /// <summary>Checks the stored history against what this lab knows it signed.</summary>
    public (int Count, List<ChainProblem> Problems) Verify()
    {
        lock (gate)
        {
            Save();
            return store.Verify((chain.LastSeq, chain.LastHash));
        }
    }

    // ---------------------------------------------------------------- what people can do

    public void Clock(bool? running, double? speed)
    {
        lock (gate)
        {
            s.Running = running ?? s.Running;
            s.Speed = Math.Clamp(speed ?? s.Speed, 10, 1200);
        }
    }

    public void Mode(PlanMode m)
    {
        lock (gate)
        {
            s.Mode = m;
            Say(
                "plan",
                m switch
                {
                    PlanMode.Ahead => "The planner looks ahead again.",
                    PlanMode.Urgent => "The planner now takes urgent work first, without looking ahead.",
                    _ => "The planner now takes work in the order it came.",
                }
            );
        }
    }

    public string NewOrder(string recipeId, int count, string batch, bool urgent, double dueIn)
    {
        if (count is < 1 or > 40)
            throw new LabError("An order can have 1 to 40 tubes.");
        if (string.IsNullOrWhiteSpace(batch) || batch.Length > 40)
            throw new LabError("Give the batch, in 40 letters or fewer.");
        if (!double.IsFinite(dueIn))
            throw new LabError("Say when it is needed.");
        lock (gate)
        {
            if (s.World.Tubes.Count(t => t.StepsLeft > 0) + count > MostTubes)
                throw new LabError("The lab is full. Wait for some tests to finish.");
            var o = AddOrder(recipeId, count, batch.Trim(), urgent, s.World.T + Math.Clamp(dueIn, 30, 2880), s.World.T);
            Say("order", $"{o.Id}: {count} {(count == 1 ? "tube" : "tubes")} for {o.Name.ToLowerInvariant()}, batch {o.Batch}{(urgent ? ", urgent" : "")}.");
            stale = true;
            Save();
            return o.Id;
        }
    }

    Order AddOrder(string recipeId, int count, string batch, bool urgent, double due, double arrives, int weakTube = -1)
    {
        var r = store.Recipes().FirstOrDefault(x => x.Id == recipeId) ?? throw new LabError("That test doesn't exist.");
        var o = new Order
        {
            Id = $"R-{s.Orders.Count + 1:000}",
            RecipeId = r.Id,
            Name = r.Name,
            Batch = batch,
            Urgent = urgent,
            Due = due,
            Arrives = arrives,
        };
        s.Orders.Add(o);
        for (var i = 0; i < count; i++)
        {
            var id = s.NextTube++;
            s.World.Tubes.Add(
                new()
                {
                    Id = id,
                    Name = $"T-{id}",
                    OrderId = o.Id,
                    Steps = r.Steps,
                    Arrives = arrives,
                    Due = due,
                    Urgent = urgent,
                    Phase = Phase.Coming,
                    Strength = i == weakTube ? 96.3 : Math.Round(99.8 + (luck.NextDouble() - 0.5) * 2, 1),
                }
            );
        }
        return o;
    }

    public void Break(string id)
    {
        lock (gate)
        {
            if (s.World.StationAt(id) is not { } x)
                throw new LabError("There is no such station.");
            if (x.Down)
                throw new LabError($"{x.Name} is already broken.");
            s.World.Break(id, 1e6, Happened);
            Save();
        }
    }

    public void Answer(int id, string answer)
    {
        lock (gate)
        {
            var a = s.Asks.FirstOrDefault(x => x.Id == id && x.Answer is null) ?? throw new LabError("Someone already answered that.");
            if (!a.Choices.Contains(answer))
                throw new LabError("That isn't one of the choices.");
            a.Answer = answer;
            var w = s.World;
            var t = a.Tube is { } n ? w.Tube(n) : null;
            SignEvent("decision", t?.Name ?? StationName(a.Station!), answer);
            if (a.Kind == "repair")
                w.Repair(a.Station!, Happened);
            else if (a.Kind == "dropped" && answer == a.Choices[0])
                (t!.At, t.Phase, t.Since, t.HeldAt) = (World.In, Phase.Ready, w.T, null);
            else if (a.Kind == "failed" && answer == a.Choices[0])
            {
                // A retest is a new tube with its own record. The failing result stays where it is.
                var again = t!.Copy();
                again.Retests++;
                (again.Id, again.Name, again.Step, again.At, again.Phase, again.Arrives, again.DoneAt, again.OnHold, again.Urgent, again.Due) = (
                    s.NextTube++,
                    $"{t.Name.Split(' ')[0]} retest {again.Retests}",
                    0,
                    World.In,
                    Phase.Coming,
                    w.T,
                    null,
                    false,
                    true,
                    w.T + 240
                );
                w.Tubes.Add(again);
            }
            else if (a.Kind == "failed")
                w.Hold(t!.OrderId);
            Say("person", $"{a.Title}. A person chose: {answer.ToLowerInvariant()}.");
            stale = true;
            Save();
        }
    }
}

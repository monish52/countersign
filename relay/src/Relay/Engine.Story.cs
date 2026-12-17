using System.Globalization;
using Countersign.Core;

namespace Relay;

/// <summary>Turns what the lab did into signed records, notes in plain words and questions for a person.</summary>
public sealed partial class Engine
{
    void Explain(World w, Choice c)
    {
        var best = c.Options[0];
        s.Decisions.Insert(
            0,
            new()
            {
                Id = s.NextId++,
                At = w.T,
                Text = Words(c.Move),
                Why = Reason(w, c),
                Tried = c.Options.Count,
                Options = [.. c.Options.Take(5).Select(o => new Scored(Words(o.Move), Math.Round(o.Cost - best.Cost)))],
            }
        );
        if (s.Decisions.Count > 40)
            s.Decisions.RemoveRange(40, s.Decisions.Count - 40);
    }

    /// <summary>Facts about the chosen tube that a person can check. The choice itself comes from the trial runs.</summary>
    static string Reason(World w, Choice c)
    {
        static double Left(Tube t) => t.Steps.Skip(t.Step).Sum(x => x.Minutes);
        var t = w.Tube(c.Move.Tube);
        var others = c.Options.Skip(1).Select(o => w.Tube(o.Move.Tube)).Where(o => o.Id != t.Id).ToList();
        var from = w.StationAt(t.At)?.Name;
        if (t.Urgent && others.Any(o => !o.Urgent))
            return "It is urgent.";
        if (w.StationAt(t.At) is { Down: true })
            return $"{from} is broken, so its tubes have to move.";
        if (t.OnHold)
            return "A person put its batch on hold.";
        if (t.StepsLeft == 0)
            return $"It is finished, and moving it frees {from}.";
        if (others.Count > 0 && others.All(o => Left(o) < Left(t)))
            return $"It has the most work left, {Left(t):0} minutes, so it pays to start it early.";
        return from is null ? $"{w.StationAt(c.Move.To)?.Name} is free for it." : $"It frees {from} and gives {w.StationAt(c.Move.To)?.Name} something to do.";
    }

    string Words(Move m) =>
        m.To switch
        {
            World.Out => $"Take {NameOf(m.Tube)} to the finished rack",
            World.In => $"Put {NameOf(m.Tube)} back on the rack",
            _ => $"Take {NameOf(m.Tube)} to {StationName(m.To)}",
        };

    string NameOf(int tube) => s.World.Tube(tube).Name;

    string StationName(string id) =>
        s.World.StationAt(id)?.Name
        ?? id switch
        {
            World.In => "the rack",
            World.Out => "the finished rack",
            _ => id,
        };

    void Happened(Event e)
    {
        stale = true;
        var t = e.Tube is { } id ? s.World.Tube(id) : null;
        switch (e.Kind)
        {
            case Happening.Picked when e.Station == World.In:
                Sign(EventTypes.Scan, e.At, t!, "scan", null, null);
                break;
            case Happening.Finished:
                Finished(e, t!);
                break;
            case Happening.Slipped:
                Say("fix", $"The gripper felt {t!.Name} slip. It stopped and gripped it again.");
                break;
            case Happening.Completed:
                if (s.World.Tubes.Where(x => x.OrderId == t!.OrderId).All(x => x.Phase is Phase.Done or Phase.Held))
                    Say(
                        "done",
                        $"Order {t!.OrderId} is {(s.World.Tubes.Any(x => x.OrderId == t.OrderId && x.OnHold) ? "on hold. Its tubes are on the finished rack" : "finished")}."
                    );
                break;
            case Happening.Dropped:
                SignEvent("dropped", t!.Name, StationName(e.Station));
                Say("broke", $"{t.Name} fell near {StationName(e.Station)}.");
                AskFor(
                    "dropped",
                    $"{t.Name} fell on the floor",
                    $"The robot dropped it near {StationName(e.Station)}. It can't see whether the tube is cracked.",
                    ["It's fine, put it back", "It's broken, remove it"],
                    t.Id,
                    null
                );
                break;
            case Happening.Broke:
                SignEvent("broke", StationName(e.Station), null);
                var stuck = s.World.Tubes.Count(x => x.At == e.Station);
                Say(
                    "broke",
                    $"{StationName(e.Station)} stopped. {stuck switch { 0 => "It was empty", 1 => "One tube was inside", _ => $"{stuck} tubes were inside" }}. The planner is choosing again."
                );
                AskFor(
                    "repair",
                    $"{StationName(e.Station)} needs a repair",
                    "The robot works around it until someone fixes it.",
                    ["It's repaired"],
                    null,
                    e.Station
                );
                break;
            case Happening.Repaired:
                SignEvent("repaired", StationName(e.Station), null);
                Say("done", $"{StationName(e.Station)} is back.");
                break;
        }
    }

    void Finished(Event e, Tube t)
    {
        s.Past.Add(new(e.Station, t.Id, e.Started, e.At));
        s.Past.RemoveAll(b => b.To < e.At - 240);
        switch (e.Step!.Kind)
        {
            case "scale":
                Sign(EventTypes.Weight, e.At, t, "scale", Math.Round(250 + (luck.NextDouble() - 0.5) * 3, 2), "mg");
                break;
            case "tester":
                var v = Math.Round(t.Strength + (luck.NextDouble() - 0.5) * 0.4, 1);
                Sign(EventTypes.Run, e.At, t, "tester", v, "%");
                if (v is >= 98 and <= 102)
                    break;
                Say("broke", $"{t.Name} failed its test: {v.ToString("F1", CultureInfo.InvariantCulture)} %.");
                AskFor(
                    "failed",
                    $"{t.Name} failed: {v.ToString("F1", CultureInfo.InvariantCulture)} %",
                    "The limit is 98 to 102 %. The failing result stays on the record whatever you choose.",
                    ["Test it again", "Hold the batch"],
                    t.Id,
                    null
                );
                break;
            default:
                Sign(e.Step.Kind, e.At, t, e.Step.Kind, Math.Round(e.At - e.Started, 1), "min");
                break;
        }
    }

    void Sign(string type, double at, Tube t, string step, double? value, string? unit) =>
        unsaved.Add(chain.Record(type, s.DayStart + (long)(at * 60_000), t.Name, step, value, unit));

    /// <summary>Something that happened with no reading: a breakdown, a dropped tube, a person's answer.</summary>
    void SignEvent(string type, string about, string? detail) => unsaved.Add(chain.Record(type, s.DayStart + (long)(s.World.T * 60_000), about, detail));

    void AskFor(string kind, string title, string detail, string[] choices, int? tube, string? station) =>
        s.Asks.Add(
            new()
            {
                Id = s.NextId++,
                Kind = kind,
                Title = title,
                Detail = detail,
                Choices = choices,
                Tube = tube,
                Station = station,
                At = s.World.T,
            }
        );

    void Say(string kind, string text)
    {
        s.Notes.Insert(
            0,
            new()
            {
                Id = s.NextId++,
                At = s.World.T,
                Kind = kind,
                Text = text,
            }
        );
        if (s.Notes.Count > 60)
            s.Notes.RemoveRange(60, s.Notes.Count - 60);
    }
}

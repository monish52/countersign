namespace Relay;

/// <summary>What the screens see. Every list is copied under the lock, because it is turned into text after the lock is let go.</summary>
public sealed partial class Engine
{
    public object View()
    {
        lock (gate)
        {
            var w = s.World;
            if (stale)
            {
                (plan, finish) = Planner.Forecast(w, s.Mode);
                stale = false;
            }
            var order = s.Orders.ToDictionary(o => o.Id);
            var done = w.Tubes.Where(t => t.Phase == Phase.Done).ToList();
            var arm = w.Carriers[0];
            return new
            {
                t = w.T,
                s.DayStart,
                s.Running,
                idle = w.AllDone,
                s.Speed,
                mode = s.Mode.ToString().ToLowerInvariant(),
                notSaving,
                stations = w
                    .Stations.Select(x => new
                    {
                        x.Id,
                        x.Name,
                        x.Kind,
                        x.Slots,
                        x.Down,
                    })
                    .ToList(),
                tubes = w
                    .Tubes.Where(t => t.Phase is not (Phase.Coming or Phase.Done))
                    .Select(t => new
                    {
                        t.Id,
                        t.Name,
                        t.OrderId,
                        t.At,
                        phase = t.Phase.ToString().ToLowerInvariant(),
                        t.Since,
                        t.FinishAt,
                        t.Urgent,
                        t.Step,
                        steps = t.Steps.Length,
                        recipe = order[t.OrderId].RecipeId,
                    })
                    .ToList(),
                arm = new
                {
                    arm.Tube,
                    arm.From,
                    arm.To,
                    arm.Start,
                    arm.End,
                    arm.At,
                    arm.Slipped,
                },
                finished = done.Count,
                onTime = done.Count(t => t.DoneAt <= t.Due),
                moves = w.MovesMade,
                records = chain.LastSeq,
                orders = s
                    .Orders.AsEnumerable()
                    .Reverse()
                    .Take(12)
                    .Select(o =>
                    {
                        var mine = w.Tubes.Where(t => t.OrderId == o.Id).ToList();
                        var ready = mine.Max(t => t.DoneAt ?? t.HeldAt ?? (finish.TryGetValue(t.Id, out var f) ? f : double.MaxValue));
                        return new
                        {
                            o.Id,
                            o.Name,
                            o.RecipeId,
                            o.Batch,
                            o.Urgent,
                            o.Due,
                            o.Arrives,
                            total = mine.Count,
                            done = mine.Count(t => t.Phase == Phase.Done),
                            over = mine.All(t => t.Phase is Phase.Done or Phase.Held),
                            held = mine.Any(t => t.OnHold),
                            ready = ready < double.MaxValue ? (double?)ready : null,
                        };
                    })
                    .ToList(),
                past = s.Past.ToList(),
                plan = plan.Where(b => b.From < w.T + 300).ToList(),
                names = w.Tubes.ToDictionary(
                    t => t.Id,
                    t => new
                    {
                        t.Name,
                        t.Urgent,
                        recipe = order[t.OrderId].RecipeId,
                    }
                ),
                asks = s.Asks.Where(a => a.Answer is null).ToList(),
                decisions = s.Decisions.Take(6).ToList(),
                notes = s.Notes.Take(14).ToList(),
            };
        }
    }
}

using Relay;
using Xunit.Abstractions;

namespace Relay.Tests;

public class WorldTests(ITestOutputHelper output)
{
    static World Day(int seed, Rules? rules = null)
    {
        var w = World.NewLab(rules);
        w.Tubes = Comparison.MakeDay(seed);
        return w;
    }

    /// <summary>Runs a day while checking, at every event, the things that must never happen.</summary>
    static World RunSafely(World w, PlanMode mode, int seed, Action<World>? at120 = null)
    {
        var running = new Dictionary<string, int>();
        void Watch(Event e)
        {
            foreach (var s in w.Stations)
            {
                Assert.True(
                    w.Tubes.Count(t => t.At == s.Id && t.Phase is Phase.Ready or Phase.Waiting or Phase.Running && t.At == s.Id) <= s.Slots,
                    $"{s.Id} holds too many at {e.At}"
                );
                if (s.Down)
                    Assert.DoesNotContain(w.Tubes, t => t.At == s.Id && t.Phase == Phase.Running);
                if (!s.AllAtOnce)
                    Assert.True(w.Tubes.Count(t => t.At == s.Id && t.Phase == Phase.Running) <= 1);
            }
            if (e.Kind == Happening.Started)
                Assert.Equal(w.StationAt(e.Station)!.Kind, e.Step!.Kind);
        }
        var choose = Planner.Chooser(mode);
        var luck = new Random(seed);
        w.RunTo(120, choose, luck, Watch);
        at120?.Invoke(w);
        w.RunTo(2880, choose, luck, Watch);
        return w;
    }

    [Theory]
    [InlineData(PlanMode.Queue)]
    [InlineData(PlanMode.Urgent)]
    [InlineData(PlanMode.Ahead)]
    public void Every_tube_is_finished_or_waiting_for_a_person(PlanMode mode)
    {
        for (var seed = 1; seed <= (mode == PlanMode.Ahead ? 3 : 25); seed++)
        {
            var w = RunSafely(Day(seed), mode, seed);
            Assert.True(
                w.AllDone,
                $"seed {seed}: {string.Join(", ", w.Tubes.Where(t => t.Phase is not (Phase.Done or Phase.Held)).Select(t => $"{t.Id} {t.Phase} at {t.At}"))}"
            );
            Assert.All(w.Tubes.Where(t => t.Phase == Phase.Done), t => Assert.Equal(t.Steps.Length, t.Step));
        }
    }

    [Fact]
    public void A_breakdown_loses_no_tube_and_the_cut_off_step_runs_again()
    {
        for (var seed = 1; seed <= 25; seed++)
            Assert.True(RunSafely(Day(seed), PlanMode.Urgent, seed, w => w.Break("test1", 180)).AllDone);

        var one = World.NewLab(new Rules { SlipRate = 0, DropRate = 0 });
        one.Tubes =
        [
            new()
            {
                Id = 1,
                Steps = [new("tester", 30)],
                Phase = Phase.Coming,
                Due = 999,
            },
        ];
        var started = new List<string>();
        void Note(Event e)
        {
            if (e.Kind == Happening.Started)
                started.Add(e.Station);
        }
        one.RunTo(15, Planner.Simple, null, Note);
        one.Break("test1", 500);
        one.RunTo(200, Planner.Simple, null, Note);
        Assert.Equal(["test1", "test2"], started);
        Assert.Equal(Phase.Done, one.Tubes[0].Phase);
    }

    [Fact]
    public void A_recipe_that_goes_back_to_an_earlier_station_does_not_jam()
    {
        var w = World.NewLab(new Rules { SlipRate = 0, DropRate = 0 });
        w.Tubes =
        [
            .. Enumerable
                .Range(1, 12)
                .Select(i => new Tube
                {
                    Id = i,
                    Steps = [new("scale", 3), new("prep", 5), new("scale", 3), new("prep", 5)],
                    Phase = Phase.Coming,
                    Due = 999,
                }),
        ];
        w.RunTo(3000, Planner.Simple);
        Assert.True(w.AllDone);
    }

    [Fact]
    public void The_planner_cannot_see_the_future()
    {
        // The same morning twice. Only what nobody could know yet is different: when the next tube comes and when the repair ends.
        static (double At, double[] Costs) FirstChoice(double nextArrival, double repairAfter)
        {
            var w = World.NewLab(new Rules { SlipRate = 0, DropRate = 0 });
            Tube New(int id, double arrives) =>
                new()
                {
                    Id = id,
                    Steps = Recipes.Standard[id % 3].Steps,
                    Arrives = arrives,
                    Urgent = id % 4 == 0,
                    Due = arrives + 300,
                    Phase = Phase.Coming,
                };
            w.Tubes = [.. Enumerable.Range(1, 8).Select(i => New(i, 0)), New(50, nextArrival)];
            w.RunTo(10, Planner.Simple);
            w.Break("test1", repairAfter);
            (double, double[])? first = null;
            w.RunTo(30, (lab, options) =>
            {
                var c = Planner.LookAhead(lab, options);
                first ??= (lab.T, [.. c.Options.Select(o => o.Cost)]);
                return c.Move;
            });
            return first!.Value;
        }
        var (at, costs) = FirstChoice(40, 60);
        var other = FirstChoice(400, 900);
        Assert.Equal(at, other.At);
        Assert.Equal(costs, other.Costs);
        Assert.True(costs.Length > 1);
    }

    [Fact]
    public void Holding_a_batch_stops_its_other_tubes_and_leaves_the_rest_alone()
    {
        var w = World.NewLab(new Rules { SlipRate = 0, DropRate = 0 });
        w.Tubes =
        [
            .. Enumerable
                .Range(1, 10)
                .Select(i => new Tube
                {
                    Id = i,
                    OrderId = i <= 6 ? "A" : "B",
                    Steps = Recipes.Standard[0].Steps,
                    Arrives = i == 6 ? 500 : 0,
                    Due = 999,
                    Phase = Phase.Coming,
                }),
        ];
        w.RunTo(40, Planner.Simple);
        w.Hold("A");
        var began = 0;
        w.RunTo(2000, Planner.Simple, null, e =>
        {
            if (e.Kind == Happening.Started && w.Tube(e.Tube!.Value).OrderId == "A")
                began++;
        });
        Assert.Equal(0, began);
        Assert.All(w.Tubes, t => Assert.Equal(t.OrderId == "A" ? Phase.Held : Phase.Done, t.Phase));
        Assert.All(w.Tubes.Where(t => t.OrderId == "A"), t => Assert.NotNull(t.HeldAt));
    }

    [Fact]
    public void Looking_ahead_never_changes_the_real_lab()
    {
        var w = Day(4);
        w.RunTo(100, Planner.Simple);
        var before = System.Text.Json.JsonSerializer.Serialize(w);
        Planner.Forecast(w);
        if (w.Candidates() is { Count: > 1 } o)
            Planner.LookAhead(w, o);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(w));
    }

    [Fact]
    public void People_stop_for_lunch_and_go_home()
    {
        var w = Day(2, Comparison.PeopleRules(new Assume()));
        w.RunTo(1440, Planner.Simple, null, e =>
        {
            if (e.Kind == Happening.Picked)
                Assert.True(e.At % 1440 is < 240 or (>= 285 and < 540), $"moved at {e.At}");
        });
    }

    [Fact]
    public void Planning_ahead_beats_the_simple_rules_on_the_same_days()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r = Comparison.Run(6, new Assume());
        foreach (var x in r)
            output.WriteLine($"{x.Name}: {x.Result}");
        output.WriteLine($"{clock.ElapsedMilliseconds} ms");
        double Hours(string id) => r.First(x => x.Id == id).Result.AverageHours;
        Assert.True(Hours("ahead") < Hours("queue"));
        Assert.True(Hours("ahead") < Hours("urgent")); // the stronger of the two simple rules
    }
}

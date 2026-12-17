using Coldpass;
using Xunit.Abstractions;

namespace Coldpass.Tests;

public class NetworkTests(ITestOutputHelper output)
{
    static readonly Method Both = new(true, true),
        Paper = new(false, false);

    /// <summary>A quiet network that a test controls: no arrivals, a person answers, bags placed by hand.</summary>
    static Network Quiet(Method? m = null)
    {
        var n = Network.Start(1, m ?? Both);
        (n.ByHand, n.Detailed) = (true, true);
        n.Today.Clear();
        n.T = 1440 + 480;
        return n;
    }

    static Bag Add(Network n, string site, double daysLeft, int group = 0, Kind kind = Kind.Red)
    {
        var b = new Bag
        {
            Id = n.NextBag++,
            Kind = kind,
            Group = group,
            Site = site,
            Place = kind == Kind.Red ? $"{site}-1" : $"{site}-p",
            Born = n.T - 5000,
            Ready = n.T - 1,
            Expires = n.T + daysLeft * 1440,
        };
        b.Stays.Add(new() { Place = b.Place, From = n.T - 5000 });
        n.Bags.Add(b);
        return b;
    }

    [Theory]
    [InlineData("O-", "AB+", true)]
    [InlineData("O-", "O-", true)]
    [InlineData("O+", "O-", false)]
    [InlineData("A+", "AB+", true)]
    [InlineData("AB+", "A+", false)]
    [InlineData("B-", "A+", false)]
    public void Groups_only_suit_the_right_patients(string donor, string patient, bool ok) =>
        Assert.Equal(ok, Blood.Suits(Array.IndexOf(Blood.Groups, donor), Array.IndexOf(Blood.Groups, patient)));

    [Fact]
    public void A_cold_trip_opens_and_the_bag_goes_on_the_shelf()
    {
        var n = Quiet();
        var b = Add(n, "main", 20);
        n.Send("main", "north", Kind.Red, [b], "supply");
        n.RunTo(n.T + 120, 1);
        Assert.Equal(("north", BagState.Stored, null), (b.Site, b.State, b.Held));
    }

    [Fact]
    public void An_open_lid_holds_the_bag_until_a_person_decides()
    {
        var n = Quiet();
        var b = Add(n, "charity", 20);
        var t = n.Send("charity", "north", Kind.Red, [b], "rescue");
        n.Open(t.Box);
        n.RunTo(n.T + 120, 1);
        Assert.NotNull(b.Held);
        Assert.False(n.Usable(b));
        n.Decide(b.Id, true);
        Assert.True(n.Usable(b));
    }

    [Fact]
    public void A_missing_reading_holds_the_bag_even_though_it_stayed_cold()
    {
        var n = Quiet();
        var b = Add(n, "main", 20);
        n.Unplug(n.Send("main", "north", Kind.Red, [b], "supply").Box);
        n.RunTo(n.T + 120, 1);
        Assert.Contains("no reading", b.Held);
        Assert.Equal(0, b.Worst);
    }

    [Fact]
    public void An_alarm_moves_up_when_nobody_answers_and_goes_away_when_fixed()
    {
        var n = Quiet();
        Add(n, "main", 20);
        n.Open("main-1");
        n.RunTo(n.T + 40, 1);
        Assert.Equal(2, Assert.Single(n.Alarms).Level);
        n.Close(n.Cold("main-1"));
        n.RunTo(n.T + 60, 1);
        Assert.Empty(n.Alarms);
    }

    [Fact]
    public void Proof_puts_a_returned_bag_back_and_paper_throws_it_away()
    {
        foreach (var (inBox, expected) in new[] { (true, BagState.Stored), (false, BagState.Discarded) })
        {
            var n = Quiet();
            var b = Add(n, "main", 20);
            n.Ask("main", Kind.Red, 0);
            Assert.Equal(BagState.Ward, b.State);
            n.SendBack(inBox);
            Assert.Equal(expected, b.State);
        }
    }

    [Fact]
    public void A_storage_site_can_send_a_bag_back_only_with_proof()
    {
        Assert.True(Quiet().MayMove(new() { Site = "north" }, "main"));
        Assert.False(Quiet(new(true, false)).MayMove(new() { Site = "north" }, "main"));
        Assert.False(Quiet().MayMove(new() { Site = "north", Proven = false }, "main"));
    }

    [Fact]
    public void A_bag_changes_owner_only_once()
    {
        var n = Quiet();
        var b = Add(n, "charity", 20);
        n.Send("charity", "main", Kind.Red, [b], "rescue");
        n.RunTo(n.T + 120, 1);
        Assert.False(n.MayMove(b, "charity"));
        Assert.True(n.MayMove(b, "north"));
    }

    [Fact]
    public void The_planner_moves_a_bag_from_where_it_would_expire_to_where_it_would_be_used()
    {
        var n = Quiet();
        for (var i = 0; i < 5; i++)
            Add(n, "coast", 4); // the small clinic uses about one of these in four days
        var plans = n.Suggest();
        var p = Assert.Single(plans);
        Assert.Equal("coast", p.From);
        Assert.All(p.Items, i => Assert.True(i.There > i.Here + 0.3));
        Assert.True(p.Items.Count is >= 2 and < 5); // it leaves one that will probably be used here
        Assert.Equal(5, n.Bags.Count(b => b.Site == "coast")); // suggesting changes nothing
    }

    [Fact]
    public void Bags_for_booked_patients_stay_where_they_are_needed()
    {
        var n = Quiet();
        var booked = Enumerable
            .Range(0, 21)
            .First(d =>
            {
                n.T = (60 + d) * 1440 + 480;
                return n.Chance("charity", Kind.Red, 0, 1, 1) == 1;
            });
        Assert.InRange(booked, 0, 20);
        Add(n, "charity", 1.2);
        Add(n, "charity", 1.2);
        Assert.Empty(n.Suggest());
    }

    [Fact]
    public void An_emergency_is_met_from_the_nearest_sites()
    {
        var n = Quiet();
        Add(n, "main", 20);
        Add(n, "charity", 20);
        Add(n, "east", 20);
        n.Ask("east", Kind.Red, 0);
        n.Ask("east", Kind.Red, 0);
        n.Ask("east", Kind.Red, 0);
        Assert.Equal(["charity", "main"], n.Plans.Select(p => p.From).Order());
        foreach (var p in n.Plans.ToArray())
            n.Approve(p.Id);
        n.RunTo(n.T + 180, 1);
        Assert.Empty(n.Needs);
    }

    [Fact]
    public void No_bag_is_lost_or_used_wrongly_in_a_long_run()
    {
        foreach (var (_, _, method) in Comparison.Methods)
            for (var seed = 1; seed <= 2; seed++)
            {
                var n = Network.Start(seed, method);
                n.Detailed = true;
                n.RunTo(80 * 1440, 10);
                Assert.Equal(n.Tally.RedMade + n.Tally.PlateletsMade, n.Bags.Count);
                foreach (var b in n.Bags)
                {
                    if (b.State == BagState.Used)
                        Assert.True(b.End <= b.Expires + 200, $"{b.Code} used after it expired");
                    if (b.State == BagState.Travelling)
                        Assert.Contains(n.Trips, t => t.Bags.Contains(b.Id));
                    if (b.State is BagState.Stored or BagState.Travelling)
                        Assert.True(b.Expires > n.T - 200);
                }
            }
    }

    [Fact]
    public void A_coming_shortage_is_filled_before_anyone_runs_out()
    {
        var n = Quiet();
        for (var i = 0; i < 120; i++)
            Add(n, "charity", 25 + i % 10);
        for (var i = 0; i < 4; i++)
            Add(n, "main", 25);
        n.RunTo(n.T + 1440, 5);
        var p = Assert.Single(n.Plans, p => p.Why == "shortage");
        Assert.InRange(p.Items.Count, 10, 60);
        Assert.Contains("O+", p.Reason);
    }

    [Fact]
    public void Four_ways_of_working_on_the_same_months()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r = Comparison.Run(12);
        foreach (var x in r)
            output.WriteLine($"{x.Name, -24} {x.Result} wasted {x.Result.Wasted:0.0}");
        output.WriteLine($"{clock.ElapsedMilliseconds} ms");
        double Wasted(string id) => r.First(x => x.Id == id).Result.Wasted;
        Assert.True(Wasted("both") < Wasted("stock"));
        Assert.True(Wasted("stock") < Wasted("paper"));
        Assert.All(r, x => Assert.Equal(r[0].Result.RedMade, x.Result.RedMade)); // the same donations every time
    }

    [Fact]
    public void A_fridge_that_stops_sending_readings_holds_its_bags()
    {
        var n = Quiet();
        var b = Add(n, "north", 20);
        n.RunTo(n.T + 61, 1); // one signed reading
        n.Unplug("north-1");
        n.RunTo(n.T + 30, 1);
        Assert.Null(b.Held); // readings come once an hour, so nothing is missing yet
        n.RunTo(n.T + 60, 1);
        Assert.Contains("no reading", b.Held);
        Assert.False(n.MayMove(b, "main")); // and it can't go back to the centre as if it had proof
    }

    [Fact]
    public void Two_warm_spells_add_up()
    {
        var n = Quiet();
        var b = Add(n, "main", 20);
        for (var i = 0; i < 2; i++)
        {
            while (n.Cold(b.Place).Hot < 20)
            {
                n.Open(b.Place);
                n.RunTo(n.T + 1, 1);
            }
            n.Close(n.Cold(b.Place));
            n.RunTo(n.T + 60, 1);
        }
        Assert.NotNull(b.Held);
    }

    [Fact]
    public void An_unmet_emergency_is_counted_as_unmet_and_its_plans_go()
    {
        var n = Quiet();
        Add(n, "main", 20);
        n.Ask("east", Kind.Red, 0, emergency: 7);
        n.Ask("east", Kind.Red, 0, emergency: 7);
        Assert.Single(n.Plans); // one bag was found. Nobody approves it
        n.RunTo(n.T + Limits.GiveUp + 61, 5);
        Assert.Equal([7, 7], n.GivenUp);
        Assert.DoesNotContain(n.Plans, p => p.Why == "urgent");
    }

    [Fact]
    public void The_first_idea_of_demand_fades_and_booked_patients_are_not_counted_twice()
    {
        var n = Network.Start(4, Both);
        n.Belief["charity"] = n.Belief["main"] = 0.5; // half the truth
        double Off(string site) => Enumerable.Range(0, 4).Sum(g => n.Rate(site, Kind.Red, g)) / (City.At(site).RedADay * Blood.Mix.Take(4).Sum());
        Assert.InRange(Off("main"), 0.45, 0.55);
        n.RunTo(120 * 1440, 10);
        Assert.InRange(Off("main"), 0.75, 1.1);
        Assert.InRange(Off("charity"), 0.75, 1.1);
    }
}

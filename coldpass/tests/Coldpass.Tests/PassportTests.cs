using Coldpass;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;

namespace Coldpass.Tests;

/// <summary>Checks the proof against real signed records in a real database file.</summary>
public sealed class PassportTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "coldpass-" + Guid.NewGuid().ToString("N")[..8]);
    readonly Store store;
    readonly Network n = Network.Start(3, new(true, true));
    readonly List<Countersign.Core.BoxEvent> fresh = [];

    public PassportTests()
    {
        store = new(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Database"] = Path.Combine(folder, "test.db") }).Build(),
            new HostingEnvironment { ContentRootPath = folder }
        );
        n.Detailed = true;
        n.Tell = e => fresh.Add(store.Sign(e.Place, e.Type, (long)(e.At * 60_000), e.Bag, e.Value, e.Unit));
    }

    PassportView Proof(Bag b)
    {
        store.Save(new() { Network = n }, fresh);
        fresh.Clear();
        return Passport.Build(
            b,
            n.T,
            store.Moves(b.Code),
            (p, from, to) => store.Between(p, (long)(from * 60_000), (long)(to * 60_000)),
            store.Fits,
            t => (long)(t * 60_000),
            ms => ms / 60_000.0
        );
    }

    [Fact]
    public void The_proof_agrees_with_the_live_network_for_every_bag()
    {
        n.RunTo(20 * 1440, 5);
        foreach (var b in n.Bags.Where(b => b.State is BagState.Stored or BagState.Travelling).ToList())
        {
            var p = Proof(b);
            Assert.True(
                p.Proven == (b.Held is null),
                $"{b.Code}: live says {b.Held ?? "fine"}, proof says {string.Join(" ", p.Problems)} worst {b.Worst} gap {b.Gap}; {string.Join("; ", p.Legs.Where(l => l.Sort == "box").Select(l => $"{l.From:0}-{l.To:0}: " + string.Join(",", l.Readings.Select(r => $"{r.At - l.From:0}={r.Value}"))))}"
            );
        }
        Assert.Empty(store.Verify(store.CopyKeys()).Problems);
    }

    [Fact]
    public void A_release_explains_a_warm_trip_but_does_not_hide_it()
    {
        n.ByHand = true;
        n.RunTo(3 * 1440, 5);
        var b = n.Bags.First(b => b.Site == "main" && b.Kind == Kind.Red && n.Usable(b));
        n.Open(n.Send("main", "north", Kind.Red, [b], "supply").Box);
        n.RunTo(n.T + 120, 1);
        Assert.False(Proof(b).Proven);
        n.Decide(b.Id, true);
        var after = Proof(b);
        Assert.True(after.Proven);
        Assert.Contains(after.Accepted, x => x.Contains("above 10"));
        Assert.NotNull(after.ReleasedAt);
    }

    [Fact]
    public void Editing_a_warm_reading_breaks_the_proof_and_the_log()
    {
        n.ByHand = true;
        n.RunTo(3 * 1440, 5);
        var b = n.Bags.First(b => b.Site == "main" && b.Kind == Kind.Red && n.Usable(b));
        var t = n.Send("main", "north", Kind.Red, [b], "supply");
        n.Open(t.Box);
        n.RunTo(n.T + 120, 1);
        var proof = Proof(b);
        Assert.False(proof.Proven);
        var warm = proof.Legs.First(l => l.Sort == "box").Readings.First(r => r.Value > 10);
        store.Tamper(t.Box, warm.Seq, 5);
        Assert.Contains(Proof(b).Problems, p => p.Contains("changed after it was signed"));
        Assert.Contains(store.Verify(store.CopyKeys()).Problems, p => p.Problem.Seq == warm.Seq);
    }

    [Fact]
    public void Rewriting_where_a_bag_has_been_does_not_help()
    {
        n.ByHand = true;
        n.RunTo(3 * 1440, 5);
        var b = n.Bags.First(b => b.Site == "main" && b.Kind == Kind.Red && n.Usable(b));
        var t = n.Send("main", "north", Kind.Red, [b], "supply");
        n.Open(t.Box);
        n.RunTo(n.T + 120, 1);
        // Someone with the database removes the warm trip from the network's own notes, and takes away the hold.
        b.Stays.RemoveAll(s => s.Place == t.Box);
        b.Held = null;
        var p = Proof(b);
        Assert.False(p.Proven); // the signed records still show the trip
        Assert.Contains(p.Legs, l => l.Place == t.Box && l.Warmest > 10);
        b.Place = "north-p";
        Assert.Contains(Proof(b).Problems, x => x.Contains("the signed records say"));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException) { }
    }
}

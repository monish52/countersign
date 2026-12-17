using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Core;
using Countersign.Server;
using Dapper;
using static Countersign.Tests.ServerTests;

namespace Countersign.Tests;

/// <summary>Every number on the dashboard has to be one somebody could count by hand.</summary>
public class ReportTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    const long Hour = 3_600_000;

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    async Task<JsonElement> Overview() => await (await server.As("farah")).GetFromJsonAsync<JsonElement>("/api/overview");

    static (int Machine, int Photo, int Typed, int Explained, int Unexplained) Counts(JsonElement o)
    {
        var r = o.GetProperty("readings");
        int N(string k) => r.GetProperty(k).GetInt32();
        return (N("fromMachine"), N("fromPhoto"), N("typed"), N("explained"), N("unexplained"));
    }

    [Fact]
    public async Task Readings_are_counted_by_how_they_got_here_and_what_became_of_them()
    {
        var before = Counts(await Overview());
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera, paper: false);
        BoxEvent silent = log.Record(EventTypes.Weight, Now, id, "before", 1.88, "g"),
            spilled = log.Record(EventTypes.Weight, Now, id, "before", 1.99, "g");
        await Deliver(box, silent, spilled, log.Record(EventTypes.Scan, Now, id, "scan"), log.Record(EventTypes.Weight, Now, id, "before", 2.0092, "g"));
        await meera.PutAsJsonAsync($"/api/samples/{id}/readings/{spilled.BoxId}/{spilled.Seq}/not-used", new { reason = "Spilled" });
        await meera.PutAsJsonAsync($"/api/samples/{id}/typed/after", new { value = 1.9611 });
        Assert.True((await meera.PostAsJsonAsync($"/api/samples/{id}/finish", new { code = "1234" })).IsSuccessStatusCode);

        var now = Counts(await Overview());
        Assert.Equal((before.Machine + 3, before.Photo, before.Typed + 1, before.Explained + 1, before.Unexplained + 1), now);
    }

    [Fact]
    public async Task A_plate_that_never_came_back_is_on_the_dashboard_until_somebody_collects_it()
    {
        var meera = await server.As("meera");
        var answer = await (
            await meera.PostAsJsonAsync(
                "/api/samples",
                new
                {
                    product = "Filling room 9, air plate",
                    batch = "AIR",
                    methodId = "air-plate",
                }
            )
        ).Content.ReadFromJsonAsync<JsonElement>();
        var id = answer.GetProperty("id").GetString()!;
        bool Listed(JsonElement o) => o.GetProperty("overdue").EnumerateArray().Any(p => p.GetProperty("id").GetString() == id);
        var (log, box) = await server.Box();
        await Deliver(box, log.Record(EventTypes.PlateLabel, Now - 23 * Hour, id, "label"));
        Assert.False(Listed(await Overview()));
        (log, box) = await server.Box();
        await Deliver(box, log.Record(EventTypes.PlateLabel, Now - 25 * Hour, id, "label"));
        Assert.True(Listed(await Overview()));
        (log, box) = await server.Box();
        await Deliver(box, log.Record(EventTypes.Scan, Now, id, "collect", unit: "ROOM-9"));
        Assert.False(Listed(await Overview()));
    }

    [Fact]
    public async Task Only_a_machine_that_should_keep_talking_can_go_quiet()
    {
        var (log, box) = await server.Box();
        using (var c = new Db(server.Database).Open()) // the practice incubator spoke a few minutes ago
            c.Execute("DELETE FROM events WHERE machine = 'IN-01'");
        await Deliver(
            box,
            log.Record(EventTypes.Temperature, Now - 13 * Hour, null, null, 32.4, "°C", machine: "IN-01"),
            log.Record(EventTypes.Value, Now - 13 * Hour, null, null, 5.02, "pH", machine: "PH-01")
        );
        Assert.Equal(["IN-01"], (await Overview()).GetProperty("quiet").EnumerateArray().Select(m => m.GetProperty("id").GetString()));
        (log, box) = await server.Box();
        await Deliver(box, log.Record(EventTypes.Temperature, Now, null, null, 32.4, "°C", machine: "IN-01"));
        Assert.Empty((await Overview()).GetProperty("quiet").EnumerateArray());
    }
}

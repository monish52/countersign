using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Core;

namespace Countersign.Tests;

/// <summary>
/// A guided tour needs the practice lab as it was set up. The server says whether anybody has worked in it since,
/// so the tour can set a used lab up again and leave an untouched one alone. This class has a lab of its own, because it starts it again.
/// </summary>
public class PracticeLabTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    async Task<bool> Fresh() => (await server.CreateClient().GetFromJsonAsync<JsonElement>("/api/people")).GetProperty("fresh").GetBoolean();

    [Fact]
    public async Task The_lab_is_fresh_until_a_person_works_in_it_and_fresh_again_after_it_is_set_up_again()
    {
        Assert.True(await Fresh()); // just made

        // The incubator sends its temperature every hour by itself. That is nobody working.
        var (log, box) = await server.Box();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var heat = await ServerTests.Deliver(box, log.Record(EventTypes.Temperature, now, null, null, 32.4, "°C", machine: "IN-01"));
        Assert.True(heat.IsSuccessStatusCode, await heat.Content.ReadAsStringAsync());
        Assert.True(await Fresh());

        // Signing in changes nothing in the lab either.
        var meera = await server.As("meera");
        Assert.True(await Fresh());

        var id = await ServerTests.NewWaterSample(meera);
        Assert.False(await Fresh());

        var again = await (await server.As("farah")).PostAsync("/api/practice/reset", null);
        Assert.True(again.IsSuccessStatusCode, await again.Content.ReadAsStringAsync());
        Assert.True(await Fresh());
        // Somebody else may be half-way through a tour, so setting the lab up again signs nobody out.
        var me = await meera.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal("Meera N", me.GetProperty("name").GetString());
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await (await server.As("meera")).GetAsync($"/api/samples/{id}")).StatusCode); // the test she started is gone

        // A reading taken at the bench for a test is somebody working, even before anything is signed.
        meera = await server.As("meera");
        id = await ServerTests.NewWaterSample(meera);
        await (await server.As("farah")).PostAsync("/api/practice/reset", null);
        Assert.True(await Fresh());
        (log, box) = await server.Box();
        var plate = (await (await server.As("farah")).GetFromJsonAsync<JsonElement>("/api/samples")).EnumerateArray().First().GetProperty("id").GetString()!;
        var scan = await ServerTests.Deliver(box, log.Record(EventTypes.Scan, now, plate, "scan"));
        Assert.True(scan.IsSuccessStatusCode, await scan.Content.ReadAsStringAsync());
        Assert.False(await Fresh());
    }
}

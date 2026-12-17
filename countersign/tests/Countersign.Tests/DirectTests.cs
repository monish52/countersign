using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Core;
using Countersign.Server;
using Dapper;
using static Countersign.Tests.ServerTests;

namespace Countersign.Tests;

/// <summary>A test from the first scan to the officer's signature, with no paper, on a live server.</summary>
public class DirectTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    static JsonElement Direct(JsonElement sample) => sample.GetProperty("direct");

    static string Status(JsonElement sample) => sample.GetProperty("sample").GetProperty("status").GetString()!;

    Task<(HttpClient Meera, HttpClient Farah, string Id, List<BoxEvent> Saw)> Started(params (string Type, string Step, double? Value)[] readings) =>
        Started(server, readings);

    static async Task<(HttpClient Meera, HttpClient Farah, string Id, List<BoxEvent> Saw)> Started(
        ServerFixture server,
        (string Type, string Step, double? Value)[] readings
    )
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera, paper: false);
        var saw = readings.Select((r, i) => log.Record(r.Type, Now - (readings.Length - i) * 1000, id, r.Step, r.Value, r.Value is null ? null : "g")).ToList();
        await Deliver(box, [.. saw]);
        return (meera, await server.As("farah"), id, saw);
    }

    static Task<HttpResponseMessage> DoNotUse(HttpClient http, string id, BoxEvent e, string? reason) =>
        http.PutAsJsonAsync($"/api/samples/{id}/readings/{e.BoxId}/{e.Seq}/not-used", new { reason });

    static Task<HttpResponseMessage> Finish(HttpClient http, string id, string pin = "1234") =>
        http.PostAsJsonAsync($"/api/samples/{id}/finish", new { code = pin });

    static async Task<HttpResponseMessage> Approve(HttpClient http, string id, int? seen = null) =>
        await http.PostAsJsonAsync(
            $"/api/samples/{id}/decide",
            new
            {
                yes = true,
                pin = "1234",
                seen = seen ?? (await Get(http, id)).GetProperty("events").GetArrayLength(),
            }
        );

    [Fact]
    public async Task A_clean_test_goes_from_the_machines_to_the_officer_with_nothing_typed()
    {
        var (meera, farah, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        Assert.Equal((2.39, "testing"), (Direct(await Get(meera, id)).GetProperty("result").GetDouble(), Status(await Get(meera, id))));
        Assert.True((await Finish(meera, id)).IsSuccessStatusCode);
        Assert.Equal("ready", Status(await Get(farah, id)));
        Assert.True((await Approve(farah, id)).IsSuccessStatusCode);
        Assert.Equal("approved", Status(await Get(farah, id)));
    }

    [Fact]
    public async Task A_test_with_a_step_missing_cannot_be_finished()
    {
        var (meera, _, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092));
        var answer = await Finish(meera, id);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("weigh after drying", await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_reading_left_out_in_silence_goes_to_the_officer()
    {
        var (meera, farah, id, _) = await Started(
            ("scan", "scan", null),
            ("weight", "before", 1.8892),
            ("weight", "before", 2.0092),
            ("weight", "after", 1.9611)
        );
        Assert.Empty((await Get(meera, id)).GetProperty("findings").EnumerateArray()); // she may still explain it
        await Finish(meera, id);
        var now = await Get(farah, id);
        Assert.Equal("review", Status(now));
        Assert.Equal("critical", Assert.Single(now.GetProperty("findings").EnumerateArray()).GetProperty("severity").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Approve(farah, id)).StatusCode);
    }

    [Fact]
    public async Task Not_using_a_reading_needs_a_reason_and_changes_nothing_the_box_signed()
    {
        var (meera, farah, id, saw) = await Started(
            ("scan", "scan", null),
            ("weight", "before", 1.9900),
            ("weight", "before", 2.0092),
            ("weight", "after", 1.9611)
        );
        Assert.Equal(HttpStatusCode.BadRequest, (await DoNotUse(meera, id, saw[1], "  ")).StatusCode);
        Assert.True((await DoNotUse(meera, id, saw[1], "Spilled some powder")).IsSuccessStatusCode);
        await Finish(meera, id);
        var now = await Get(farah, id);
        var mark = Assert.Single(Direct(now).GetProperty("notUsed").EnumerateArray());
        Assert.Equal(("Spilled some powder", "Meera N"), (mark.GetProperty("reason").GetString(), mark.GetProperty("setBy").GetString()));
        Assert.Equal("minor", Assert.Single(now.GetProperty("findings").EnumerateArray()).GetProperty("severity").GetString());
        var kept = now.GetProperty("events").EnumerateArray().Single(e => e.GetProperty("seq").GetInt64() == saw[1].Seq);
        Assert.Equal((1.99, saw[1].Signature), (kept.GetProperty("value").GetDouble(), kept.GetProperty("signature").GetString()));
        Assert.Contains(now.GetProperty("history").EnumerateArray(), h => h.GetProperty("action").GetString() == "Reading not used");
    }

    [Fact]
    public async Task Changing_your_mind_is_allowed_and_leaves_a_trace()
    {
        var (meera, _, id, saw) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        await DoNotUse(meera, id, saw[1], "Wrong dish");
        Assert.Contains("before", Direct(await Get(meera, id)).GetProperty("missing").EnumerateArray().Select(x => x.GetString()));
        await meera.DeleteAsync($"/api/samples/{id}/readings/{saw[1].BoxId}/{saw[1].Seq}/not-used");
        var now = await Get(meera, id);
        Assert.Equal(2.39, Direct(now).GetProperty("result").GetDouble());
        Assert.Equal(
            ["Reading not used", "Reading used again"],
            now.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("action").GetString()).Where(a => a!.StartsWith("Reading"))
        );
    }

    [Fact]
    public async Task Nothing_can_change_after_the_analyst_signs()
    {
        var (meera, _, id, saw) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        Assert.Equal(HttpStatusCode.BadRequest, (await Finish(meera, id, "0000")).StatusCode);
        Assert.Equal("testing", Status(await Get(meera, id)));
        await Finish(meera, id);
        Assert.Equal(HttpStatusCode.BadRequest, (await DoNotUse(meera, id, saw[1], "Late thought")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/typed/after", new { value = 1.9 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/paper", new { on = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Finish(meera, id)).StatusCode);
    }

    [Fact]
    public async Task Only_the_person_doing_the_test_can_leave_a_reading_out_or_finish_it()
    {
        var (_, farah, id, saw) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        var joseph = await server.As("joseph");
        foreach (var other in new[] { joseph, farah })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await DoNotUse(other, id, saw[1], "Not mine")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Finish(other, id)).StatusCode);
        }
    }

    [Fact]
    public async Task A_number_can_be_typed_only_where_no_machine_spoke()
    {
        var (meera, farah, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092));
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/typed/before", new { value = 2.5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/typed/scan", new { value = 1 })).StatusCode);
        Assert.True((await meera.PutAsJsonAsync($"/api/samples/{id}/typed/after", new { value = 1.9611 })).IsSuccessStatusCode);
        await Finish(meera, id);
        Assert.Equal("TYPED_BY_HAND", Assert.Single((await Get(farah, id)).GetProperty("findings").EnumerateArray()).GetProperty("rule").GetString());
    }

    [Fact]
    public async Task The_officer_cannot_sign_past_a_reading_they_have_not_seen()
    {
        var (meera, farah, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        await Finish(meera, id);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(farah, id, seen: 2)).StatusCode);
    }

    [Fact]
    public async Task A_reading_that_arrives_after_the_analyst_signed_reopens_the_question()
    {
        var (meera, farah, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        await Finish(meera, id);
        var (log, box) = await server.Box();
        await Deliver(box, [log.Record(EventTypes.Weight, Now, id, "after", 1.9300, "g")]); // the cable had been out
        Assert.Equal("review", Status(await Get(farah, id)));
    }

    [Fact]
    public async Task Removing_the_readings_of_a_signed_test_never_leaves_it_ready()
    {
        using var fresh = new ServerFixture(); // a box with missing records blocks every approval, so this needs a lab of its own
        var (meera, farah, id, _) = await Started(fresh, [("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611)]);
        await Finish(meera, id);
        using (var c = new Db(fresh.Database).Open())
            c.Execute("DELETE FROM events WHERE sampleId = @id AND type = 'weight'", new { id });
        Assert.Equal(HttpStatusCode.BadRequest, (await Approve(farah, id)).StatusCode);
    }

    [Fact]
    public async Task A_lab_can_still_choose_paper_until_the_sheet_is_in()
    {
        var (meera, _, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        Assert.True((await meera.PutAsJsonAsync($"/api/samples/{id}/paper", new { on = true })).IsSuccessStatusCode);
        await Upload(meera, id, Sheet(id));
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/paper", new { on = false })).StatusCode);
    }
}

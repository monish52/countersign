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

    internal static async Task<HttpResponseMessage> Finish(HttpClient http, string id, string pin = "1234", int? seen = null) =>
        await http.PostAsJsonAsync(
            $"/api/samples/{id}/finish",
            new { code = pin, seen = seen ?? (await Get(http, id)).GetProperty("events").GetArrayLength() }
        );

    static IEnumerable<string?> RulesOf(JsonElement sample) => sample.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("rule").GetString());

    /// <summary>A test whose batch nobody else uses, so other tests in this lab can't disturb it.</summary>
    static async Task<string> NewTest(HttpClient http, string methodId, string batch) =>
        (
            await (
                await http.PostAsJsonAsync(
                    "/api/samples",
                    new
                    {
                        product = "Cough syrup",
                        batch,
                        methodId,
                    }
                )
            ).Content.ReadFromJsonAsync<JsonElement>()
        )
            .GetProperty("id")
            .GetString()!;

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
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"/api/samples/{id}/paper", new { on = true })).StatusCode);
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
        var now = await Get(farah, id);
        Assert.Equal(("review", 2.39), (Status(now), Direct(now).GetProperty("result").GetDouble())); // and the signed result stays
        Assert.Equal(["LATE_RECORD"], RulesOf(now));
    }

    [Fact]
    public async Task A_typed_number_stays_a_problem_when_the_machine_answers_later()
    {
        var (meera, farah) = (await server.As("meera"), await server.As("farah"));
        var id = await NewTest(meera, "acidity", "LATE-PH");
        var (log, box) = await server.Box();
        var scan = log.Record(EventTypes.Scan, Now, id, "scan");
        var real = log.Record(EventTypes.Value, Now, id, "acidity", 5.45, "pH"); // the box saw it, and the cable was out
        await Deliver(box, scan);
        await meera.PutAsJsonAsync($"/api/samples/{id}/typed/acidity", new { value = 4.80 });
        Assert.True((await Finish(meera, id)).IsSuccessStatusCode);
        await Deliver(box, real);
        var now = await Get(farah, id);
        Assert.Equal(4.80, Direct(now).GetProperty("result").GetDouble());
        Assert.Equal(["LATE_RECORD", "TYPED_BY_HAND"], RulesOf(now).Order());
    }

    [Fact]
    public async Task The_analyst_cannot_sign_past_a_reading_they_have_not_seen()
    {
        var (meera, _, id, _) = await Started(("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611));
        Assert.Equal(HttpStatusCode.Conflict, (await Finish(meera, id, seen: 2)).StatusCode);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(2.5)]
    public async Task A_count_of_spots_that_cannot_be_is_refused(double spots)
    {
        var meera = await server.As("meera");
        var id = await NewTest(meera, "air-plate", "SPOTS");
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/typed/plate", new { value = spots })).StatusCode);
    }

    [Fact]
    public async Task A_problem_found_while_signing_is_kept_and_shown_so_the_test_never_gets_stuck()
    {
        var (meera, farah) = (await server.As("meera"), await server.As("farah"));
        var first = await NewTest(meera, "acidity", "SAME-BATCH");
        var (log, box) = await server.Box();
        await Deliver(box, log.Record(EventTypes.Scan, Now, first, "scan"), log.Record(EventTypes.Value, Now, first, "acidity", 5.0, "pH"));
        await Finish(meera, first);
        Assert.Equal("ready", Status(await Get(farah, first)));
        var second = await NewTest(meera, "acidity", "SAME-BATCH"); // the same batch again, and nobody finishes it
        (log, box) = await server.Box();
        await Deliver(box, log.Record(EventTypes.Scan, Now, second, "scan"));

        Assert.Equal(HttpStatusCode.BadRequest, (await Approve(farah, first)).StatusCode);
        var now = await Get(farah, first);
        var problem = Assert.Single(now.GetProperty("findings").EnumerateArray());
        Assert.Equal(("review", "OTHER_TEST", "open"), (Status(now), problem.GetProperty("rule").GetString(), problem.GetProperty("status").GetString()));
        var decided = new
        {
            yes = false,
            note = "The second one was a mistake",
            pin = "1234",
        };
        await farah.PostAsJsonAsync($"/api/findings/{problem.GetProperty("id").GetInt64()}/decide", decided);
        Assert.True((await Approve(farah, first)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Finishing_the_second_test_of_a_batch_clears_the_question_about_the_first()
    {
        var meera = await server.As("meera");
        var ids = new[] { await NewTest(meera, "acidity", "TWO-TESTS"), await NewTest(meera, "acidity", "TWO-TESTS") };
        var (log, box) = await server.Box();
        foreach (var id in ids)
            await Deliver(box, log.Record(EventTypes.Scan, Now, id, "scan"), log.Record(EventTypes.Value, Now, id, "acidity", 5.0, "pH"));
        await Finish(meera, ids[0]);
        Assert.Equal("review", Status(await Get(meera, ids[0]))); // the other one is still open
        await Finish(meera, ids[1]);
        Assert.Equal(("ready", "ready"), (Status(await Get(meera, ids[0])), Status(await Get(meera, ids[1]))));
    }

    [Fact]
    public async Task A_test_without_paper_cannot_be_approved_when_its_box_lost_a_record()
    {
        using var fresh = new ServerFixture();
        var (meera, farah, id, _) = await Started(fresh, [("scan", "scan", null), ("weight", "before", 2.0092), ("weight", "after", 1.9611)]);
        await Finish(meera, id);
        using (var c = new Db(fresh.Database).Open()) // not a record of this test: the whole log has to be whole
            c.Execute("DELETE FROM events WHERE boxId = 'BOX-01' AND seq = 5");
        var answer = await Approve(farah, id);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("BOX-01", await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_incubator_on_another_box_is_checked_before_a_plate_is_approved()
    {
        using var fresh = new ServerFixture();
        var (meera, farah, arjun) = (await fresh.As("meera"), await fresh.As("farah"), await fresh.As("arjun"));
        var made = await (await arjun.PostAsJsonAsync("/api/boxes", new { name = "Warm room", place = "Lab" })).Content.ReadFromJsonAsync<JsonElement>();
        var second = made.GetProperty("id").GetString()!;
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var joining = new
        {
            boxId = second,
            code = made.GetProperty("code").GetString(),
            publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
        };
        Assert.True((await arjun.PostAsJsonAsync("/api/boxes/enrol", joining)).IsSuccessStatusCode);

        // Forty days ago, when no other incubator in the practice lab was speaking.
        const long hour = 3_600_000;
        var start = Now - 40 * 24 * hour;
        var id = await NewTest(meera, "air-plate", "WARM-ROOM");
        var warm = new BoxLog(second, key);
        BoxEvent[] heat =
        [
            .. Enumerable.Range(0, 20).Select(i => warm.Record(EventTypes.Temperature, start + i * 4 * hour, null, null, 32.4, "°C", machine: "IN-01")),
        ];
        await arjun.PostAsJsonAsync("/api/boxes/deliver", new { boxId = second, events = heat });
        var (log, box) = await fresh.Box();
        await Deliver(
            box,
            log.Record(EventTypes.PlateLabel, start - 2 * hour, id, "label"),
            log.Record(EventTypes.Scan, start - hour, id, "collect"),
            log.Record(EventTypes.Run, start - hour + 1, id, "air", 1000, "L"),
            log.Record(EventTypes.Scan, start, id, "warm")
        );
        await meera.PutAsJsonAsync($"/api/samples/{id}/typed/plate", new { value = 2 });
        using (var c = new Db(fresh.Database).Open())
        {
            c.Execute("UPDATE typed SET typedAt = @at WHERE sampleId = @id", new { id, at = start + 72 * hour });
            c.Execute("UPDATE events SET value = 33 WHERE boxId = @second AND seq = 5", new { second }); // the night it was really too cold
        }
        await Finish(meera, id);
        foreach (var f in (await Get(farah, id)).GetProperty("findings").EnumerateArray())
            await farah.PostAsJsonAsync(
                $"/api/findings/{f.GetProperty("id").GetInt64()}/decide",
                new
                {
                    yes = false,
                    note = "The camera was broken that day",
                    pin = "1234",
                }
            );
        Assert.Equal("ready", Status(await Get(farah, id)));
        var answer = await Approve(farah, id);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains(second, await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_hot_night_that_arrives_after_the_approval_raises_a_problem_on_the_plate()
    {
        using var fresh = new ServerFixture();
        var (meera, farah) = (await fresh.As("meera"), await fresh.As("farah"));
        const long hour = 3_600_000;
        var start = Now - 40 * 24 * hour; // before the practice incubator began to speak
        var id = await NewTest(meera, "air-plate", "HOT-NIGHT");
        var (log, box) = await fresh.Box();
        BoxEvent Heat(int h, double degrees) => log.Record(EventTypes.Temperature, start + h * hour, null, null, degrees, "°C", machine: "IN-01");
        await Deliver(
            box,
            [
                log.Record(EventTypes.PlateLabel, start - 2 * hour, id, "label"),
                log.Record(EventTypes.Scan, start - hour, id, "collect"),
                log.Record(EventTypes.Run, start - hour + 1, id, "air", 1000, "L"),
                log.Record(EventTypes.Scan, start, id, "warm"),
                .. Enumerable.Range(0, 8).Select(i => Heat(i * 10, 32.4)),
            ]
        );
        await meera.PutAsJsonAsync($"/api/samples/{id}/typed/plate", new { value = 2 });
        using (var c = new Db(fresh.Database).Open())
            c.Execute("UPDATE typed SET typedAt = @at WHERE sampleId = @id", new { id, at = start + 72 * hour });
        await Finish(meera, id);
        var typed = Assert.Single((await Get(farah, id)).GetProperty("findings").EnumerateArray()).GetProperty("id").GetInt64();
        var cleared = new
        {
            yes = false,
            note = "The camera was broken that day",
            pin = "1234",
        };
        await farah.PostAsJsonAsync($"/api/findings/{typed}/decide", cleared);
        Assert.True((await Approve(farah, id)).IsSuccessStatusCode);
        await Deliver(box, Heat(35, 32.1)); // an ordinary one changes nothing
        Assert.DoesNotContain("LATE_RECORD", RulesOf(await Get(farah, id)));
        await Deliver(box, Heat(36, 48)); // the box had kept this one
        Assert.Contains("LATE_RECORD", RulesOf(await Get(farah, id)));
    }

    [Fact]
    public async Task A_results_file_that_was_changed_in_the_database_is_noticed()
    {
        using var fresh = new ServerFixture();
        var (meera, farah) = (await fresh.As("meera"), await fresh.As("farah"));
        var id = await NewTest(meera, "leak", "FILE");
        var (log, box) = await fresh.Box();
        var file = "Test,Glove leak test\nResult,92.5,Pa\n"u8.ToArray();
        var delivery = new
        {
            boxId = "BOX-01",
            events = new[]
            {
                log.Record(EventTypes.Scan, Now, id, "scan"),
                log.Record(EventTypes.File, Now, id, "report", 12.5, "Pa", EventChain.Sha(file), "LT-01"),
            },
            photos = new[] { new PhotoUpload(EventChain.Sha(file), file) },
        };
        await box.PostAsJsonAsync("/api/boxes/deliver", delivery);
        using (var c = new Db(fresh.Database).Open())
            c.Execute("UPDATE photos SET bytes = @bytes WHERE sha = @sha", new { bytes = "Result,12.5,Pa"u8.ToArray(), sha = EventChain.Sha(file) });
        await Finish(meera, id);
        Assert.Equal(["RECORD_CHANGED"], RulesOf(await Get(farah, id)));
    }

    [Fact]
    public async Task The_drafted_note_never_speaks_of_paper_that_does_not_exist()
    {
        var (meera, farah, id, _) = await Started(
            ("scan", "scan", null),
            ("weight", "before", 1.8892),
            ("weight", "before", 2.0092),
            ("weight", "after", 1.9611)
        );
        await Finish(meera, id);
        var f = (await Get(farah, id)).GetProperty("findings")[0].GetProperty("id").GetInt64();
        var note = await (await farah.PostAsync($"/api/findings/{f}/draft", null)).Content.ReadAsStringAsync();
        Assert.Contains("1.8892 g", note);
        Assert.DoesNotContain("paper", note, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sheet", note);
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

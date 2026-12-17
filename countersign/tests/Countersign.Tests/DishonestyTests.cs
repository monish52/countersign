using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Core;
using Countersign.Server;
using Dapper;
using static Countersign.Tests.ServerTests;

namespace Countersign.Tests;

/// <summary>Ways a person could try to get past the checks using the app itself, or a copy of its requests.</summary>
public class DishonestyTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [Fact]
    public async Task Writing_the_sheet_again_does_not_make_a_problem_vanish()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id, after: 1.9001));
        await Upload(meera, id, Sheet(id)); // says 1.9500
        Assert.Equal(["VALUE_DIFFERS"], Rules(await Get(meera, id)));

        var honest = Sheet(id);
        (honest["after"], honest["result"]) = ("1.9001", "5.00");
        await Upload(meera, id, honest);
        var now = await Get(meera, id);
        Assert.Contains("SHEET_REPLACED", Rules(now));
        Assert.DoesNotContain("VALUE_DIFFERS", Rules(now));
        Assert.Contains(
            "doesn't match the scale",
            now.GetProperty("findings").EnumerateArray().First(f => f.GetProperty("rule").GetString() == "SHEET_REPLACED").GetProperty("detail").GetString()
        );
    }

    [Fact]
    public async Task An_analyst_cannot_change_a_reading_to_fit_the_device()
    {
        var meera = await server.As("meera");
        var farah = await server.As("farah");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id, after: 1.9001));
        await Upload(meera, id, Sheet(id));
        Assert.Equal(HttpStatusCode.Forbidden, (await meera.PutAsJsonAsync($"/api/samples/{id}/entries/after", new { value = "1.9001" })).StatusCode);
        Assert.Equal(["VALUE_DIFFERS"], Rules(await Get(meera, id)));
        Assert.True((await farah.PutAsJsonAsync($"/api/samples/{id}/entries/after", new { value = "1.9500" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task An_analyst_cannot_settle_a_smudge_on_their_own_sheet()
    {
        var meera = await server.As("meera");
        var joseph = await server.As("joseph");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id));
        var drawn = await meera.PostAsJsonAsync(
            $"/api/samples/{id}/draw-sheet",
            new
            {
                values = Sheet(id),
                seed = 3,
                smudge = "after",
            }
        );
        var part = new ByteArrayContent(await drawn.Content.ReadAsByteArrayAsync());
        await meera.PostAsync($"/api/samples/{id}/sheet", new MultipartFormDataContent { { part, "file", "sheet.png" } });
        Assert.Equal("confirm", (await Get(meera, id)).GetProperty("sample").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await meera.PutAsJsonAsync($"/api/samples/{id}/entries/after", new { value = "1.9500" })).StatusCode);
        Assert.True((await joseph.PutAsJsonAsync($"/api/samples/{id}/entries/after", new { value = "1.9500" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_record_that_arrives_after_the_signature_becomes_a_problem()
    {
        var meera = await server.As("meera");
        var farah = await server.As("farah");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id));
        var hidden = log.Record(EventTypes.Weight, Now, id, "after", 1.80, "g"); // the cable was out
        await Upload(meera, id, Sheet(id));
        Assert.True((await Sign(farah, id)).IsSuccessStatusCode);

        await Deliver(box, hidden);
        var now = await Get(farah, id);
        Assert.Equal("approved", now.GetProperty("sample").GetProperty("status").GetString()); // the signature stays as it was
        Assert.Equal(["LATE_RECORD"], Rules(now));
        var finding = now.GetProperty("findings")[0].GetProperty("id").GetInt64();
        Assert.True(
            (
                await farah.PostAsJsonAsync(
                    $"/api/findings/{finding}/decide",
                    new
                    {
                        yes = true,
                        note = "Retest ordered",
                        pin = "1234",
                    }
                )
            ).IsSuccessStatusCode
        );
    }

    [Fact]
    public async Task Testing_the_batch_again_under_a_new_code_shows_the_first_test()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        string first = await NewWaterSample(meera, "B-SAME"),
            second = await NewWaterSample(meera, "B-SAME");
        await Deliver(box, Bench(log, first, after: 1.80)); // a bad result, and no sheet is ever handed in
        await Deliver(box, Bench(log, second));
        await Upload(meera, second, Sheet(second));
        var f = Assert.Single((await Get(meera, second)).GetProperty("findings").EnumerateArray());
        Assert.Equal("OTHER_TEST", f.GetProperty("rule").GetString());
        Assert.Contains(first, f.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Nobody_signs_a_sheet_they_have_not_seen()
    {
        var meera = await server.As("meera");
        var farah = await server.As("farah");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id));
        await Upload(meera, id, Sheet(id));
        var seen = (await Get(farah, id)).GetProperty("sheet").GetProperty("id").GetInt64();
        await Upload(meera, id, Sheet(id)); // swapped while the officer was reading
        Assert.Equal(
            HttpStatusCode.Conflict,
            (
                await farah.PostAsJsonAsync(
                    $"/api/samples/{id}/decide",
                    new
                    {
                        yes = true,
                        pin = "1234",
                        sheetId = seen,
                    }
                )
            ).StatusCode
        );
        Assert.True((await Sign(farah, id)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task The_person_who_did_the_test_cannot_decide_its_problems()
    {
        var arjun = await server.As("arjun"); // the head of the lab may sign, but not for their own work
        var (log, box) = await server.Box();
        var id = await NewWaterSample(arjun);
        await Deliver(box, Bench(log, id, after: 1.9001));
        await Upload(arjun, id, Sheet(id));
        var f = (await Get(arjun, id)).GetProperty("findings")[0].GetProperty("id").GetInt64();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (
                await arjun.PostAsJsonAsync(
                    $"/api/findings/{f}/decide",
                    new
                    {
                        yes = false,
                        note = "Fine",
                        pin = "1234",
                    }
                )
            ).StatusCode
        );
    }

    [Fact]
    public async Task Changing_a_photos_count_in_the_database_is_caught()
    {
        using var fresh = new ServerFixture(); // this test damages a log for good
        var farah = await fresh.As("farah");
        var db = new Db(fresh.Database);
        using (var c = db.Open())
            c.Execute("UPDATE photos SET colonies = 1 WHERE colonies > 10");
        var r = await (await farah.PostAsync("/api/boxes/BOX-02/verify", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("photo", r.GetProperty("problems")[0].GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Guessing_a_pin_locks_the_person_out_and_leaves_a_trace()
    {
        using var fresh = new ServerFixture();
        var farah = await fresh.As("farah");
        var thief = fresh.CreateClient();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await thief.PostAsJsonAsync("/api/sign-in", new { userId = "joseph", pin = $"000{i}" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await thief.PostAsJsonAsync("/api/sign-in", new { userId = "joseph", pin = "1234" })).StatusCode); // even the right one, for now
        var trail = await farah.GetFromJsonAsync<JsonElement>("/api/audit?q=joseph");
        Assert.Contains(trail.EnumerateArray(), x => x.GetProperty("action").GetString() == "Person locked out");
    }

    [Fact]
    public async Task Signing_out_ends_the_session_on_the_server()
    {
        var meera = await server.As("meera");
        await meera.PostAsync("/api/sign-out", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await meera.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task A_picture_is_served_as_what_it_is_and_not_what_the_sender_called_it()
    {
        var meera = await server.As("meera");
        var id = await NewWaterSample(meera);
        var png = await (await meera.GetAsync($"/api/samples/{id}/blank-sheet")).Content.ReadAsByteArrayAsync();
        var part = new ByteArrayContent(png);
        part.Headers.ContentType = new("text/html");
        Assert.True((await meera.PostAsync($"/api/samples/{id}/sheet", new MultipartFormDataContent { { part, "file", "x.html" } })).IsSuccessStatusCode);
        var sheet = (await Get(meera, id)).GetProperty("sheet").GetProperty("id").GetInt64();
        var back = await meera.GetAsync($"/api/sheets/{sheet}/image");
        Assert.Equal("image/png", back.Content.Headers.ContentType?.MediaType);
        Assert.Contains("nosniff", back.Headers.GetValues("X-Content-Type-Options"));

        var junk = new MultipartFormDataContent { { new ByteArrayContent("<script>"u8.ToArray()), "file", "x.png" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PostAsync($"/api/samples/{id}/sheet", junk)).StatusCode);
    }

    [Fact]
    public async Task Only_the_head_of_the_lab_sees_a_joining_code()
    {
        var arjun = await server.As("arjun");
        var meera = await server.As("meera");
        var made = await (await arjun.PostAsJsonAsync("/api/boxes", new { name = "Bench 9", place = "Lab" })).Content.ReadFromJsonAsync<JsonElement>();
        JsonElement Seen(JsonElement boxes) =>
            boxes.EnumerateArray().First(b => b.GetProperty("id").GetString() == made.GetProperty("id").GetString()).GetProperty("enrolCode");
        Assert.Equal(made.GetProperty("code").GetString(), Seen(await arjun.GetFromJsonAsync<JsonElement>("/api/boxes")).GetString());
        Assert.Equal(JsonValueKind.Null, Seen(await meera.GetFromJsonAsync<JsonElement>("/api/boxes")).ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await meera.PostAsJsonAsync("/api/boxes", new { name = "Mine" })).StatusCode);
    }
}

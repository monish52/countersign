using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Countersign.Core;
using Countersign.Imaging;
using Countersign.Server;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Countersign.Tests;

/// <summary>One real Postgres for the whole test run, in Docker. Each server under test gets a database of its own in it.</summary>
static class TestDatabase
{
    static readonly Lazy<string> Server = new(() =>
    {
        var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        postgres.StartAsync().GetAwaiter().GetResult(); // Testcontainers removes it when the tests end
        return postgres.GetConnectionString();
    });

    public static string New()
    {
        var name = "lab_" + Guid.NewGuid().ToString("N")[..12];
        using (var c = new NpgsqlConnection(Server.Value))
            c.Execute($"CREATE DATABASE {name}");
        return new NpgsqlConnectionStringBuilder(Server.Value) { Database = name }.ConnectionString;
    }
}

/// <summary>Starts the whole server on a fresh practice lab and talks to it the way the screens and boxes do.</summary>
public sealed class ServerFixture : WebApplicationFactory<Lab>
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "countersign-" + Guid.NewGuid().ToString("N")[..8]);
    public string Database { get; } = TestDatabase.New();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder b)
    {
        b.UseSetting("DATABASE_URL", Database);
        b.UseSetting("Practice", "true");
        b.UseSetting("KeyFolder", Path.Combine(Folder, "box-keys"));
    }

    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> tokens = new();

    /// <summary>A client signed in as this person. One sign-in is shared, because the server allows only 20 a minute.</summary>
    public async Task<HttpClient> As(string user)
    {
        var http = CreateClient();
        if (tokens.TryGetValue(user, out var token))
        {
            http.DefaultRequestHeaders.Authorization = new("Bearer", token);
            if ((await http.GetAsync("/api/me")).IsSuccessStatusCode) // a test that set the lab up again also ended every session
                return http;
        }
        var answer = await (
            await http.PostAsJsonAsync("/api/sign-in", new { userId = user, pin = Seeder.PracticePin })
        ).Content.ReadFromJsonAsync<JsonElement>();
        tokens[user] = token = answer.GetProperty("token").GetString()!;
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return http;
    }

    /// <summary>The practice box, using the key the seeder left for it.</summary>
    public async Task<(BoxLog Log, HttpClient Http)> Box()
    {
        var http = CreateClient();
        var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(Path.Combine(Folder, "box-keys", "BOX-01.key"))), out _);
        var head = await http.GetFromJsonAsync<JsonElement>("/api/boxes/BOX-01/head");
        return (new BoxLog("BOX-01", key, head.GetProperty("lastSeq").GetInt64(), head.GetProperty("lastHash").GetString()!), http);
    }
}

public class ServerTests(ServerFixture server) : IClassFixture<ServerFixture>
{
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    static string Clock(int minutesAgo = 0) => DateTime.Now.AddMinutes(-minutesAgo).ToString("HH:mm");

    internal static async Task<string> NewWaterSample(HttpClient http, string? batch = null, bool paper = true) =>
        (
            await (
                await http.PostAsJsonAsync(
                    "/api/samples",
                    new
                    {
                        product = "Test tablets",
                        batch = batch ?? Guid.NewGuid().ToString("N")[..8],
                        methodId = "water",
                        onPaper = paper,
                    }
                )
            ).Content.ReadFromJsonAsync<JsonElement>()
        )
            .GetProperty("id")
            .GetString()!;

    internal static async Task<JsonElement> Get(HttpClient http, string id) => await http.GetFromJsonAsync<JsonElement>($"/api/samples/{id}");

    internal static async Task Upload(HttpClient http, string id, Dictionary<string, string?> values, Dictionary<string, StickerFace>? stickers = null)
    {
        var png = await (
            await http.PostAsJsonAsync(
                $"/api/samples/{id}/draw-sheet",
                new
                {
                    values,
                    seed = 3,
                    stickers,
                }
            )
        ).Content.ReadAsByteArrayAsync();
        var part = new ByteArrayContent(png);
        part.Headers.ContentType = new("image/png");
        var r = await http.PostAsync($"/api/samples/{id}/sheet", new MultipartFormDataContent { { part, "file", "sheet.png" } });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    internal static Dictionary<string, string?> Sheet(string id) =>
        new()
        {
            ["sample"] = id,
            ["before"] = "2.0000",
            ["before_time"] = Clock(),
            ["after"] = "1.9500",
            ["after_time"] = Clock(),
            ["result"] = "2.50",
            ["analyst"] = "Meera N",
            ["checker"] = "Kavya R",
        };

    internal static async Task<HttpResponseMessage> Sign(HttpClient http, string id, string pin = "1234", string? note = null, bool yes = true) =>
        await http.PostAsJsonAsync(
            $"/api/samples/{id}/decide",
            new
            {
                yes,
                pin,
                note,
                sheetId = (await Get(http, id)).GetProperty("sheet").GetProperty("id").GetInt64(),
            }
        );

    internal static Task<HttpResponseMessage> Deliver(HttpClient http, params BoxEvent[] events) =>
        http.PostAsJsonAsync("/api/boxes/deliver", new { boxId = "BOX-01", events });

    internal static BoxEvent[] Bench(BoxLog log, string id, double after = 1.95) =>
        [
            log.Record(EventTypes.Scan, Now, id, "scan"),
            log.Record(EventTypes.Weight, Now, id, "before", 2.0, "g"),
            log.Record(EventTypes.Weight, Now, id, "after", after, "g"),
        ];

    [Fact]
    public async Task Honest_work_goes_from_bench_to_signed_approval()
    {
        var meera = await server.As("meera");
        var farah = await server.As("farah");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id));
        await Upload(meera, id, Sheet(id));
        Assert.Equal("ready", (await Get(meera, id)).GetProperty("sample").GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await Sign(meera, id)).StatusCode); // an analyst can't approve
        Assert.Equal(HttpStatusCode.BadRequest, (await Sign(farah, id, pin: "0000")).StatusCode); // a wrong PIN signs nothing
        Assert.True((await Sign(farah, id)).IsSuccessStatusCode);
        Assert.Equal("approved", (await Get(meera, id)).GetProperty("sample").GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_late_record_withdraws_the_problem_it_explains()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        var events = Bench(log, id);
        await Deliver(box, events[0], events[1]); // the network drops before the last weighing is sent
        await Upload(meera, id, Sheet(id));
        Assert.Equal("NO_PROOF", (await Get(meera, id)).GetProperty("findings")[0].GetProperty("rule").GetString());
        await Deliver(box, events[2]);
        var after = await Get(meera, id);
        Assert.Equal(0, after.GetProperty("findings").GetArrayLength());
        Assert.Contains(after.GetProperty("history").EnumerateArray(), h => h.GetProperty("action").GetString() == "Problem withdrawn");
    }

    [Fact]
    public async Task Clearing_needs_a_reason_and_the_decision_sticks()
    {
        var meera = await server.As("meera");
        var farah = await server.As("farah");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        await Deliver(box, Bench(log, id, after: 1.9001)); // the sheet will say 1.9500
        await Upload(meera, id, Sheet(id));
        var f = (await Get(meera, id)).GetProperty("findings")[0];
        Assert.Equal("VALUE_DIFFERS", f.GetProperty("rule").GetString());
        var url = $"/api/findings/{f.GetProperty("id").GetInt64()}/decide";
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await farah.PostAsJsonAsync(
                    url,
                    new
                    {
                        yes = false,
                        note = " ",
                        pin = "1234",
                    }
                )
            ).StatusCode
        );
        Assert.True((await farah.PostAsJsonAsync(url, new { yes = true, pin = "1234" })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await farah.PostAsJsonAsync(url, new { yes = true, pin = "1234" })).StatusCode); // no second decision
        Assert.Equal(HttpStatusCode.BadRequest, (await Sign(farah, id)).StatusCode); // approving now needs a note
    }

    [Fact]
    public async Task The_intake_ignores_repeats_and_refuses_gaps_and_forgeries()
    {
        var (log, box) = await server.Box();
        var a = log.Record(EventTypes.Scan, Now, null, null);
        var b = log.Record(EventTypes.Scan, Now, null, null);
        var gap = await (await Deliver(box, b)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("missing", gap.GetProperty("problem").GetString());
        await Deliver(box, a);
        var again = await (await Deliver(box, a, b)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(b.Seq, again.GetProperty("acceptedUpTo").GetInt64());
        Assert.Equal(JsonValueKind.Null, again.GetProperty("problem").ValueKind);

        using var thief = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var forged = new BoxLog("BOX-01", thief, log.LastSeq, log.LastHash).Record(EventTypes.Weight, Now, null, null, 5, "g");
        Assert.Contains("signature", (await (await Deliver(box, forged)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("problem").GetString());
    }

    [Fact]
    public async Task Editing_the_database_to_match_the_paper_is_caught()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        var events = Bench(log, id, after: 1.9001);
        await Deliver(box, events);
        await Upload(meera, id, Sheet(id));
        await meera.PostAsJsonAsync(
            "/api/practice/edit-record",
            new
            {
                boxId = "BOX-01",
                seq = events[2].Seq,
                value = 1.95,
                delete = false,
            }
        );
        Assert.Equal(["RECORD_CHANGED", "VALUE_DIFFERS"], Rules(await Get(meera, id))); // the first problem is still there
        // Put it back, so the other tests see a healthy log.
        await meera.PostAsJsonAsync(
            "/api/practice/edit-record",
            new
            {
                boxId = "BOX-01",
                seq = events[2].Seq,
                value = 1.9001,
                delete = false,
            }
        );
    }

    [Fact]
    public async Task Deleting_the_evidence_keeps_the_problem_and_blocks_every_approval()
    {
        var fresh = new ServerFixture(); // this test breaks a log for good
        var meera = await fresh.As("meera");
        var farah = await fresh.As("farah");
        var (log, box) = await fresh.Box();
        var id = await NewWaterSample(meera);
        var events = Bench(log, id);
        var repeat = log.Record(EventTypes.Weight, Now, id, "after", 1.8, "g");
        await Deliver(box, [.. events, repeat]);
        await Upload(meera, id, Sheet(id));
        Assert.Equal(["UNREPORTED_REPEAT"], Rules(await Get(meera, id)));
        await meera.PostAsJsonAsync(
            "/api/practice/edit-record",
            new
            {
                boxId = "BOX-01",
                seq = repeat.Seq,
                delete = true,
            }
        );
        Assert.Equal(["UNREPORTED_REPEAT"], Rules(await Get(meera, id)));

        var f = (await Get(meera, id)).GetProperty("findings")[0].GetProperty("id").GetInt64();
        await farah.PostAsJsonAsync(
            $"/api/findings/{f}/decide",
            new
            {
                yes = false,
                note = "Looks fine",
                pin = "1234",
            }
        );
        var answer = await Sign(farah, id);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("changed after it was signed", await answer.Content.ReadAsStringAsync());
    }

    internal static string[] Rules(JsonElement sample) =>
        [.. sample.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("rule").GetString()!).Order()];

    [Fact]
    public async Task The_practice_month_raises_every_planted_problem_and_the_audit_chain_holds()
    {
        using var fresh = new ServerFixture(); // its own lab: sample numbers move with the calendar, so they can't be used to pick findings out of a shared one
        var farah = await fresh.As("farah");
        var all = (await farah.GetFromJsonAsync<JsonElement>("/api/findings"))
            .EnumerateArray()
            .GroupBy(f => f.GetProperty("rule").GetString()!)
            .ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(
            new Dictionary<string, int>
            {
                // At the machines, as planted in PracticeWork.
                ["UNREPORTED_REPEAT"] = 14, // 7 with a reason, 5 without, and 2 on paper
                ["TYPED_BY_HAND"] = 5,
                ["NEVER_SCANNED"] = 4, // two plates, each neither collected nor warmed
                ["COUNTED_TOO_SOON"] = 1,
                ["INCUBATOR_OUT_OF_RANGE"] = 1,
                ["OUTSIDE_LIMIT"] = 1,
                // On paper.
                ["VALUE_DIFFERS"] = 3,
                ["SIGNATURE_MISSING"] = 1,
            }.OrderBy(x => x.Key),
            all.OrderBy(x => x.Key)
        );
        Assert.True((await (await farah.PostAsync("/api/audit/verify", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ok").GetBoolean());
    }

    static StickerFace Face(BoxEvent e, int print = 1) =>
        StickerFace.Of(e, print, 4, Countersign.Server.Clock.Local(e.At)) with
        {
            SignedBy = "Meera N 16/12/26",
        };

    static BoxEvent Label(BoxLog log, BoxEvent e, int print = 1) => log.Record(EventTypes.Label, Now, e.SampleId, e.Step, e.Seq, $"print {print}");

    [Fact]
    public async Task Stickers_fill_the_sheet_from_the_signed_records()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        var e = Bench(log, id, after: 1.9512);
        await Deliver(box, [.. e, Label(log, e[1]), Label(log, e[2])]);
        var sheet = Sheet(id);
        sheet["result"] = "2.44";
        // The words on this sticker lie, but its code is real. Only the signed record counts.
        await Upload(meera, id, sheet, new() { ["before"] = Face(e[1]), ["after"] = Face(e[2]) with { Reading = "1.9999 g" } });
        var d = await Get(meera, id);
        Assert.Empty(Rules(d));
        Assert.Equal("ready", d.GetProperty("sample").GetProperty("status").GetString());
        var entries = d.GetProperty("entries").EnumerateArray().ToDictionary(x => x.GetProperty("key").GetString()!, x => x.GetProperty("value").GetString());
        Assert.Equal(("2.0000", "1.9512"), (entries["before"], entries["after"]));
        Assert.Equal(2, d.GetProperty("stickers").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await meera.PutAsJsonAsync($"/api/samples/{id}/entries/after", new { value = "1.9000" })).StatusCode); // nobody types over a sticker
    }

    [Fact]
    public async Task A_sticker_left_off_made_at_home_or_borrowed_is_caught()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        string id = await NewWaterSample(meera),
            other = await NewWaterSample(meera);
        var first = log.Record(EventTypes.Weight, Now, id, "before", 1.88, "g");
        var firstLabel = Label(log, first);
        var e = Bench(log, id);
        var theirs = log.Record(EventTypes.Weight, Now, other, "after", 1.95, "g");
        await Deliver(box, [first, firstLabel, .. e, theirs, Label(log, e[1]), Label(log, e[2])]);

        await Upload(meera, id, Sheet(id), new() { ["before"] = Face(e[1]), ["after"] = Face(e[2]) });
        var missing = Assert.Single((await Get(meera, id)).GetProperty("findings").EnumerateArray());
        Assert.Equal("A printed sticker is missing from the sheet", missing.GetProperty("title").GetString());
        Assert.Contains($"sticker {first.Seq}", missing.GetProperty("detail").GetString());

        await Upload(meera, id, Sheet(id), new() { ["before"] = Face(e[1]), ["after"] = Face(e[2]) with { SignedBy = null } });
        Assert.Contains("STICKER_UNSIGNED", Rules(await Get(meera, id)));

        var made = Face(e[2]) with { Code = new StickerCode("BOX-01", e[2].Seq, "0123456789AB", 1).ToString() };
        await Upload(meera, id, Sheet(id), new() { ["before"] = Face(e[1]), ["after"] = made });
        Assert.Contains("STICKER_UNKNOWN", Rules(await Get(meera, id)));

        await Upload(meera, id, Sheet(id), new() { ["before"] = Face(e[1]), ["after"] = Face(theirs) });
        Assert.Contains("STICKER_WRONG_SAMPLE", Rules(await Get(meera, id)));
    }

    [Fact]
    public async Task A_sticker_whose_record_is_late_clears_when_it_arrives()
    {
        var meera = await server.As("meera");
        var (log, box) = await server.Box();
        var id = await NewWaterSample(meera);
        var e = Bench(log, id);
        await Deliver(box, e[0], e[1]); // the cable is out before the last weighing is sent
        await Upload(meera, id, Sheet(id), new() { ["before"] = Face(e[1]), ["after"] = Face(e[2]) });
        var waiting = await Get(meera, id);
        Assert.True(waiting.GetProperty("findings").GetArrayLength() > 0, waiting.ToString()); // once failed on a busy PC, so it says what it saw
        Assert.Equal("The sticker's record hasn't arrived", waiting.GetProperty("findings")[0].GetProperty("title").GetString());
        await Deliver(box, e[2], Label(log, e[2]));
        Assert.Empty(Rules(await Get(meera, id)));
    }

    [Fact]
    public async Task Nothing_is_shown_to_someone_who_is_not_signed_in() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.CreateClient().GetAsync("/api/overview")).StatusCode);
}

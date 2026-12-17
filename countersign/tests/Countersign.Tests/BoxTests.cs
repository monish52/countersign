using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Box;
using Countersign.Core;
using Countersign.Imaging;
using Countersign.Server;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Countersign.Tests;

/// <summary>The real box code against the real server, with the network cable and the power in the test's hands.</summary>
public sealed class BoxTests : IDisposable
{
    readonly ServerFixture server = new();
    readonly Cable cable;
    readonly string folder;

    public BoxTests()
    {
        cable = new Cable(server.Server.CreateHandler());
        folder = Path.Combine(server.Folder, "box");
    }

    public void Dispose() => server.Dispose();

    sealed class Cable(HttpMessageHandler inner) : DelegatingHandler(inner), IHttpClientFactory
    {
        public bool Cut { get; set; }

        /// <summary>The server does the work, and then the answer is lost on the way back.</summary>
        public bool LoseAnswers { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Cut)
                throw new HttpRequestException("No cable.");
            var answer = await base.SendAsync(request, ct);
            return LoseAnswers ? throw new HttpRequestException("The answer was lost.") : answer;
        }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new("http://localhost") };
    }

    sealed class Env : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "";
    }

    BoxState NewBox(string id = "BOX-01", string? joinCode = null, string? keys = null) =>
        new(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["BoxId"] = id,
                        ["JoinCode"] = joinCode,
                        ["DataFolder"] = folder,
                        ["KeyFolder"] = keys ?? Path.Combine(server.Folder, "box-keys"),
                    }
                )
                .Build(),
            cable,
            NullLogger<BoxState>.Instance,
            new Env()
        );

    /// <summary>The whole box program in its practice mode, with its web addresses and everything that runs by itself.</summary>
    sealed class BoxProgram(string folder, string keys, Cable cable) : WebApplicationFactory<BoxState>
    {
        protected override void ConfigureWebHost(IWebHostBuilder b)
        {
            b.UseSetting("Practice", "true").UseSetting("DataFolder", folder).UseSetting("KeyFolder", keys);
            b.ConfigureTestServices(s => s.AddSingleton<IHttpClientFactory>(cable));
        }
    }

    async Task<(BoxProgram Program, HttpClient Http)> Running()
    {
        var program = new BoxProgram(folder, Path.Combine(server.Folder, "box-keys"), cable);
        var http = program.CreateClient();
        await Until(() => program.Services.GetRequiredService<BoxState>().Joined);
        return (program, http);
    }

    static async Task Until(Func<bool> done)
    {
        for (var tries = 0; !done(); tries++)
        {
            Assert.True(tries < 600, "It didn't happen within a minute.");
            await Task.Delay(100);
        }
    }

    static async Task<JsonElement> Ask(HttpClient http, string path, object body)
    {
        var answer = await http.PostAsJsonAsync($"/box/{path}", body);
        var text = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.IsSuccessStatusCode, text);
        return text.Length > 0 ? JsonSerializer.Deserialize<JsonElement>(text) : default;
    }

    static async Task Refused(HttpClient http, string path, object body, string reason)
    {
        var answer = await http.PostAsJsonAsync($"/box/{path}", body);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains(reason, await answer.Content.ReadAsStringAsync());
    }

    /// <summary>The first message a page gets when it starts listening.</summary>
    static async Task<string> Live(HttpClient http)
    {
        using var stream = await http.GetStreamAsync("/box/live");
        using var reader = new StreamReader(stream);
        return (await reader.ReadLineAsync())!["data: ".Length..];
    }

    async Task<BoxState> Started()
    {
        var box = NewBox();
        await box.Load();
        Assert.True(box.Joined, box.Problem);
        return box;
    }

    long ServerHas() => Scalar("SELECT lastSeq FROM boxes WHERE id = 'BOX-01'");

    long Scalar(string sql)
    {
        using var c = new Db(server.Database).Open();
        return c.ExecuteScalar<long>(sql);
    }

    [Fact]
    public async Task Work_done_offline_survives_a_power_cut_and_arrives_later()
    {
        var box = await Started();
        var before = ServerHas();
        cable.Cut = true;
        box.Record(EventTypes.Scan, "S-1", "scan");
        box.Record(EventTypes.Weight, "S-1", "std", 50.1, "mg");
        await Assert.ThrowsAsync<HttpRequestException>(() => box.Send(default));

        var restarted = await Started(); // the power came back before the network did
        Assert.Equal(2, restarted.Waiting);
        restarted.Record(EventTypes.Weight, "S-1", "smp", 250.2, "mg");
        cable.Cut = false;
        await restarted.Send(default);
        Assert.Equal((0, before + 3), (restarted.Waiting, ServerHas()));
    }

    [Fact]
    public async Task With_nothing_waiting_the_box_still_starts_without_a_network()
    {
        var box = await Started();
        box.Record(EventTypes.Scan, "S-1", "scan");
        await box.Send(default);
        cable.Cut = true;
        var restarted = await Started();
        Assert.Equal(box.LastSeq + 1, restarted.Record(EventTypes.Scan, "S-1", "scan").Seq);
    }

    [Fact]
    public async Task A_lost_answer_does_not_lose_or_double_a_record()
    {
        var box = await Started();
        var before = ServerHas();
        box.Record(EventTypes.Scan, "S-1", "scan");
        cable.LoseAnswers = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => box.Send(default));
        Assert.Equal((1, before + 1), (box.Waiting, ServerHas())); // the server has it, and the box doesn't know
        cable.LoseAnswers = false;
        await box.Send(default);
        Assert.Equal((0, before + 1), (box.Waiting, ServerHas()));
    }

    [Fact]
    public async Task Two_identical_photos_do_not_jam_the_box()
    {
        var box = await Started();
        var photo = PlateCamera.Shoot(4, "same second", 1);
        box.Record(EventTypes.Photo, "S-1", "plate", photo: photo);
        box.Record(EventTypes.Photo, "S-1", "plate", photo: photo);
        await box.Send(default);
        Assert.Equal((0, (string?)null), (box.Waiting, box.Problem));
    }

    [Fact]
    public async Task A_refused_record_is_written_in_the_audit_trail_once()
    {
        var box = await Started();
        box.Record(EventTypes.Scan, "S-1", "scan");
        await box.Send(default);
        using (var c = new Db(server.Database).Open())
            c.Execute("UPDATE boxes SET lastHash = 'changed' WHERE id = 'BOX-01'");
        box.Record(EventTypes.Scan, "S-1", "scan");
        for (var i = 0; i < 4; i++)
            await box.Send(default);
        Assert.Equal((1, 1L), (box.Waiting, Scalar("SELECT COUNT(*) FROM audit WHERE action = 'Record refused'")));
        Assert.NotNull(box.Problem);
    }

    [Fact]
    public async Task The_box_notices_when_the_server_has_lost_its_records()
    {
        var box = await Started();
        box.Record(EventTypes.Scan, "S-1", "scan");
        await box.Send(default);
        using (var c = new Db(server.Database).Open()) // a careful cheat removes the newest record and winds the counter back
            c.Execute(
                """
                DELETE FROM events WHERE boxId = 'BOX-01' AND seq = (SELECT lastSeq FROM boxes WHERE id = 'BOX-01');
                UPDATE boxes SET lastSeq = lastSeq - 1, lastHash = (SELECT hash FROM events WHERE boxId = 'BOX-01' ORDER BY seq DESC LIMIT 1) WHERE id = 'BOX-01';
                """
            );
        var restarted = await Started();
        await restarted.Send(default);
        Assert.Contains("lost records", restarted.Problem);
    }

    [Fact]
    public async Task A_new_box_joins_once_even_if_the_first_answer_is_lost()
    {
        var arjun = await server.As("arjun");
        var made = await (await arjun.PostAsJsonAsync("/api/boxes", new { name = "Bench 3" })).Content.ReadFromJsonAsync<JsonElement>();
        string id = made.GetProperty("id").GetString()!,
            code = made.GetProperty("code").GetString()!,
            keys = Path.Combine(folder, "keys");
        cable.LoseAnswers = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => NewBox(id, code, keys).Load());
        cable.LoseAnswers = false;
        var again = NewBox(id, code, keys);
        await again.Load();
        Assert.True(again.Joined, again.Problem);

        var thief = NewBox(id, code, Path.Combine(folder, "other-keys"));
        await thief.Load();
        Assert.False(thief.Joined); // the code works for one key only
    }

    [Fact]
    public async Task A_weight_is_saved_once_and_taking_it_off_unsaved_is_noticed()
    {
        var box = await Started();
        box.PrinterOn = false;
        var scale = new ScaleWatcher(new PracticeScale(), box, NullLogger<ScaleWatcher>.Instance);
        void Shows(double v) => scale.Heard("", new(true, v, "mg"));
        scale.WorkingOn("S-1", "std");
        Shows(50.1);
        Assert.Single(scale.Save("S-1", "std"));
        Assert.Throws<BoxRefused>(() => scale.Save("S-1", "std")); // a double click is not a second weighing
        Shows(0);
        var before = box.LastSeq;
        Shows(61.7);
        Shows(0);
        Assert.Equal(before + 1, box.LastSeq);
    }

    [Fact]
    public async Task Without_paper_a_steady_weight_signs_itself_once()
    {
        var box = await Started();
        var scale = new ScaleWatcher(new PracticeScale(), box, NullLogger<ScaleWatcher>.Instance);
        scale.WorkingOn("S-1", "before", recordByItself: true);
        void Shows(double v, bool steady = true) => scale.Heard("", new(steady, v, "g"));
        Shows(1.2, steady: false);
        Assert.Equal(0, box.Waiting);
        Shows(2.0092);
        Shows(2.0092); // it stays on the pan, and is still one reading
        Assert.Equal(1, box.Waiting);
        Shows(0);
        Shows(2.0150); // weighed again: that is a second reading, and it counts as one
        Assert.Equal(2, box.Waiting);
    }

    /// <summary>A scale in the test's hands, and what it made the box sign.</summary>
    sealed class Scale(BoxState box, Func<string, List<string>> rows)
    {
        public ScaleWatcher Watcher { get; } = new(new PracticeScale(), box, NullLogger<ScaleWatcher>.Instance);

        public void Shows(double v, bool steady = true) => Watcher.Heard("", new(steady, v, "g"));

        /// <summary>Everything signed, such as "weight S-1 before 2.015".</summary>
        public async Task<List<string>> Signed()
        {
            await box.Send(default);
            return rows(
                "SELECT concat_ws(' ', type, sampleId, step, value) FROM events WHERE boxId = 'BOX-01' AND machine = 'SC-01' AND at >= @since ORDER BY seq"
            );
        }
    }

    async Task<Scale> NewScale()
    {
        var since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new(await Started(), sql =>
        {
            using var c = new Db(server.Database).Open();
            return c.Query<string>(sql, new { since }).AsList();
        });
    }

    [Fact]
    public async Task A_dish_left_on_the_pan_is_not_signed_again_for_the_next_step()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        scale.Shows(2.015);
        Assert.False(scale.Watcher.ClearFirst);
        scale.Watcher.WorkingOn("S-1", "after", recordByItself: true);
        Assert.True(scale.Watcher.ClearFirst);
        scale.Shows(2.015);
        Assert.Throws<BoxRefused>(() => scale.Watcher.Save("S-1", "after"));
        scale.Shows(0);
        Assert.False(scale.Watcher.ClearFirst);
        scale.Shows(1.982);
        Assert.Equal(["weight S-1 before 2.015", "weight S-1 after 1.982"], await scale.Signed());
    }

    [Fact]
    public async Task Powder_added_after_the_weight_was_signed_is_recorded_as_not_saved()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        scale.Shows(2.015);
        scale.Shows(2.0151); // only the last digit flickering
        scale.Shows(2.2, steady: false); // powder is added
        scale.Shows(2.5);
        scale.Shows(0);
        scale.Shows(2.02);
        scale.Shows(2.3, steady: false);
        scale.Shows(2.6);
        scale.Watcher.WorkingOn("S-1", "after", recordByItself: true); // the step changes before the dish comes off
        scale.Shows(2.6);
        scale.Shows(0);
        Assert.Equal(
            ["weight S-1 before 2.015", "weight_unsaved S-1 before 2.5", "weight S-1 before 2.02", "weight_unsaved S-1 before 2.6"],
            await scale.Signed()
        );
    }

    [Fact]
    public async Task Dried_powder_that_slowly_takes_up_water_is_still_one_weighing()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "after", recordByItself: true);
        foreach (var creeping in new[] { 1.9725, 1.9731, 1.9746, 1.9752 })
            scale.Shows(creeping);
        scale.Shows(0);
        Assert.Equal(["weight S-1 after 1.9725"], await scale.Signed());
    }

    [Fact]
    public async Task Every_weight_that_settled_on_the_pan_is_recorded()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        foreach (var settled in new[] { 2.015, 2.5, 2.2 })
        {
            scale.Shows(settled, steady: false);
            scale.Shows(settled);
        }
        scale.Shows(0);
        Assert.Equal(["weight S-1 before 2.015", "weight_unsaved S-1 before 2.5", "weight_unsaved S-1 before 2.2"], await scale.Signed());
    }

    [Fact]
    public async Task Another_dish_put_on_without_an_empty_pan_in_between_does_not_disappear()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        scale.Shows(2.015);
        scale.Watcher.WorkingOn("S-1", "after", recordByItself: true);
        scale.Shows(1.2, steady: false);
        scale.Shows(1.982);
        Assert.True(scale.Watcher.ClearFirst);
        scale.Shows(0);
        Assert.Equal(["weight S-1 before 2.015", "weight_unsaved S-1 after 1.982"], await scale.Signed());
    }

    [Fact]
    public async Task A_weight_with_no_test_open_belongs_to_no_test_and_never_to_the_next_one()
    {
        var scale = await NewScale();
        scale.Shows(5);
        scale.Shows(0);
        scale.Shows(6); // still on the pan when a test is opened
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        scale.Shows(6);
        scale.Shows(0);
        scale.Watcher.WorkingOn(null, null); // the test is closed
        scale.Shows(7);
        scale.Shows(0);
        Assert.Equal(["weight_unsaved 5", "weight_unsaved 6", "weight_unsaved 7"], await scale.Signed());
    }

    [Fact]
    public async Task Less_than_nothing_on_the_scale_is_an_empty_pan()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        scale.Shows(-0.5);
        scale.Shows(2.015);
        scale.Shows(-0.5); // lifted off
        scale.Shows(2.02);
        Assert.Equal(["weight S-1 before 2.015", "weight S-1 before 2.02"], await scale.Signed());
    }

    [Fact]
    public async Task A_step_opened_for_paper_can_change_to_signing_by_itself()
    {
        var scale = await NewScale();
        scale.Watcher.WorkingOn("S-1", "before");
        scale.Shows(2.015);
        Assert.Empty(await scale.Signed());
        scale.Watcher.WorkingOn("S-1", "before", recordByItself: true);
        scale.Shows(2.015);
        scale.Shows(0);
        Assert.Equal(["weight S-1 before 2.015"], await scale.Signed());
    }

    [Fact]
    public async Task The_practice_scale_goes_on_to_the_next_step_without_getting_stuck()
    {
        var (program, http) = await Running();
        using var _ = program;
        Task Place(string step, double value) =>
            Ask(
                http,
                "scale/place",
                new
                {
                    sampleId = "S-9",
                    step,
                    value,
                    unit = "g",
                    decimals = 4,
                    byItself = true,
                }
            );
        long Has(string type, string step, double value) =>
            Scalar(
                FormattableString.Invariant($"SELECT COUNT(*) FROM events WHERE sampleId = 'S-9' AND type = '{type}' AND step = '{step}' AND value = {value}")
            );

        await Place("before", 2.015);
        await Until(() => Has("weight", "before", 2.015) == 1);
        await Place("before", 2.5); // powder added in the same step
        await Until(() => program.Services.GetRequiredService<ScaleWatcher>().Reading.Line is { Stable: true, Value: 2.5 });
        Assert.Equal(0, Has("weight", "before", 2.5));
        await Place("after", 1.982); // at once, with the last dish still on
        await Until(() => Has("weight", "after", 1.982) == 1);
        Assert.Equal(1, Has("weight_unsaved", "before", 2.5));
        Assert.Contains("\"clearFirst\":false", await Live(http));
    }

    // ---- Who has the bench

    [Fact]
    public void The_bench_knows_which_page_has_it()
    {
        var bench = new Bench();
        Assert.Null(bench.By); // after a start the box has forgotten, and a page can tell
        bench.Set("S-1", "acidity", EventTypes.Value, "page-one");
        bench.Set("S-2", "acidity", EventTypes.Value, "page-two");
        bench.Set(null, null, null, "page-one"); // the first page closes, and the bench isn't its own to free
        Assert.Equal(("page-two", "S-2"), (bench.By, bench.For(EventTypes.Value).SampleId));
        bench.Set(null, null, null, "page-two");
        Assert.Equal((null, null), (bench.By, bench.For(EventTypes.Value).SampleId));
        Assert.Throws<BoxRefused>(() => bench.Set("S-1", "acidity", EventTypes.Value, new string('x', 41)));
    }

    [Fact]
    public async Task A_page_that_lost_the_bench_cannot_put_its_reading_on_another_test()
    {
        var (program, http) = await Running();
        using var _ = program;
        const string Taken = "Another test is using the bench. Take it back first.";
        Assert.Contains("\"bench\":null", await Live(http));
        await Ask(
            http,
            "work",
            new
            {
                sampleId = "S-8",
                step = "acidity",
                type = "value",
                by = "page-one",
            }
        );
        await Ask(
            http,
            "work",
            new
            {
                sampleId = "S-9",
                step = "acidity",
                type = "value",
                by = "page-two",
            }
        );
        var live = await Live(http);
        Assert.Contains("\"bench\":\"page-two\"", live);
        Assert.DoesNotContain("S-9", live); // anyone can listen to this on the hosted demo

        foreach (var path in new[] { "practice/dip", "practice/sample-air" })
        {
            await Refused(
                http,
                path,
                new
                {
                    sampleId = "S-8",
                    value = 6.2,
                    by = "page-one",
                },
                Taken
            );
            await Refused(http, path, new { sampleId = "S-8", value = 6.2 }, Taken); // a page that gives no word is known by its sample
        }
        await Ask(
            http,
            "practice/dip",
            new
            {
                sampleId = "S-9",
                value = 5.1,
                by = "page-two",
            }
        );
        await Until(() => Scalar("SELECT COUNT(*) FROM events WHERE type = 'value' AND sampleId = 'S-9' AND value = 5.1") == 1);
        await Ask(http, "practice/sample-air", new { sampleId = "S-9", value = 1000 });
        await Until(() => Scalar("SELECT COUNT(*) FROM events WHERE type = 'run' AND sampleId = 'S-9' AND value = 1000") == 1);
        Assert.Equal(0, Scalar("SELECT COUNT(*) FROM events WHERE sampleId = 'S-8'"));
    }

    // ---- The practice machines

    [Fact]
    public async Task A_display_is_signed_as_soon_as_the_camera_reads_it()
    {
        var (program, http) = await Running();
        using var _ = program;
        object Photo(byte[] picture) =>
            new
            {
                sampleId = "S-9",
                step = "purity",
                unit = "uS/cm",
                image = Convert.ToBase64String(picture),
            };

        var read = await Ask(http, "display/look", Photo(DisplayCamera.Shoot("1.85", "uS/cm", "Meter", 7)));
        Assert.Equal(1.85, read.GetProperty("value").GetDouble());
        Assert.Equal("CM-01", read.GetProperty("event").GetProperty("machine").GetString());
        await Until(() =>
            Scalar("SELECT COUNT(*) FROM events e JOIN photos p ON p.sha = e.photoSha WHERE e.type = 'display' AND e.sampleId = 'S-9' AND e.value = 1.85") == 1
        );

        var unread = await Ask(http, "display/look", Photo(PlateCamera.Shoot(5, "not a display", 1)));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (unread.GetProperty("event").ValueKind, unread.GetProperty("value").ValueKind));
        Assert.True(unread.TryGetProperty("confidence", out var _));
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsJsonAsync("/box/display/right", new { })).StatusCode);
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM events WHERE type = 'display' AND sampleId = 'S-9'"));
    }

    [Fact]
    public async Task A_page_that_disappears_without_a_word_gives_the_bench_back()
    {
        var (program, http) = await Running();
        using var _ = program;
        var bench = program.Services.GetRequiredService<Bench>();
        var (first, second) = (await http.GetStreamAsync("/box/live?by=meera-page"), await http.GetStreamAsync("/box/live?by=meera-page"));
        await first.ReadExactlyAsync(new byte[10]);
        await second.ReadExactlyAsync(new byte[10]);
        await Ask(
            http,
            "work",
            new
            {
                sampleId = "S-1",
                step = "acidity",
                type = "value",
                by = "meera-page",
            }
        );
        await first.DisposeAsync(); // the same page is still listening on its other connection
        await Task.Delay(4000);
        Assert.Equal("meera-page", bench.By);
        await second.DisposeAsync(); // the tab is closed, and nobody says goodbye
        await Until(() => bench.By is null);
    }

    [Fact]
    public async Task The_practice_incubator_speaks_at_the_start_and_stops_when_told()
    {
        var since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var (program, http) = await Running();
        using var _ = program;
        await Until(() =>
            Scalar($"SELECT COUNT(*) FROM events WHERE type = 'temperature' AND at >= {since} AND machine = 'IN-01' AND value BETWEEN 32 AND 33") == 1
        );

        await Ask(http, "reload", new { }); // the practice lab is set up again, and the box goes on from the server's number
        var e = await Ask(http, "scan", new { sampleId = "S-9", step = "scan" });
        await Until(() => ServerHas() == e.GetProperty("seq").GetInt64());

        var incubator = program.Services.GetServices<IHostedService>().OfType<PracticeIncubator>().Single();
        await incubator.StopAsync(default);
        Assert.True(incubator.ExecuteTask!.IsCanceled);
    }

    // ---- The three ways into a machine

    static PortMachine Port(BoxState box, Bench bench, Func<string, PortLine?> parse, string id = "PH-01") =>
        new(id, "A machine", new PracticePort(), parse, box, bench, NullLogger.Instance);

    FileMachine LeakTester(BoxState box) =>
        new("LT-01", "Glove leak tester", Path.Combine(folder, "leak"), EventTypes.File, "report", Formats.Results, box, NullLogger.Instance);

    static string Report(string sample, double loss, string time) =>
        FormattableString.Invariant($"Test,Glove leak test\nSample,{sample}\nTime,{time}\nResult,{loss},Pa\n");

    [Fact]
    public async Task A_port_machine_signs_a_reading_by_itself_once_it_is_steady()
    {
        var box = await Started();
        var bench = new Bench();
        bench.Set("S-1", "acidity", EventTypes.Value);
        var meter = Port(box, bench, Formats.Acidity);
        Assert.Null(meter.Heard("PH-01,6.91,pH,25.1 C,MOVING"));
        var e = meter.Heard("PH-01,6.82,pH,25.1 C,STEADY")!;
        Assert.Equal(("S-1", "acidity", 6.82, "pH", "PH-01"), (e.SampleId, e.Step, e.Value, e.Unit, e.Machine));
        await box.Send(default);
        Assert.Equal((0, (string?)null), (box.Waiting, box.Problem)); // the server accepts a record with a machine's name in it
    }

    [Fact]
    public async Task A_line_the_box_does_not_understand_is_shown_and_never_guessed_at()
    {
        var box = await Started();
        var meter = Port(box, new Bench(), Formats.Acidity);
        foreach (var odd in new[] { "", "ERROR 12", "PH-01,abc,pH,25.1 C,STEADY", "PH-01,1e999,pH,25.1 C,STEADY", "PH-01,6.82,mV,25.1 C,STEADY" })
            Assert.Null(meter.Heard(odd));
        Assert.Equal(0, box.Waiting);
        Assert.Equal("PH-01,6.82,mV,25.1 C,STEADY", meter.View.LastText);
    }

    [Fact]
    public async Task A_machine_the_box_does_not_understand_says_so_until_it_sends_a_good_line()
    {
        var box = await Started();
        var meter = Port(box, new Bench(), Formats.Acidity);
        meter.Heard("ERROR 12");
        Assert.NotNull(meter.View.Problem);
        meter.Heard(" ");
        Assert.Equal("ERROR 12", meter.View.LastText); // an empty line says nothing
        meter.Heard("PH-01,6.91,pH,25.1 C,MOVING");
        Assert.Null(meter.View.Problem);

        var scale = new ScaleWatcher(new PracticeScale(), box, NullLogger<ScaleWatcher>.Instance);
        scale.Heard("S S    50.12 mg");
        scale.Heard("S +"); // too much on the pan
        Assert.NotNull(scale.View.Problem);
        Assert.Throws<BoxRefused>(() => scale.Save("S-1", "std")); // the last weight isn't what is on it now
        scale.Heard("S S    50.12 mg");
        Assert.Null(scale.View.Problem);
    }

    [Fact]
    public async Task A_reading_nobody_was_waiting_for_is_kept_without_a_step()
    {
        var box = await Started();
        var bench = new Bench();
        bench.Set("S-1", "before", EventTypes.Weight); // the bench waits for a weight, and the pH meter speaks
        var e = Port(box, bench, Formats.Acidity).Heard("PH-01,6.82,pH,25.1 C,STEADY")!;
        Assert.Equal(("S-1", (string?)null), (e.SampleId, e.Step));
    }

    [Fact]
    public async Task A_temperature_belongs_to_the_incubator_and_to_no_sample()
    {
        var box = await Started();
        var bench = new Bench();
        bench.Set("S-1", "plate", EventTypes.Photo);
        var e = Port(box, bench, Formats.Incubator, "IN-01").Heard("IN-01,32.4,C")!;
        Assert.Equal(((string?)null, 32.4), (e.SampleId, e.Value));
    }

    [Fact]
    public async Task A_results_file_is_copied_before_the_next_one_replaces_it()
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        var same = Path.Combine(tester.Folder, "report.csv"); // the machine uses one name for every test
        File.WriteAllText(same, Report("S-1", 92.5, "10:02"));
        Assert.Equal(92.5, Assert.Single(tester.Look()).Value);
        File.WriteAllText(same, Report("S-1", 14.0, "10:09"));
        Assert.Equal(14.0, Assert.Single(tester.Look()).Value);
        Assert.Empty(tester.Look()); // looking again takes nothing twice
        await box.Send(default);
        Assert.Equal((0, (string?)null), (box.Waiting, box.Problem));
        Assert.Equal(2, Scalar("SELECT COUNT(DISTINCT p.sha) FROM photos p JOIN events e ON e.photoSha = p.sha WHERE p.kind = 'file' AND e.sampleId = 'S-1'")); // both files are on the server, word for word
    }

    [Fact]
    public async Task Half_a_file_is_left_until_it_is_whole()
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        var path = Path.Combine(tester.Folder, "report.csv");
        var whole = Report("S-1", 14.0, "10:02");
        File.WriteAllText(path, whole[..30]);
        Assert.Empty(tester.Look());
        File.WriteAllText(path, whole);
        Assert.Single(tester.Look());
    }

    /// <summary>Enough looks for a file to count as bad, and not as one still being written.</summary>
    static List<BoxEvent> LookForAWhile(FileMachine tester) => [.. Enumerable.Range(0, 6).SelectMany(_ => tester.Look())];

    /// <summary>Takes away the right to read a file, as a shared folder with the wrong settings would.</summary>
    static void Forbid(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var file = new FileInfo(path);
            var rights = file.GetAccessControl();
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            rights.AddAccessRule(new(me, System.Security.AccessControl.FileSystemRights.ReadData, System.Security.AccessControl.AccessControlType.Deny));
            file.SetAccessControl(rights);
        }
        else
            File.SetUnixFileMode(path, UnixFileMode.None);
    }

    [Theory]
    [InlineData("a refused sample name")]
    [InlineData("a name that is too long")]
    [InlineData("no permission to read it")]
    [InlineData("not a result")]
    [InlineData("too big")]
    public async Task One_bad_file_is_named_and_never_stops_the_others(string wrong)
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        var bad = Path.Combine(tester.Folder, "a.csv");
        File.WriteAllText(
            bad,
            wrong switch
            {
                "a refused sample name" => Report("S-1|2", 14.0, "10:02"),
                "a name that is too long" => Report(new string('S', 61), 14.0, "10:02"),
                "not a result" => "Sample,S-1\nResult,OVER,Pa\n",
                "too big" => new string('\n', 1_000_000) + Report("S-1", 14.0, "10:02"),
                _ => Report("S-1", 14.0, "10:02"),
            }
        );
        if (wrong == "no permission to read it")
            Forbid(bad);
        File.WriteAllText(Path.Combine(tester.Folder, "result.csv"), Report("S-2", 9.5, "10:05"));
        Assert.Equal("S-2", Assert.Single(tester.Look()).SampleId);
        Assert.Null(tester.View.Problem); // one look isn't enough to call it bad
        Assert.Empty(LookForAWhile(tester));
        Assert.Contains("a.csv", tester.View.Problem);
        File.Delete(bad);
        tester.Look();
        Assert.Null(tester.View.Problem);
    }

    [Fact]
    public async Task A_result_out_of_range_is_kept_even_if_the_next_file_replaces_it()
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        var same = Path.Combine(tester.Folder, "report.csv");
        File.WriteAllText(same, "Sample,S-1\nResult,OVER,Pa\n");
        LookForAWhile(tester);
        LookForAWhile(tester);
        Assert.Equal(1, box.Waiting); // signed once, with no number
        File.WriteAllText(same, Report("S-1", 14.0, "10:09"));
        Assert.Single(tester.Look());
        await box.Send(default);
        Assert.Equal((0, (string?)null), (box.Waiting, box.Problem));
        Assert.Equal(1, Scalar("SELECT COUNT(*) FROM events WHERE type = 'file' AND value IS NULL AND sampleId IS NULL AND machine = 'LT-01'"));
    }

    [Fact]
    public async Task A_bad_file_that_is_put_right_is_taken_and_no_longer_named()
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        var path = Path.Combine(tester.Folder, "report.csv");
        File.WriteAllText(path, Report("S-1", 14.0, "10:02")[..30]);
        Assert.Empty(LookForAWhile(tester));
        Assert.Contains("report.csv", tester.View.Problem);
        File.WriteAllText(path, Report("S-1", 14.0, "10:02"));
        Assert.Single(tester.Look());
        Assert.Null(tester.View.Problem);
    }

    [Fact]
    public async Task The_list_of_taken_files_survives_a_restart()
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        File.WriteAllText(Path.Combine(tester.Folder, "report.csv"), Report("S-1", 14.0, "10:02"));
        Assert.Single(tester.Look());
        await box.Send(default); // delivered, so only the list still knows about it
        Assert.Empty(LeakTester(await Started()).Look());
    }

    [Fact]
    public async Task A_power_cut_before_the_taken_list_is_saved_does_not_sign_the_file_twice()
    {
        var box = await Started();
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        File.WriteAllText(Path.Combine(tester.Folder, "report.csv"), Report("S-1", 14.0, "10:02"));
        Assert.Single(tester.Look());
        File.Delete(Path.Combine(tester.Folder, ".taken.json"));
        var restarted = await Started();
        await restarted.Send(default); // the record may be gone from the box before the folder is looked at
        var again = LeakTester(restarted);
        Assert.Empty(again.Look());
        Assert.Empty(LeakTester(await Started()).Look()); // and the list is whole again
    }

    [Fact]
    public async Task Readings_taken_with_the_network_down_arrive_later_in_order()
    {
        var box = await Started();
        var before = ServerHas();
        cable.Cut = true;
        var bench = new Bench();
        bench.Set("S-1", "acidity", EventTypes.Value);
        Port(box, bench, Formats.Acidity).Heard("PH-01,6.82,pH,25.1 C,STEADY");
        var tester = LeakTester(box);
        Directory.CreateDirectory(tester.Folder);
        File.WriteAllText(Path.Combine(tester.Folder, "report.csv"), Report("S-2", 14.0, "10:02"));
        tester.Look();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => box.Send(default));
        Assert.Equal(2, box.Waiting);
        cable.Cut = false;
        await box.Send(default);
        Assert.Equal((0, before + 2), (box.Waiting, ServerHas()));
    }

    [Fact]
    public void A_display_is_read_from_its_photo()
    {
        var eye = DisplayReader.Load();
        foreach (var number in new[] { "1.28", "0.97", "1284", "-3.5", "76.04" })
            Assert.Equal(number, eye.Read(DisplayCamera.Shoot(number, "uS/cm", "Meter", 7)).Text);
        Assert.Null(eye.Read(PlateCamera.Shoot(5, "not a display", 1)).Value);
    }

    [Fact]
    public void Old_records_without_a_machines_name_still_fit_their_signature()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var log = new BoxLog("BOX-01", key);
        var old = log.Record(EventTypes.Weight, 1, "S-1", "before", 2, "g");
        var named = log.Record(EventTypes.Weight, 2, "S-1", "before", 2, "g", machine: "SC-01");
        Assert.StartsWith("v1|", EventChain.Canonical(old));
        Assert.True(EventChain.IsGenuine(old, key) && EventChain.IsGenuine(named, key));
        named.Machine = "SC-02"; // saying it came from another machine breaks the signature
        Assert.False(EventChain.IsGenuine(named, key));
        named.Machine = null;
        Assert.False(EventChain.IsGenuine(named, key));
    }

    [Fact]
    public async Task The_incubator_hands_over_what_it_logged_while_the_box_was_off()
    {
        var box = await Started();
        var incubator = new PracticeIncubator(new PracticePort(), box);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        const long hour = 3_600_000;
        incubator.CatchUp(now - 30 * hour, now);
        Assert.Equal(7, box.Waiting); // every four hours, up to now
        await box.Send(default);
        Assert.Equal((0, (string?)null), (box.Waiting, box.Problem));
        Assert.True((await box.Head()).LastHeat > now - 5 * hour);
        incubator.CatchUp(now - 2 * hour, now); // nothing was missed
        Assert.Equal(0, box.Waiting);
    }
}

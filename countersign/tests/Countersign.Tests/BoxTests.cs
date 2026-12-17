using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Box;
using Countersign.Core;
using Countersign.Imaging;
using Countersign.Server;
using Dapper;
using Microsoft.Extensions.Configuration;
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
}

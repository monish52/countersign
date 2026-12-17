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
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Coldpass.Tests;

/// <summary>The whole program on its own database. The clock is stopped, and the tests move it by hand.</summary>
public sealed class EngineTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "coldpass-" + Guid.NewGuid().ToString("N")[..8]);
    WebApplicationFactory<Engine>? app;

    string Database => Path.Combine(folder, "coldpass.db");

    (Engine Engine, HttpClient Http) Start()
    {
        app = new WebApplicationFactory<Engine>().WithWebHostBuilder(b => b.UseSetting("Database", Database).UseSetting("Practice", "true"));
        var http = app.CreateClient();
        var engine = app.Services.GetRequiredService<Engine>();
        engine.Clock(false, null);
        return (engine, http);
    }

    void Stop()
    {
        app?.Dispose();
        app = null;
        SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        Stop();
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    static JsonElement Look(Engine e) => JsonSerializer.SerializeToElement(e.View(), JsonSerializerOptions.Web);

    static int Problems(Engine e) => JsonSerializer.SerializeToElement(e.Verify(), JsonSerializerOptions.Web).GetProperty("problems").GetArrayLength();

    [Fact]
    public async Task A_bad_emergency_changes_nothing_and_the_network_keeps_running()
    {
        var (e, http) = Start();
        var before = Look(e).GetProperty("needs").GetInt32();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await http.PostAsJsonAsync(
                    "/api/emergency",
                    new
                    {
                        site = "nowhere",
                        group = "O+",
                        units = 1,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(before, Look(e).GetProperty("needs").GetInt32());
        e.Advance(130); // past two hourly rounds, where a request from nowhere used to stop the program
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/network")).StatusCode);
    }

    [Fact]
    public void An_emergency_that_fails_says_so()
    {
        var (e, _) = Start();
        e.StartEmergency("coast", Array.IndexOf(Blood.Groups, "AB-"), 20);
        e.Advance(Limits.GiveUp + 61);
        var emergency = Look(e).GetProperty("emergency");
        Assert.NotEqual(JsonValueKind.Null, emergency.GetProperty("done").ValueKind);
        Assert.True(emergency.GetProperty("missed").GetInt32() > 0);
        Assert.Contains("never came", Look(e).GetProperty("notes").ToString());
    }

    [Fact]
    public void After_a_restart_the_network_carries_on_and_every_signature_still_fits()
    {
        var (e, _) = Start();
        e.Advance(300);
        Assert.Equal(0, Problems(e)); // this saves too
        var before = Look(e);
        Stop();
        (e, _) = Start();
        Assert.Equal(before.GetProperty("records").GetInt64(), Look(e).GetProperty("records").GetInt64());
        e.Advance(300);
        Assert.Equal(0, Problems(e));
        Assert.True(Look(e).GetProperty("records").GetInt64() > before.GetProperty("records").GetInt64());
    }

    [Fact]
    public void A_changed_reading_takes_the_bags_that_lean_on_it_off_the_shelf()
    {
        var (e, _) = Start();
        Assert.Equal(0, Problems(e));
        long seq;
        using (var c = new SqliteConnection($"Data Source={Database};Pooling=False"))
        {
            c.Open();
            using var q = c.CreateCommand();
            q.CommandText = "SELECT MAX(seq) FROM records WHERE boxId = 'north-1' AND type = 'reading'";
            seq = (long)q.ExecuteScalar()!;
        }
        var held = Look(e).GetProperty("held").GetArrayLength();
        e.Tamper("north-1", seq, 2);
        Assert.Equal(1, Problems(e));
        Assert.True(Look(e).GetProperty("held").GetArrayLength() > held);
        var bag = Look(e).GetProperty("held").EnumerateArray().First(b => b.GetProperty("held").GetString()!.Contains("changed")).GetProperty("id").GetInt32();
        Assert.Throws<NetworkError>(() => e.Decide(bag, true)); // and nobody can wave it through
    }
}

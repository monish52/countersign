using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Countersign.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Relay.Tests;

/// <summary>The whole program on its own database. The lab clock is stopped, and the tests move it by hand.</summary>
public sealed class EngineTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "relay-" + Guid.NewGuid().ToString("N")[..8]);
    readonly List<WebApplicationFactory<Engine>> started = [];

    string Database => Path.Combine(folder, "relay.db");

    (Engine Engine, HttpClient Http) Start()
    {
        var app = new WebApplicationFactory<Engine>().WithWebHostBuilder(b => b.UseSetting("Database", Database).UseSetting("Practice", "true"));
        started.Add(app);
        var http = app.CreateClient();
        var engine = app.Services.GetRequiredService<Engine>();
        engine.Clock(false, null);
        return (engine, http);
    }

    void Stop()
    {
        foreach (var a in started)
            a.Dispose();
        started.Clear();
        SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        Stop();
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    static JsonElement Look(Engine e) => JsonSerializer.SerializeToElement(e.View(), JsonSerializerOptions.Web);

    /// <summary>Moves the lab until it asks a person something of this kind.</summary>
    static JsonElement Until(Engine e, string kind)
    {
        for (var i = 0; i < 400; i++)
        {
            foreach (var a in Look(e).GetProperty("asks").EnumerateArray())
                if (a.GetProperty("kind").GetString() == kind)
                    return a;
            e.Advance(1);
        }
        throw new Xunit.Sdk.XunitException($"The lab never asked about \"{kind}\".");
    }

    [Fact]
    public async Task After_a_restart_the_lab_carries_on_and_no_record_is_lost_or_doubled()
    {
        var (e, http) = Start();
        e.Advance(90);
        e.Verify(); // saves
        var before = Look(e);
        Stop();

        (e, http) = Start();
        var after = Look(e);
        Assert.Equal(before.GetProperty("records").GetInt64(), after.GetProperty("records").GetInt64());
        Assert.True(after.GetProperty("t").GetDouble() >= before.GetProperty("t").GetDouble());
        e.Advance(60);
        var check = await (await http.PostAsync("/api/records/verify", null)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, check.GetProperty("problems").GetArrayLength());
        Assert.True(check.GetProperty("count").GetInt64() > before.GetProperty("records").GetInt64());
    }

    [Fact]
    public void Records_without_their_key_are_kept_and_the_lab_refuses_to_start()
    {
        var (e, _) = Start();
        e.Advance(60);
        e.Verify();
        Stop();
        File.Delete(Path.ChangeExtension(Database, ".key"));
        Assert.Contains("is missing", Assert.ThrowsAny<Exception>(() => Start()).ToString());
        using var c = new SqliteConnection($"Data Source={Database};Pooling=False");
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT COUNT(*) FROM records";
        Assert.True((long)q.ExecuteScalar()! > 0);
    }

    [Fact]
    public async Task One_visitor_cannot_fill_the_lab_or_its_list_of_tests_for_good()
    {
        var (_, http) = Start();
        Task<HttpResponseMessage> Order() =>
            http.PostAsJsonAsync(
                "/api/orders",
                new
                {
                    recipeId = "strength",
                    count = 40,
                    batch = "x",
                    dueIn = 100,
                }
            );
        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
            answers.Add((await Order()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, answers[0]);
        Assert.Equal(HttpStatusCode.BadRequest, answers[^1]);

        Task<HttpResponseMessage> Test(int i) =>
            http.PostAsJsonAsync("/api/recipes", new { name = $"Test {i}", steps = new[] { new { kind = "scale", minutes = 5 } } });
        for (var i = 0; i < 60; i++)
            await Test(i);
        Assert.Equal(HttpStatusCode.BadRequest, (await Test(61)).StatusCode);
        await http.PostAsync("/api/reset", null);
        Assert.Equal(HttpStatusCode.OK, (await Test(62)).StatusCode);
    }

    [Fact]
    public void Holding_the_batch_really_holds_it_and_the_answer_is_signed()
    {
        var (e, _) = Start();
        var ask = Until(e, "failed");
        e.Answer(ask.GetProperty("id").GetInt32(), "Hold the batch");
        e.Advance(600);
        var order = Look(e).GetProperty("orders").EnumerateArray().First(o => o.GetProperty("id").GetString() == "R-001");
        Assert.True(order.GetProperty("held").GetBoolean());
        Assert.True(order.GetProperty("done").GetInt32() < order.GetProperty("total").GetInt32());
        using var store = started[0].Services.CreateScope();
        e.Verify();
        Assert.Contains(store.ServiceProvider.GetRequiredService<Store>().Records(null, 5000), r => r.Type == "decision" && r.Step == "Hold the batch");
    }

    [Fact]
    public void Deleting_the_newest_records_is_noticed()
    {
        var (e, _) = Start();
        e.Advance(90);
        Assert.Empty(e.Verify().Problems);
        using (var c = new SqliteConnection($"Data Source={Database};Pooling=False"))
        {
            c.Open();
            using var q = c.CreateCommand();
            q.CommandText = "DELETE FROM records WHERE seq > (SELECT MAX(seq) - 3 FROM records)";
            q.ExecuteNonQuery();
        }
        Assert.Contains(e.Verify().Problems, p => p.Kind == ChainProblemKind.Missing);
    }

    [Fact]
    public async Task A_new_test_cannot_replace_one_that_exists_and_bad_input_is_refused_politely()
    {
        var (_, http) = Start();
        async Task<HttpStatusCode> Add(object body) => (await http.PostAsJsonAsync("/api/recipes", body)).StatusCode;
        Assert.Equal(HttpStatusCode.BadRequest, await Add(new { name = "Strength", steps = new[] { new { kind = "scale", minutes = 4 } } })); // the built-in one has this ID
        Assert.Equal(HttpStatusCode.BadRequest, await Add(new { name = "Odd", steps = new object?[] { null } }));
        Assert.Equal(HttpStatusCode.OK, await Add(new { name = "Quick look", steps = new[] { new { kind = "scale", minutes = 4 } } }));
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/orders/read", new { text = new string('x', 900), now = 0 })).StatusCode);

        var fromElsewhere = new HttpRequestMessage(HttpMethod.Post, "/api/reset");
        fromElsewhere.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(fromElsewhere)).StatusCode);
    }
}

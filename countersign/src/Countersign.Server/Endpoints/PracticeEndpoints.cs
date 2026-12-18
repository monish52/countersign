using Countersign.Core;
using Dapper;

namespace Countersign.Server;

/// <summary>Only mapped in the practice lab. Start the server with "Practice": false and these addresses don't exist.</summary>
public static class PracticeEndpoints
{
    public static void MapPractice(this RouteGroupBuilder api)
    {
        api.MapPost("/practice/reset", Reset);
        api.MapPost("/practice/edit-record", EditRecord);
    }

    static int resetting;

    static async Task Reset(Seeder seeder, Live live, IHttpClientFactory http, ILogger<Seeder> log)
    {
        if (Interlocked.Exchange(ref resetting, 1) == 1)
            throw new RuleBroken("The practice lab is already being set up again. Give it a few minutes.");
        try
        {
            await Task.Run(seeder.Run);
            live.Fresh();
        }
        finally
        {
            resetting = 0;
        }
        try
        {
            await http.CreateClient("box").PostAsync("/box/reload", null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogInformation("The bench box isn't running, so it wasn't reset: {Reason}", e.Message);
        }
        await live.Changed("all");
    }

    /// <summary>What a dishonest person with the database password would do: make the stored record agree with the paper.</summary>
    static async Task EditRecord(EditRecord r, Db db, Live live)
    {
        if (!double.IsFinite(r.Value ?? 0))
            throw new RuleBroken("Type a number.");
        var sampleId = db.Write(c =>
        {
            var e = c.QueryFirstOrDefault<BoxEvent>("SELECT * FROM events WHERE boxId = @BoxId AND seq = @Seq", r) ?? throw new NotHere("No such record.");
            c.Execute(
                r.Delete ? "DELETE FROM events WHERE boxId = @BoxId AND seq = @Seq" : "UPDATE events SET value = @Value WHERE boxId = @BoxId AND seq = @Seq",
                r
            );
            if (e.SampleId is not null)
                Comparison.Run(c, e.SampleId, Clock.Now());
            return e.SampleId;
        });
        await live.Changed("sample", sampleId);
    }
}

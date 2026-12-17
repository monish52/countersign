// The program that runs inside the bench box. On a real bench it runs on a small computer wired to the
// scale, scanner and camera. Here the sensors are made up, and everything after them is the real thing:
// reading the scale's text, signing, numbering, saving while offline and sending.
using System.Text.Json;
using Countersign.Box;
using Countersign.Core;
using Countersign.Imaging;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var screens = (config["Screens"] ?? "http://localhost:5200,http://localhost:5173").Split(',');
builder.Logging.AddFilter("System.Net.Http", LogLevel.Warning);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(screens).AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddHttpClient("server", h =>
{
    h.BaseAddress = new(config["ServerUrl"] ?? "http://localhost:5200");
    h.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<BoxState>();
builder.Services.AddSingleton<IScaleLink>(_ => config["ScalePort"] is { Length: > 0 } port ? new SerialScale(port) : new PracticeScale());
builder.Services.AddSingleton<ScaleWatcher>();
builder.Services.AddHostedService(p => p.GetRequiredService<ScaleWatcher>());
builder.Services.AddHostedService<Sender>();

var app = builder.Build();
app.UseCors();
app.Use(
    async (http, next) =>
    {
        // The box has no sign-in, so at least another website can't press its buttons through the browser on the bench.
        if (http.Request.Method != "GET" && http.Request.Headers["Sec-Fetch-Site"] == "cross-site")
        {
            http.Response.StatusCode = 403;
            await http.Response.WriteAsJsonAsync(new { message = "That came from another website." });
            return;
        }
        try
        {
            await next();
        }
        catch (Exception e) when (e is BoxRefused or BadHttpRequestException or InvalidDataException or FormatException or ArgumentException)
        {
            http.Response.StatusCode = 400;
            await http.Response.WriteAsJsonAsync(
                new { message = e is BoxRefused or InvalidDataException or ArgumentException ? e.Message : "That request isn't in the right form." }
            );
        }
    }
);

app.MapGet("/box/status", Snapshot);

// Server-sent events: one long answer the page listens to, so the scale display moves as the scale does.
app.MapGet("/box/live", async (HttpContext http, BoxState box, ScaleWatcher scale, CancellationToken ct) =>
{
    http.Response.ContentType = "text/event-stream";
    http.Response.Headers.CacheControl = "no-cache";
    try
    {
        for (var (last, quiet) = ("", 0); !ct.IsCancellationRequested; quiet++)
        {
            // Sent when something changed, and every 10 seconds anyway, so nothing in between decides the line is dead.
            var now = JsonSerializer.Serialize(Snapshot(box, scale), JsonSerializerOptions.Web);
            if (now != last || quiet >= 60)
            {
                await http.Response.WriteAsync($"data: {now}\n\n", ct);
                await http.Response.Body.FlushAsync(ct);
                (last, quiet) = (now, 0);
            }
            await Task.Delay(160, ct);
        }
    }
    catch (OperationCanceledException) { } // the page was closed
});

app.MapPost("/box/scan", (Work w, BoxState box) => box.Record(EventTypes.Scan, w.SampleId, w.Step));
app.MapPost("/box/scale/work", (Work w, ScaleWatcher scale) => scale.WorkingOn(w.SampleId, w.Step));
app.MapPost("/box/scale/clear", (IScaleLink link) => (link as PracticeScale)?.TakeOff()); // a real scale is cleared by hand
app.MapPost("/box/scale/save", (Work w, ScaleWatcher scale) => scale.Save(w.SampleId, w.Step));
app.MapPost("/box/sticker", (Reprint r, BoxState box) => box.Print(r.Seq));

// The made-up hardware. Without "Practice" none of this exists, so nobody can hand the box a reading or a picture, or wipe it.
// A real camera would be read by the box itself, as the scale is. That part isn't written.
if (config.GetValue("Practice", false))
{
    app.MapPost("/box/photo", (Photo p, BoxState box) =>
    {
        var stamp = $"{p.SampleId}  {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {box.BoxId}";
        var picture = p.Image is { Length: > 0 } image
            ? PhotoStamp.Add(Convert.FromBase64String(image[(image.IndexOf(',') + 1)..]), stamp)
            : throw new BoxRefused("The camera sent no picture.");
        return box.Record(EventTypes.Photo, p.SampleId, p.Step, photo: picture);
    });
    app.MapPost("/box/scale/place", (Place p, IScaleLink link, ScaleWatcher scale) =>
    {
        if (link is not PracticeScale practice)
            throw new BoxRefused("A real scale is connected. Put the sample on it.");
        if (p.Decimals is < 0 or > 4 || p.Unit is not ("mg" or "g") || !(Math.Abs(p.Value) <= 1_000_000))
            throw new BoxRefused("No scale shows a weight like that.");
        scale.WorkingOn(p.SampleId, p.Step);
        practice.Put(p.Value, p.Unit, p.Decimals);
    });
    app.MapPost("/box/run", (Run r, BoxState box) => box.RecordAndPrint(EventTypes.Run, r.SampleId, r.Step, Math.Round(r.Value, 1), "%"));
    app.MapPost("/box/printer", (Switch s, BoxState box) =>
    {
        box.PrinterOn = s.On;
    });
    app.MapPost("/box/network", (Switch s, BoxState box) =>
    {
        box.Online = s.On;
    });
    app.MapPost("/box/reload", (BoxState box) => box.Load(forget: true));
}

app.Run();

static object Snapshot(BoxState box, ScaleWatcher scale)
{
    var (line, text) = scale.Reading;
    return new
    {
        boxId = box.BoxId,
        joined = box.Joined,
        online = box.Online,
        connected = box.Connected,
        waiting = box.Waiting,
        lastSeq = box.LastSeq,
        problem = box.Problem,
        printer = box.PrinterOn,
        scale = new
        {
            value = line.Value,
            stable = line.Stable,
            unit = line.Unit,
            text,
            real = scale.IsReal,
        },
    };
}

namespace Countersign.Box
{
    public sealed record Work(string SampleId, string Step);

    public sealed record Place(string SampleId, string Step, double Value, string Unit, int Decimals);

    public sealed record Photo(string SampleId, string Step, string? Image);

    public sealed record Run(string SampleId, string Step, double Value);

    public sealed record Switch(bool On);

    public sealed record Reprint(long Seq);
}

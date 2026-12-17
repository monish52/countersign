// The program that runs inside the bench box. On a real bench it runs on a small computer wired to the
// scale, scanner and camera. Here the sensors are made up, and everything after them is the real thing:
// reading the scale's text, signing, numbering, saving while offline and sending.
using System.Globalization;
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
builder.Services.AddSingleton<Bench>();

// The scale. "SIR" asks it to send its weight again and again. It changes nothing on the scale.
IPortLink scaleLink = config["ScalePort"] is { Length: > 0 } port ? new SerialLink(port, "SIR") : new PracticeScale();
builder.Services.AddSingleton(p => new ScaleWatcher(scaleLink, p.GetRequiredService<BoxState>(), p.GetRequiredService<ILogger<ScaleWatcher>>()));
builder.Services.AddHostedService(p => p.GetRequiredService<ScaleWatcher>());

// The other machines. Supporting a new one means a line here and, if its text is new, a small function in Formats.
PracticePort meter = new(),
    sampler = new(),
    incubator = new();
var results = Path.GetFullPath(Path.Combine(config["DataFolder"] ?? Path.Combine(builder.Environment.ContentRootPath, "..", "..", "data"), "machines"));
CameraMachine plateCamera = new("CAM-01", MachineList.Get("CAM-01").Name),
    displayCamera = new("CM-01", MachineList.Get("CM-01").Name);
AddPort("PH-01", meter, Formats.Acidity);
AddPort("AS-01", sampler, Formats.AirSampler);
AddPort("IN-01", incubator, Formats.Incubator);
AddFolder("HPLC-01", "hplc", EventTypes.Run, "run");
AddFolder("LT-01", "leak-tester", EventTypes.File, "report");
builder.Services.AddSingleton<IMachine>(plateCamera).AddSingleton<IMachine>(displayCamera).AddSingleton(_ => DisplayReader.Load());
builder.Services.AddHostedService<Sender>();
var practiceLab = config.GetValue("Practice", false);
if (practiceLab)
    builder.Services.AddHostedService(p => new PracticeIncubator(incubator, p.GetRequiredService<BoxState>()));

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
app.MapGet("/box/machines", (IEnumerable<IMachine> machines, ScaleWatcher scale) => machines.Select(m => m.View).Prepend(scale.View));

// What the analyst is doing, so the box knows what the next number is for.
app.MapPost("/box/work", (Work w, Bench bench, ScaleWatcher scale) =>
{
    bench.Set(w.SampleId, w.Step, w.Type, w.By);
    // The scale follows the bench like every other machine, also after the box was started again.
    var (sampleId, step) = bench.For(EventTypes.Weight);
    scale.WorkingOn(sampleId, step, recordByItself: step is not null);
});

// Server-sent events: one long answer the page listens to, so the scale display moves as the scale does.
app.MapGet(
    "/box/live",
    async (HttpContext http, string? by, BoxState box, Bench bench, ScaleWatcher scale, IEnumerable<IMachine> machines, CancellationToken ct) =>
    {
        var page = by is { Length: > 0 and <= 40 } ? by : null;
        if (page is not null)
            bench.Arrived(page);
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-cache";
        try
        {
            for (var (last, quiet) = ("", 0); !ct.IsCancellationRequested; quiet++)
            {
                // Sent when something changed, and every 10 seconds anyway, so nothing in between decides the line is dead.
                var now = JsonSerializer.Serialize(Snapshot(box, bench, scale, machines), JsonSerializerOptions.Web);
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
        finally
        {
            if (page is not null)
                _ = bench.Left(page);
        }
    }
);

app.MapPost("/box/scan", (Work w, BoxState box) => box.Record(EventTypes.Scan, w.SampleId, w.Step, unit: w.Place));
app.MapPost("/box/plate-label", (Work w, BoxState box) => box.Record(EventTypes.PlateLabel, w.SampleId, w.Step));
app.MapPost("/box/scale/work", (Work w, ScaleWatcher scale) => scale.WorkingOn(w.SampleId, w.Step, w.ByItself));
app.MapPost("/box/scale/clear", () => (scaleLink as PracticeScale)?.TakeOff()); // a real scale is cleared by hand
app.MapPost("/box/scale/save", (Work w, ScaleWatcher scale) => scale.Save(w.SampleId, w.Step));
app.MapPost("/box/sticker", (Reprint r, BoxState box) => box.Print(r.Seq));

// The made-up hardware. Without "Practice" none of this exists, so nobody can hand the box a reading or a picture, or wipe it.
// A real camera would be read by the box itself, as the scale is. That part isn't written.
if (practiceLab)
{
    app.MapPost("/box/photo", (Photo p, BoxState box) =>
    {
        var e = box.Record(EventTypes.Photo, p.SampleId, p.Step, photo: PhotoStamp.Add(PictureOf(p), Stamp(p.SampleId, box)), machine: "CAM-01");
        plateCamera.Took("A photo of a plate");
        return e;
    });

    // The photo and the number read from it are signed before anyone sees them, so a number nobody likes can't be dropped.
    // If the camera misread it, the person says "don't use this reading", as with any other.
    app.MapPost("/box/display/look", (Photo p, DisplayReader reader, BoxState box) =>
    {
        var picture = PictureOf(p);
        var read = reader.Read(picture);
        BoxEvent? e = null;
        if (read.Value is { } v)
        {
            e = box.Record(EventTypes.Display, p.SampleId, p.Step, v, p.Unit, PhotoStamp.Add(picture, Stamp(p.SampleId, box)), "CM-01");
            displayCamera.Took($"{v.ToString(CultureInfo.InvariantCulture)} {p.Unit}");
        }
        return new
        {
            Event = e,
            read.Value,
            read.Confidence,
        };
    });

    // Each of these makes a practice machine do what a person would do with a real one. The reading then comes back by its own way in.
    app.MapPost("/box/practice/dip", (Amount a, Bench bench) =>
    {
        MustHaveBench(a, bench);
        foreach (var off in new[] { 0.9, 0.5, 0.27, 0.12, 0.05, 0.02 })
            meter.Send($"PH-01,{(a.Value + off).ToString("F2", CultureInfo.InvariantCulture)},pH,25.1 C,MOVING", 260);
        meter.Send($"PH-01,{a.Value.ToString("F2", CultureInfo.InvariantCulture)},pH,25.1 C,STEADY", 300);
    });
    app.MapPost("/box/practice/sample-air", (Amount a, Bench bench) =>
    {
        MustHaveBench(a, bench);
        for (var n = 1; n <= 4; n++)
            sampler.Send($"AS-01,RUNNING,{(a.Value * n / 5).ToString("F0", CultureInfo.InvariantCulture)},L", 350);
        sampler.Send($"AS-01,DONE,{a.Value.ToString("F0", CultureInfo.InvariantCulture)},L", 400);
    });
    app.MapPost("/box/practice/hplc", (Amount a) => WriteResults("hplc", "result", "Strength test", a, "%"));
    app.MapPost("/box/practice/leak-test", (Amount a) => WriteResults("leak-tester", "report", "Glove leak test", a, "Pa"));

    app.MapPost("/box/scale/place", (Place p, ScaleWatcher scale) =>
    {
        if (scaleLink is not PracticeScale practice)
            throw new BoxRefused("A real scale is connected. Put the sample on it.");
        if (p.Decimals is < 0 or > 4 || p.Unit is not ("mg" or "g") || !(Math.Abs(p.Value) <= 1_000_000))
            throw new BoxRefused("No scale shows a weight like that.");
        scale.WorkingOn(p.SampleId, p.Step, p.ByItself);
        practice.Put(p.Value, p.Unit, p.Decimals, afterEmpty: scale.ClearFirst);
    });
    app.MapPost("/box/run", (Run r, BoxState box) => box.RecordAndPrint(EventTypes.Run, r.SampleId, r.Step, Math.Round(r.Value, 1), "%", "HPLC-01"));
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

void AddPort(string id, IPortLink link, Func<string, PortLine?> parse)
{
    builder.Services.AddSingleton<IMachine>(p => new PortMachine(
        id,
        MachineList.Get(id).Name,
        link,
        parse,
        p.GetRequiredService<BoxState>(),
        p.GetRequiredService<Bench>(),
        p.GetRequiredService<ILogger<PortMachine>>()
    ));
    AddAsService(id);
}

void AddFolder(string id, string folder, string type, string step)
{
    builder.Services.AddSingleton<IMachine>(p => new FileMachine(
        id,
        MachineList.Get(id).Name,
        Path.Combine(results, folder),
        type,
        step,
        Formats.Results,
        p.GetRequiredService<BoxState>(),
        p.GetRequiredService<ILogger<FileMachine>>()
    ));
    AddAsService(id);
}

void AddAsService(string id) => builder.Services.AddSingleton<IHostedService>(p => (IHostedService)p.GetServices<IMachine>().First(m => m.View.Id == id));

// Like the machine in a real regulator's letter, this one uses the same file name every time.
void WriteResults(string folder, string name, string title, Amount a, string unit)
{
    Directory.CreateDirectory(Path.Combine(results, folder));
    File.WriteAllText(
        Path.Combine(results, folder, $"{name}.csv"),
        string.Create(
            CultureInfo.InvariantCulture,
            $"Test,{title}\nSample,{a.SampleId}\nTime,{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\nResult,{Math.Round(a.Value, 1)},{unit}\n"
        )
    );
}

// These machines send only a number, so it would be signed for whichever test has the bench.
static void MustHaveBench(Amount a, Bench bench)
{
    if (!bench.IsHeldBy(a.By, a.SampleId))
        throw new BoxRefused("Another test is using the bench. Take it back first.");
}

static byte[] PictureOf(Photo p) =>
    p.Image is { Length: > 0 } image ? Convert.FromBase64String(image[(image.IndexOf(',') + 1)..]) : throw new BoxRefused("The camera sent no picture.");

static string Stamp(string sampleId, BoxState box) => $"{sampleId}  {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {box.BoxId}";

// The hosted demo shows this without a sign-in, so it says which page has the bench, and never which sample.
static object Snapshot(BoxState box, Bench bench, ScaleWatcher scale, IEnumerable<IMachine> machines)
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
        bench = bench.By,
        scale = new
        {
            value = line.Value,
            stable = line.Stable,
            unit = line.Unit,
            text,
            real = scale.IsReal,
            clearFirst = scale.ClearFirst,
        },
        machines = machines.Select(m => m.View),
    };
}

namespace Countersign.Box
{
    /// <param name="SampleId">Empty when the page leaves its test.</param>
    /// <param name="Type">The kind of reading this step waits for.</param>
    /// <param name="Place">The code on the door or the machine, scanned together with the plate.</param>
    /// <param name="By">A random word the page picked for itself, so two open pages can be told apart.</param>
    public sealed record Work(string? SampleId, string? Step, string? Type = null, string? Place = null, bool ByItself = false, string? By = null);

    /// <summary>What a practice machine should give.</summary>
    public sealed record Amount(string SampleId, double Value, string? By = null);

    public sealed record Place(string SampleId, string Step, double Value, string Unit, int Decimals, bool ByItself = false);

    public sealed record Photo(string SampleId, string Step, string? Image, string? Unit = null);

    public sealed record Run(string SampleId, string Step, double Value);

    public sealed record Switch(bool On);

    public sealed record Reprint(long Seq);
}

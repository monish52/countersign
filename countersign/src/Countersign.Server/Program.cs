using Anthropic;
using Countersign.Imaging;
using Countersign.Server;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// In a lab the screen talks straight to the box on the same desk. On a hosted demo the box runs beside the server, out of the
// visitor's reach, so the server passes its messages on.
var boxBesideServer = config["BoxBesideServer"];
var boxUrl = boxBesideServer is null ? config["BoxUrl"] ?? "http://localhost:5201" : "";
var database = config["DATABASE_URL"]
    ?? config["Database"]
    ?? throw new InvalidOperationException("Set DATABASE_URL to a Postgres address. run.ps1 starts one for you.");
var claude = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) ? null : new AnthropicClient();

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = Limits.Body);

var services = builder.Services;
services.AddAuthentication(SessionHandler.Name).AddScheme<AuthenticationSchemeOptions, SessionHandler>(SessionHandler.Name, null);
services
    .AddAuthorizationBuilder()
    .AddPolicy(Policies.Decide, p => p.RequireRole(Roles.Quality, Roles.Admin))
    .AddPolicy(Policies.Manage, p => p.RequireRole(Roles.Admin));
var addressHeader = config["ClientAddressHeader"]; // Render: CF-Connecting-IP. Not set when there is no proxy in front.
services.AddLimits(addressHeader);
services.AddSignalR();
services.AddHttpClient("box", h =>
{
    h.BaseAddress = new(boxBesideServer ?? boxUrl);
    h.Timeout = TimeSpan.FromSeconds(3);
});
services.AddHttpForwarder();
services.AddSingleton(_ => new Db(database));
services
    .AddSingleton<Auth>()
    .AddSingleton<Live>()
    .AddSingleton<Lab>()
    .AddSingleton<Readings>()
    .AddSingleton<Intake>()
    .AddSingleton<Seeder>()
    .AddSingleton<Report>();
services.AddSingleton(_ => new OfflineReader(new HandwritingReader(GlyphNet.Load())));
services.AddSingleton(p => new ReaderChoice(
    p.GetRequiredService<OfflineReader>(),
    claude is null ? null : new ClaudeReader(claude),
    p.GetRequiredService<ILogger<ReaderChoice>>()
));
services.AddSingleton(p => new NoteWriter(claude, p.GetRequiredService<ILogger<NoteWriter>>()));

var app = builder.Build();
var practice = app.Configuration.GetValue("Practice", false); // known PINs and a reset button, so it has to be asked for
if (practice)
    app.Logger.LogWarning("Practice mode is on: everybody's PIN is {Pin}, and anyone can reset the lab. Never use it with real records.", Seeder.PracticePin);
var db = app.Services.GetRequiredService<Db>();
db.WaitUntilReady(app.Logger);
db.Migrate();
if (practice)
{
    var seeder = app.Services.GetRequiredService<Seeder>();
    seeder.RestoreBoxKey();
    if (IsEmpty(db))
    {
        seeder.Run();
        app.Services.GetRequiredService<Live>().Fresh();
    }
}

if (addressHeader is not null)
    app.UseForwardedHeaders();

// Expected problems become a plain message. Anything else is logged in full, and the caller learns nothing about the inside.
app.UseExceptionHandler(
    new ExceptionHandlerOptions
    {
        SuppressDiagnosticsCallback = x => x.Exception is Expected or InvalidDataException or BadHttpRequestException,
        ExceptionHandler = async http =>
        {
            var e = http.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
            (http.Response.StatusCode, var message) = e switch
            {
                Expected x => (x.Status, x.Message),
                InvalidDataException x => (400, x.Message),
                BadHttpRequestException x => (x.StatusCode, "That request isn't in the right form."),
                PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable } => (503, "The server is busy. Try again in a moment."),
                _ => (500, "Something went wrong on the server. Try again."),
            };
            await http.Response.WriteAsJsonAsync(new { message });
        },
    }
);
app.Use(
    (http, next) =>
    {
        var h = http.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h.StrictTransportSecurity = "max-age=31536000"; // browsers ignore it on plain http
        // The page may talk to itself and to the bench box on this desk, and to nothing else.
        h.ContentSecurityPolicy =
            $"default-src 'self'; connect-src 'self' {boxUrl}; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";
        return next(http);
    }
);
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapOpenEndpoints(practice);
var api = app.MapGroup("/api").RequireAuthorization();
api.MapSamples();
api.MapFindings();
api.MapBoxes();
api.MapRecords(boxUrl);
if (practice)
    api.MapPractice();
app.MapHub<LiveHub>("/live");
if (boxBesideServer is not null)
{
    // On a bench, only someone standing there can use the box. Here the internet could, so it takes a signed-in person.
    // The scale's display is open: it names no sample, and a browser can't send a sign-in with a live stream.
    app.MapForwarder("/box/live", boxBesideServer);
    app.MapForwarder("/box/{**rest}", boxBesideServer).RequireAuthorization().WithMetadata(Limits.Pictures);
    app.Map("/box/reload", () => Results.Json(new { message = "No such address." }, statusCode: 404)); // only a lab reset may do this
}

app.MapFallback("/api/{**rest}", () => Results.Json(new { message = "No such address." }, statusCode: 404));
app.MapFallbackToFile("index.html");
app.Run();

static bool IsEmpty(Db db)
{
    using var c = db.Open();
    return c.ExecuteScalar<int>("SELECT COUNT(*) FROM users") == 0;
}

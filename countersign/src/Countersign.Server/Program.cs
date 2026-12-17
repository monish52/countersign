using System.Threading.RateLimiting;
using Anthropic;
using Countersign.Imaging;
using Countersign.Server;
using Dapper;
using Microsoft.AspNetCore.Authentication;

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

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 25 * 1024 * 1024);

var services = builder.Services;
services.AddAuthentication(SessionHandler.Name).AddScheme<AuthenticationSchemeOptions, SessionHandler>(SessionHandler.Name, null);
services
    .AddAuthorizationBuilder()
    .AddPolicy(Policies.Decide, p => p.RequireRole(Roles.Quality, Roles.Admin))
    .AddPolicy(Policies.Manage, p => p.RequireRole(Roles.Admin));
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy(Policies.JoinLimit, http =>
        RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress, _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) })
    );
});
services.AddSignalR();
services.AddHttpClient("box", h =>
{
    h.BaseAddress = new(boxBesideServer ?? boxUrl);
    h.Timeout = TimeSpan.FromSeconds(3);
});
services.AddHttpForwarder();
services.AddSingleton(_ => new Db(database));
services.AddSingleton<Auth>().AddSingleton<Live>().AddSingleton<Lab>().AddSingleton<Intake>().AddSingleton<Seeder>().AddSingleton<Report>();
services.AddSingleton(_ => new OfflineReader(new HandwritingReader(GlyphNet.Load())));
services.AddSingleton(p => new ReaderChoice(
    p.GetRequiredService<OfflineReader>(),
    claude is null ? null : new ClaudeReader(claude),
    p.GetRequiredService<ILogger<ReaderChoice>>()
));
services.AddSingleton(p => new NoteWriter(claude, p.GetRequiredService<ILogger<NoteWriter>>()));

var app = builder.Build();
var practice = app.Configuration.GetValue("Practice", true);
var db = app.Services.GetRequiredService<Db>();
db.WaitUntilReady(app.Logger);
db.Migrate();
if (practice)
{
    var seeder = app.Services.GetRequiredService<Seeder>();
    seeder.RestoreBoxKey();
    if (IsEmpty(db))
        seeder.Run();
}

// Expected problems become a plain message. Anything else is logged in full, and the caller learns nothing about the inside.
app.UseExceptionHandler(o =>
    o.Run(async http =>
    {
        var e = http.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        (http.Response.StatusCode, var message) = e switch
        {
            Expected x => (x.Status, x.Message),
            InvalidDataException x => (400, x.Message),
            BadHttpRequestException x => (x.StatusCode, "That request isn't in the right form."),
            _ => (500, "Something went wrong on the server. Try again."),
        };
        await http.Response.WriteAsJsonAsync(new { message });
    })
);
app.Use(
    (http, next) =>
    {
        var h = http.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        // The page may talk to itself and to the bench box on this desk, and to nothing else.
        h.ContentSecurityPolicy =
            $"default-src 'self'; connect-src 'self' ws: wss: {boxUrl}; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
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
    app.MapForwarder("/box/{**rest}", boxBesideServer);

app.MapFallback("/api/{**rest}", () => Results.Json(new { message = "No such address." }, statusCode: 404));
app.MapFallbackToFile("index.html");
app.Run();

static bool IsEmpty(Db db)
{
    using var c = db.Open();
    return c.ExecuteScalar<int>("SELECT COUNT(*) FROM users") == 0;
}

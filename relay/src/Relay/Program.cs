using System.Text.RegularExpressions;
using Anthropic;
using Relay;

var builder = WebApplication.CreateBuilder(args);
var claude = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) ? null : new AnthropicClient();
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 64 * 1024); // the longest real request is a few hundred letters
builder.Services.AddSignalR();
builder.Services.AddSingleton<Store>().AddSingleton<Engine>().AddSingleton<Comparer>();
builder.Services.AddHostedService(p => p.GetRequiredService<Engine>());
builder.Services.AddSingleton(p => new OrderReader(claude, p.GetRequiredService<Store>(), p.GetRequiredService<ILogger<OrderReader>>()));

var app = builder.Build();

// Expected problems become a plain message. Anything else is logged, and the caller learns nothing about the inside.
app.UseExceptionHandler(o =>
    o.Run(async http =>
    {
        var e = http.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        (http.Response.StatusCode, var message) = e switch
        {
            LabError x => (400, x.Message),
            BadHttpRequestException x => (x.StatusCode, "That request isn't in the right form."),
            _ => (500, "Something went wrong on the server. Try again."),
        };
        await http.Response.WriteAsJsonAsync(new { message });
    })
);
app.Use(
    (http, next) =>
    {
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers.XFrameOptions = "DENY";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        http.Response.Headers.StrictTransportSecurity = "max-age=31536000"; // browsers ignore it on plain http
        http.Response.Headers.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' blob: data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";
        // There is no sign-in here, so at least another website can't press these buttons through a visitor's browser.
        if (http.Request.Method != "GET" && http.Request.Headers["Sec-Fetch-Site"] == "cross-site")
        {
            http.Response.StatusCode = 403;
            return http.Response.WriteAsJsonAsync(new { message = "That came from another website." });
        }
        return next(http);
    }
);
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHub<LabHub>("/live");
app.MapGet("/api/lab", (Engine e) => e.View());
app.MapPost("/api/clock", (ClockChange r, Engine e) => e.Clock(r.Running, r.Speed));
app.MapPost("/api/planner", (ModeChange r, Engine e) => e.Mode(ModeOf(r.Mode)));
app.MapPost("/api/orders", (NewOrder r, Engine e) => new { id = e.NewOrder(r.RecipeId ?? "", r.Count, r.Batch ?? "", r.Urgent, r.DueIn) });
app.MapPost("/api/orders/read", ReadOrder);
app.MapPost("/api/stations/{id}/break", (string id, Engine e) => e.Break(id));
app.MapPost("/api/asks/{id:int}", (int id, AnswerText r, Engine e) => e.Answer(id, r.Answer ?? ""));
app.MapPost("/api/reset", (Engine e) => e.Reset());

app.MapGet("/api/recipes", (Store store) => store.Recipes());
app.MapPost("/api/recipes", AddRecipe);

app.MapGet("/api/records", (Store store, string? q) => store.Records(q));
app.MapPost("/api/records/verify", Verify);
if (app.Configuration.GetValue("Practice", false)) // the pretend database attack
    app.MapPost("/api/records/{seq:long}/tamper", (long seq, NewValue r, Store store) =>
        store.Tamper(seq, double.IsFinite(r.Value) ? r.Value : throw new LabError("Type a number."))
    );

app.MapPost("/api/compare", (Assume r, Comparer c) => c.Start(40, r.Sane()));
app.MapGet("/api/compare", (Comparer c) => c.State);

app.MapFallback("/api/{**rest}", () => Results.Json(new { message = "No such address." }, statusCode: 404));
app.MapFallbackToFile("index.html");
app.Run();

static PlanMode ModeOf(string? name) =>
    name switch
    {
        "ahead" => PlanMode.Ahead,
        "urgent" => PlanMode.Urgent,
        "queue" => PlanMode.Queue,
        _ => throw new LabError("Unknown planner."),
    };

static Task<OrderDraft> ReadOrder(OrderText r, OrderReader reader, CancellationToken ct)
{
    if (string.IsNullOrWhiteSpace(r.Text))
        throw new LabError("Type an order first.");
    if (r.Text.Length > 500)
        throw new LabError("Keep the order under 500 letters.");
    return reader.Read(r.Text, r.Now, ct);
}

static object AddRecipe(NewRecipe r, Store store)
{
    var kinds = World.NewLab().Stations.Select(x => x.Kind).ToHashSet();
    if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Length > 60)
        throw new LabError("Give the test a name, in 60 letters or fewer.");
    if (r.Steps is not { Length: >= 1 and <= 8 })
        throw new LabError("A test needs 1 to 8 steps.");
    var steps = r.Steps.OfType<RecipeStep>().ToArray();
    if (steps.Length < r.Steps.Length || steps.Any(x => !kinds.Contains(x.Kind) || x.Minutes is not (>= 1 and <= 600)))
        throw new LabError("Each step needs a station and 1 to 600 minutes.");
    if (steps.Zip(steps.Skip(1)).Any(p => p.First.Kind == p.Second.Kind))
        throw new LabError("Two steps in a row use the same kind of station. Make them one longer step.");
    var id = Regex.Replace(r.Name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
    if (id.Length == 0)
        throw new LabError("The name needs at least one letter.");
    if (store.Recipes().Count >= 50)
        throw new LabError("The lab already has 50 tests. Start the day again to clear them.");
    if (!store.AddRecipe(new(id, r.Name.Trim(), steps)))
        throw new LabError("There is already a test with that name. Choose another.");
    return new { id };
}

static object Verify(Engine engine)
{
    var (count, problems) = engine.Verify();
    return new
    {
        count,
        problems = problems
            .Select(p => new
            {
                kind = p.Kind.ToString().ToLowerInvariant(),
                p.Seq,
                p.SampleId,
                p.Detail,
            })
            .ToList(),
    };
}

using Coldpass;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 64 * 1024); // the longest real request is a few hundred letters
builder.Services.AddSignalR();
builder.Services.AddSingleton<Store>().AddSingleton<Engine>().AddSingleton<Comparer>();
builder.Services.AddHostedService(p => p.GetRequiredService<Engine>());

var app = builder.Build();

// Expected problems become a plain message. Anything else is logged, and the caller learns nothing about the inside.
app.UseExceptionHandler(o =>
    o.Run(async http =>
    {
        var e = http.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        (http.Response.StatusCode, var message) = e switch
        {
            NotFound x => (404, x.Message),
            NetworkError x => (400, x.Message),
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

app.MapHub<NetworkHub>("/live");
app.MapGet("/api/network", (Engine e) => e.View());
app.MapGet("/api/stock", (Engine e) => e.Stock());
app.MapGet("/api/bags/{id:int}", (int id, Engine e) => e.Bag(id));
app.MapPost("/api/bags/{id:int}/decide", (int id, Decision r, Engine e) =>
{
    if (r.Alike)
        e.DecideAlike(id, r.Release);
    else
        e.Decide(id, r.Release);
});
app.MapPost("/api/plans/{id:int}/approve", (int id, Engine e) => e.Approve(id));
app.MapPost("/api/plans/{id:int}/decline", (int id, Engine e) => e.Decline(id));
app.MapPost("/api/plans/approve-all", (Which r, Engine e) => new { sent = e.ApproveAll(r.Why ?? "") });
app.MapPost("/api/ward/return", (WardReturn r, Engine e) => new { code = e.SendBack(r.InBox) });
app.MapPost("/api/emergency", (NewEmergency r, Engine e) => e.StartEmergency(r.Site ?? "", Array.IndexOf(Blood.Groups, r.Group), r.Units));
app.MapPost("/api/clock", (ClockChange r, Engine e) => e.Clock(r.Running, r.Speed));
app.MapPost("/api/reset", (Engine e) => e.Reset());
app.MapPost("/api/records/verify", (Engine e) => e.Verify());
app.MapPost("/api/colds/{id}/answer", (string id, Engine e) => e.Answer(id));

if (app.Configuration.GetValue("Practice", false)) // the made-up faults, and the pretend database attack
{
    app.MapPost("/api/colds/{id}/open", (string id, Engine e) => e.Open(id));
    app.MapPost("/api/colds/{id}/break", (string id, Engine e) => e.Break(id));
    app.MapPost("/api/colds/{id}/unplug", (string id, Engine e) => e.Unplug(id));
    app.MapPost("/api/records/tamper", (TamperWith r, Engine e) =>
        e.Tamper(r.Device ?? "", r.Seq, double.IsFinite(r.Value) ? r.Value : throw new NetworkError("Type a number."))
    );
}

app.MapPost("/api/compare", (Guess r, Comparer c) => c.Start(16, r.Sane()));
app.MapGet("/api/compare", (Comparer c) => c.State);

app.MapFallback("/api/{**rest}", () => Results.Json(new { message = "No such address." }, statusCode: 404));
app.MapFallbackToFile("index.html");
app.Run();

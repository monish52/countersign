using Countersign.Core;
using Dapper;

namespace Countersign.Server;

/// <summary>What works without a signed-in person: signing in, and the boxes, whose records carry their own signatures.</summary>
public static class OpenEndpoints
{
    public static void MapOpenEndpoints(this WebApplication app, bool practice)
    {
        app.MapGet("/health", (Db db) =>
        {
            using var c = db.Open();
            return new { ok = c.ExecuteScalar<int>("SELECT 1") == 1 };
        });

        app.MapGet("/api/people", (Db db, Live live) =>
        {
            using var c = db.Open();
            return new
            {
                practice,
                fresh = practice && live.IsFresh(), // a new guided tour sets a used practice lab up again first
                timeZone = Clock.ZoneName,
                people = c.Query<UserRow>("SELECT id, name, role, title FROM users ORDER BY position")
                    .Select(u => new Person(u.Id, u.Name, u.Role, u.Title))
                    .ToList(),
            };
        });

        app.MapPost("/api/sign-in", (SignIn r, Auth auth) =>
                auth.SignIn(r.UserId ?? "", r.Pin ?? "") is { } token
                    ? Results.Ok(new { token })
                    : Results.Json(new { message = "That PIN is not right." }, statusCode: 401)
            )
            .RequireRateLimiting(Policies.SignInLimit);

        app.MapPost("/api/boxes/deliver", (Delivery d, Intake intake) => intake.Receive(d)).WithMetadata(Limits.Pictures);

        app.MapGet("/api/boxes/{id}/head", (string id, Db db) =>
        {
            using var c = db.Open();
            var b = Store.Box(c, id);
            return new
            {
                b.LastSeq,
                b.LastHash,
                b.Status,
                lastHeat = c.ExecuteScalar<long?>("SELECT MAX(at) FROM events WHERE boxId = @id AND type = 'temperature'", new { id }),
            };
        });

        app.MapPost("/api/boxes/enrol", Join).RequireRateLimiting(Policies.JoinLimit);
    }

    static async Task Join(Enrol r, Db db, Live live)
    {
        db.Write(c =>
        {
            // A box that lost the answer sends the same key again. That is the same join, not a second one.
            if (r.PublicKey is not null && c.ExecuteScalar<int>("SELECT COUNT(*) FROM boxes WHERE id = @BoxId AND publicKey = @PublicKey", r) > 0)
                return;
            var b = c.QueryFirstOrDefault<BoxRow>("SELECT * FROM boxes WHERE id = @BoxId AND enrolCode = @Code", r)
                ?? throw new RuleBroken("That joining code is wrong or already used.");
            using var _ = Keys.Public(r.PublicKey ?? "");
            c.Execute(
                "UPDATE boxes SET publicKey = @PublicKey, enrolCode = NULL, status = 'active', lastSeen = @now WHERE id = @BoxId",
                new
                {
                    r.PublicKey,
                    r.BoxId,
                    now = Clock.Now(),
                }
            );
            Audit.Add(c, b.Name, "Box joined", b.Id, $"Public key on file: {EventChain.Sha(Convert.FromBase64String(r.PublicKey!))[..12]}.");
        });
        await live.Changed("box", r.BoxId);
    }
}

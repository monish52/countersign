using System.Security.Claims;
using System.Security.Cryptography;
using Countersign.Core;
using Dapper;

namespace Countersign.Server;

public static class BoxEndpoints
{
    public static void MapBoxes(this RouteGroupBuilder api)
    {
        api.MapGet("/boxes", List);
        api.MapPost("/boxes", Add).RequireAuthorization(Policies.Manage);
        api.MapPost("/boxes/{id}/switch", Switch).RequireAuthorization(Policies.Manage);
        api.MapPost("/boxes/{id}/verify", Verify);
    }

    static object List(ClaimsPrincipal me, Db db)
    {
        var admin = me.IsInRole(Roles.Admin);
        using var c = db.Open();
        var machines = Report.Machines(c).ToLookup(m => m.BoxId);
        return c.Query<BoxRow>("SELECT * FROM boxes ORDER BY id")
            .ToList()
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.Place,
                b.Status,
                b.LastSeq,
                b.LastSeen,
                enrolCode = admin ? b.EnrolCode : null, // whoever holds it can register a key of their own
                fingerprint = b.PublicKey is null ? null : EventChain.Sha(Convert.FromBase64String(b.PublicKey))[..16],
                machines = machines[b.Id].ToList(),
                recent = Views.Events(
                    c,
                    c.Query<BoxEvent>("SELECT * FROM events WHERE boxId = @Id AND type <> 'temperature' ORDER BY seq DESC LIMIT 8", new { b.Id }).ToList()
                ),
            })
            .ToList();
    }

    static async Task<object> Add(NewBox r, ClaimsPrincipal me, Db db, Live live)
    {
        if (string.IsNullOrWhiteSpace(r.Name))
            throw new RuleBroken("Give the box a name.");
        if (r.Name.Length > 60 || r.Place?.Length > 60)
            throw new RuleBroken("Keep the name and the place under 60 letters.");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        var id = db.Write(c =>
        {
            var id = $"BOX-{c.ExecuteScalar<int>("SELECT COUNT(*) FROM boxes") + 1:00}";
            c.Execute(
                "INSERT INTO boxes (id, name, place, enrolCode, status) VALUES (@id, @name, @place, @code, 'invited')",
                new
                {
                    id,
                    name = r.Name.Trim(),
                    place = r.Place?.Trim() ?? "",
                    code,
                }
            );
            Audit.Add(c, me.Me().Name, "Box added", id, $"{r.Name.Trim()} can join once with a code.");
            return id;
        });
        await live.Changed("box", id);
        return new { id, code };
    }

    static async Task Switch(string id, SwitchBox r, ClaimsPrincipal me, Db db, Live live)
    {
        db.Write(c =>
        {
            if (c.Execute("UPDATE boxes SET status = @status WHERE id = @id AND publicKey IS NOT NULL", new { id, status = r.On ? "active" : "off" }) == 0)
                throw new RuleBroken("This box has not joined yet.");
            Audit.Add(
                c,
                me.Me().Name,
                r.On ? "Box switched on" : "Box switched off",
                id,
                r.On ? "Its records are accepted again." : "New records from it are refused."
            );
        });
        await live.Changed("box", id);
    }

    static object Verify(string id, ClaimsPrincipal me, Db db) =>
        db.Write(c =>
        {
            var (count, problems) = Comparison.BoxProblems(c, id);
            foreach (var sampleId in problems.Select(p => p.SampleId).OfType<string>().Distinct())
                Comparison.Run(c, sampleId, Clock.Now());
            var outcome =
                problems.Count == 0 ? $"All {count} signatures fit." : $"{problems.Count} {(problems.Count == 1 ? "problem" : "problems")} in {count} records.";
            Audit.Add(c, me.Me().Name, "Box records checked", id, outcome);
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
        });
}

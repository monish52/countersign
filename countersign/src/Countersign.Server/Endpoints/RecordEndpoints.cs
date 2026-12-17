using System.Security.Claims;
using Countersign.Core;
using Dapper;

namespace Countersign.Server;

/// <summary>The signed-in person, the overview, the site report and the audit trail.</summary>
public static class RecordEndpoints
{
    public static void MapRecords(this RouteGroupBuilder api, string boxUrl)
    {
        api.MapGet("/me", (ClaimsPrincipal me) => me.Me());
        api.MapPost("/sign-out", (HttpRequest request, Auth auth) => auth.SignOut(SessionHandler.TokenOf(request)!));
        api.MapGet("/setup", (ReaderChoice r) =>
            new
            {
                claude = r.ClaudeReady,
                boxUrl,
                reasons = Reasons.All,
                methods = Methods.All.Select(Views.Method),
            }
        );
        api.MapGet("/overview", (Report r) => r.Overview());
        api.MapGet("/report", (Report r, int? days) => r.Period(Math.Clamp(days ?? 30, 1, 365)));
        api.MapGet("/audit", Trail);
        api.MapPost("/audit/verify", VerifyTrail);
    }

    static List<AuditRow> Trail(Db db, string? q)
    {
        using var c = db.Open();
        return
        [
            .. c.Query<AuditRow>(
                "SELECT * FROM audit WHERE @q::text IS NULL OR subject ILIKE @q OR actor ILIKE @q OR action ILIKE @q ORDER BY seq DESC LIMIT 400",
                new { q = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%" }
            ),
        ];
    }

    static object VerifyTrail(Db db)
    {
        using var c = db.Open();
        var (ok, count, brokenAt) = Audit.Verify(c);
        return new
        {
            ok,
            count,
            brokenAt,
        };
    }
}

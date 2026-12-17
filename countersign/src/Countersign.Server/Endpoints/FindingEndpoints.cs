using System.Security.Claims;
using Countersign.Core;
using Dapper;

namespace Countersign.Server;

public static class FindingEndpoints
{
    public static void MapFindings(this RouteGroupBuilder api)
    {
        api.MapGet("/findings", List);
        api.MapPost("/findings/{id:long}/decide", (long id, Decision r, ClaimsPrincipal me, Lab lab, Auth auth) =>
            {
                auth.MustFit(me.Me(), r.Pin);
                return lab.DecideFinding(id, r.Yes, r.Note, me.Me());
            })
            .RequireAuthorization(Policies.Decide);
        api.MapPost("/findings/{id:long}/draft", Draft);
    }

    static List<FindingLine> List(Db db, string? status)
    {
        using var c = db.Open();
        return
        [
            .. c.Query<FindingLine>(
                """
                SELECT f.*, s.product, s.batch, s.methodId, u.name AS analyst
                FROM findings f JOIN samples s ON s.id = f.sampleId JOIN users u ON u.id = s.analystId
                WHERE f.status <> 'withdrawn' AND (@status::text IS NULL OR f.status = @status)
                ORDER BY CASE f.severity WHEN 'critical' THEN 0 WHEN 'major' THEN 1 ELSE 2 END, f.raisedAt DESC, f.id
                """,
                new { status }
            ),
        ];
    }

    static Task<DraftNote> Draft(long id, Db db, NoteWriter writer, CancellationToken ct)
    {
        FindingRow finding;
        SampleRow sample;
        string analyst;
        using (var c = db.Open()) // closed before the call to Claude, which can take many seconds
        {
            finding = Store.Finding(c, id);
            sample = Store.Sample(c, finding.SampleId);
            analyst = Store.NameOf(c, sample.AnalystId);
        }
        return writer.Draft(finding, sample, Methods.Get(sample.MethodId), analyst, ct);
    }
}

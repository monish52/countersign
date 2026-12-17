using System.Security.Claims;
using Countersign.Core;
using Countersign.Imaging;
using Dapper;

namespace Countersign.Server;

public static class SampleEndpoints
{
    sealed class Blob
    {
        public byte[] Bytes { get; set; } = [];
        public string Mime { get; set; } = "";
    }

    public static void MapSamples(this RouteGroupBuilder api)
    {
        api.MapGet("/samples", List);
        api.MapGet("/samples/{id}", One);
        api.MapPost("/samples", async (NewSample r, ClaimsPrincipal me, Lab lab) => new { id = await lab.AddSample(r, me.Me()) });
        api.MapPost("/samples/{id}/sheet", AddSheet).WithMetadata(Limits.Pictures);
        api.MapPut("/samples/{id}/entries/{key}", (string id, string key, EntryFix r, ClaimsPrincipal me, Lab lab) =>
            lab.ConfirmEntry(id, key, r.Value, me.Me())
        );
        api.MapPost("/samples/{id}/decide", (string id, Decision r, ClaimsPrincipal me, Lab lab, Auth auth) =>
            {
                auth.MustFit(me.Me(), r.Pin);
                return lab.DecideSample(id, r.Yes, r.Note, r.SheetId, r.Seen, me.Me());
            })
            .RequireAuthorization(Policies.Decide);

        api.MapPut(
            "/samples/{id}/readings/{boxId}/{seq:long}/not-used",
            (string id, string boxId, long seq, NotUsedBecause r, ClaimsPrincipal me, Readings readings) => readings.DoNotUse(id, boxId, seq, r.Reason, me.Me())
        );
        api.MapDelete("/samples/{id}/readings/{boxId}/{seq:long}/not-used", (string id, string boxId, long seq, ClaimsPrincipal me, Readings readings) =>
            readings.UseAgain(id, boxId, seq, me.Me())
        );
        api.MapPut("/samples/{id}/typed/{step}", (string id, string step, Number r, ClaimsPrincipal me, Readings readings) =>
            readings.TypeIn(id, step, r.Value, me.Me())
        );
        api.MapPost("/samples/{id}/finish", (string id, Finished r, ClaimsPrincipal me, Readings readings) => readings.Finish(id, r.Code, r.Seen, me.Me()));
        api.MapPut("/samples/{id}/paper", (string id, SwitchBox r, ClaimsPrincipal me, Readings readings) => readings.KeepOnPaper(id, r.On, me.Me()));

        api.MapPost("/samples/{id}/draw-sheet", (string id, DrawSheet r, Db db) => Draw(db, id, r));
        api.MapGet("/samples/{id}/blank-sheet", (string id, Db db) => Draw(db, id, new(null, 1, null, null)));
        api.MapGet("/sheets/{id:long}/image", (long id, Db db) => Show(db, "SELECT image AS bytes, mime FROM sheets WHERE id = @id", id));
        api.MapGet("/photos/{sha}", (string sha, Db db) =>
            Show(db, "SELECT bytes, CASE WHEN kind IN ('file', 'run') THEN 'text/plain' ELSE 'image/jpeg' END AS mime FROM photos WHERE sha = @id", sha)
        );
        api.MapGet("/stickers/draw", DrawSticker);
    }

    static List<SampleLine> List(Db db)
    {
        using var c = db.Open();
        return
        [
            .. c.Query<SampleLine>(
                """
                SELECT s.*, u.name AS analyst,
                       (SELECT COUNT(*) FROM findings f WHERE f.sampleId = s.id AND f.status = 'open') AS openCount,
                       (SELECT COUNT(*) FROM findings f WHERE f.sampleId = s.id AND f.status = 'confirmed') AS confirmedCount,
                       (SELECT COUNT(*) FROM events e WHERE e.sampleId = s.id) AS eventCount
                FROM samples s JOIN users u ON u.id = s.analystId ORDER BY s.createdAt DESC
                """
            ),
        ];
    }

    static object One(string id, Db db)
    {
        using var c = db.Open();
        var sample = Store.Sample(c, id);
        var sheet = Store.LatestSheet(c, id);
        return new
        {
            sample,
            analyst = Store.NameOf(c, sample.AnalystId),
            method = Views.Method(Methods.Get(sample.MethodId)),
            direct = sample.OnPaper ? null : Views.Direct(c, sample),
            sheet,
            earlierSheets = c.Query<SheetRow>(
                    "SELECT id, uploadedBy, uploadedAt FROM sheets WHERE sampleId = @id AND id <> @latest ORDER BY id DESC",
                    new { id, latest = sheet?.Id }
                )
                .Select(s => new
                {
                    s.Id,
                    s.UploadedBy,
                    s.UploadedAt,
                })
                .ToList(),
            entries = sheet is null ? [] : Store.Entries(c, sheet.Id).Select(Views.Entry).ToList(),
            stickers = sheet is null
                ? []
                : Comparison
                    .StickersOn(c, sheet.Id)
                    .Select(s => new
                    {
                        s.Field,
                        s.Code?.BoxId,
                        s.Code?.Seq,
                        s.Code?.Print,
                    })
                    .ToList(),
            events = Views.Events(c, Store.EventsOf(c, id)),
            findings = c.Query<FindingRow>(
                    "SELECT * FROM findings WHERE sampleId = @id AND status <> 'withdrawn' ORDER BY CASE severity WHEN 'critical' THEN 0 WHEN 'major' THEN 1 ELSE 2 END, id",
                    new { id }
                )
                .ToList(),
            history = c.Query<AuditRow>("SELECT * FROM audit WHERE subject = @id ORDER BY seq", new { id }).ToList(),
        };
    }

    static async Task<object> AddSheet(string id, string? reader, HttpRequest request, ClaimsPrincipal me, Lab lab, CancellationToken ct)
    {
        if (!request.HasFormContentType || (await request.ReadFormAsync(ct)).Files.FirstOrDefault() is not { Length: > 0 } file)
            throw new RuleBroken("Choose a picture of the sheet.");
        using var copy = new MemoryStream();
        await file.CopyToAsync(copy, ct);
        return new { sheetId = await lab.AddSheet(id, copy.ToArray(), me.Me(), reader, ct) };
    }

    static IResult Draw(Db db, string id, DrawSheet r)
    {
        using var c = db.Open();
        var x = Store.Sample(c, id);
        foreach (var s in (r.Stickers ?? []).Values)
            MustBeSticker(s?.Code);
        foreach (var s in (r.Stickers ?? []).Values)
            MustBeShort(s.Code, s.Reading, s.When, s.Sample, s.SignedBy);
        MustBeShort([.. (r.Values ?? []).Values]);
        return Results.File(SheetRenderer.Draw(Methods.Get(x.MethodId), x.Batch, x.Product, r.Values, r.Seed, r.Smudge, r.Stickers), "image/png");
    }

    static IResult DrawSticker(string code, string reading, string when, string sample, long no, int print)
    {
        MustBeSticker(code);
        MustBeShort(code, reading, when, sample);
        return Results.File(StickerArt.Draw(new(code, reading, when, sample, no, print)), "image/png");
    }

    static void MustBeSticker(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new RuleBroken("A sticker needs a code.");
    }

    static void MustBeShort(params string?[] texts)
    {
        if (texts.Any(t => t?.Length > 200))
            throw new RuleBroken("That is too long to draw.");
    }

    static IResult Show(Db db, string sql, object id)
    {
        using var c = db.Open();
        var x = c.QueryFirstOrDefault<Blob>(sql, new { id }) ?? throw new NotHere("No such picture.");
        return Results.File(x.Bytes, x.Mime);
    }
}

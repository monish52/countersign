using System.Globalization;
using Countersign.Core;
using Countersign.Imaging;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>
/// Gathers a sample's paper and device records, runs the rules, and updates its stored problems.
/// Runs after every new sheet, correction, decision or late device record.
/// </summary>
public static class Comparison
{
    public static void Run(NpgsqlConnection c, string sampleId, long at)
    {
        var sample = Store.Sample(c, sampleId);
        if (sample.SignedOff)
            return;
        if (!sample.OnPaper)
        {
            RunDirect(c, sample, at);
            return;
        }
        var method = Methods.Get(sample.MethodId);
        var events = Store.EventsOf(c, sampleId);
        var sheet = Store.LatestSheet(c, sampleId);
        var stickers = sheet is null ? [] : StickersOn(c, sheet.Id);
        if (sheet is not null)
            FillFromStickers(c, sheet.Id, method, stickers);
        var entries = sheet is null ? [] : Store.Entries(c, sheet.Id);
        var waiting = entries.Any(e => e.NeedsPerson);

        // A record that fails its signature is not evidence. While one exists, nothing is compared and nothing is withdrawn.
        var found = ChangedRecords(c, events);
        var compare = found.Count == 0 && sheet is not null && !waiting;
        if (compare)
        {
            var written = entries.Select(e => new SheetEntry(e.Key, e.Value)).ToList();
            found.AddRange(Checker.Check(new(sample.Id, method, written, Store.Counted(c, events), Clock.Local, EarlierResults(c, sample, method), stickers)));
        }
        found.AddRange(ReplacedSheets(c, sampleId));
        if (sheet is not null)
            found.AddRange(AbandonedTests(c, sample));

        var seen = events.Select(RecordRef.Of).Select(r => r.ToString()).ToHashSet();
        // Deleting the record behind a problem must not make the problem go away.
        Save(c, sampleId, found, at, mayWithdraw: f => compare && f.Seqs.Split(',', StringSplitOptions.RemoveEmptyEntries).All(seen.Contains));

        var open = c.ExecuteScalar<int>("SELECT COUNT(*) FROM findings WHERE sampleId = @sampleId AND status = 'open'", new { sampleId });
        var status =
            open > 0 ? "review"
            : sheet is null ? (events.Count > 0 ? "testing" : "waiting")
            : waiting ? "confirm"
            : "ready";
        c.Execute("UPDATE samples SET status = @status WHERE id = @sampleId", new { status, sampleId });
    }

    /// <summary>
    /// A test with no sheet. Nothing is raised while the analyst is still working, because a repeat may still get its reason.
    /// Once the test is signed, everything left unexplained goes to the quality officer.
    /// </summary>
    static void RunDirect(NpgsqlConnection c, SampleRow sample, long at)
    {
        var events = Store.EventsOf(c, sample.Id);
        var found = ChangedRecords(c, events);
        var compare = found.Count == 0 && sample.FinishedAt is not null;
        var check = Readings.Check(c, sample);
        if (compare)
            found.AddRange(check.Findings);
        if (sample.FinishedAt is not null)
            found.AddRange(AbandonedTests(c, sample));
        var seen = events.Select(RecordRef.Of).Select(r => r.ToString()).ToHashSet();
        Save(c, sample.Id, found, at, mayWithdraw: f => compare && f.Seqs.Split(',', StringSplitOptions.RemoveEmptyEntries).All(seen.Contains));

        // A signed test that lost its readings can't be ready, however it got there.
        var open = c.ExecuteScalar<int>("SELECT COUNT(*) FROM findings WHERE sampleId = @Id AND status = 'open'", sample);
        var started = events.Count > 0 || c.ExecuteScalar<int>("SELECT COUNT(*) FROM typed WHERE sampleId = @Id", sample) > 0;
        var status =
            open > 0 ? "review"
            : sample.FinishedAt is not null && check.Missing.Count == 0 ? "ready"
            : started ? "testing"
            : "waiting";
        c.Execute("UPDATE samples SET status = @status WHERE id = @Id", new { status, sample.Id });
    }

    /// <summary>
    /// A box that was offline can send a record after the sample was signed off. The signature stays as it was,
    /// and the record becomes a new problem that a person has to decide.
    /// </summary>
    public static void RaiseLate(NpgsqlConnection c, SampleRow sample, BoxEvent e, long at)
    {
        if (e.Type == EventTypes.Label)
            return;
        var device = $"{e.Value?.ToString("0.####", CultureInfo.InvariantCulture)} {e.Unit} at {Clock.Local(e.At):HH:mm}".Trim();
        var when =
            e.At < sample.DecidedAt
                ? "The work was done before the signature, but the record only arrived after it."
                : "The work was done after the sample was signed off.";
        var late = new Finding(
            Rules.LateRecord,
            Severity.Critical,
            Needs.Device,
            "A record arrived after the sign-off",
            when,
            null,
            e.Step,
            null,
            device,
            [RecordRef.Of(e)]
        );
        Save(c, sample.Id, [late], at, mayWithdraw: _ => false);
    }

    /// <summary>
    /// A temperature belongs to no test, so when one arrives late, the plates that were inside at that time are looked up and checked again.
    /// </summary>
    /// <returns>The finished tests it could matter for.</returns>
    public static List<string> LateHeat(NpgsqlConnection c, List<BoxEvent> heat, long at)
    {
        if (heat.Count == 0)
            return [];
        var found = new List<string>();
        foreach (var m in Methods.All.Where(m => m.Warming is not null))
        {
            var plates = c.Query<SampleRow>(
                """
                SELECT * FROM samples s WHERE methodId = @Id AND NOT onPaper AND finishedAt >= @first
                    AND EXISTS (SELECT 1 FROM events e WHERE e.sampleId = s.id AND e.step = @From AND e.at <= @last)
                """,
                new
                {
                    m.Id,
                    m.Warming!.From,
                    first = heat.Min(e => e.At),
                    last = heat.Max(e => e.At),
                }
            );
            foreach (var plate in plates.ToList())
            {
                found.Add(plate.Id);
                if (!plate.SignedOff)
                    continue;
                var bad = Readings.Check(c, plate).Findings.Where(f => f.Rule == Rules.IncubatorOutOfRange).SelectMany(f => f.Events).ToHashSet();
                foreach (var e in heat.Where(e => bad.Contains(RecordRef.Of(e))))
                    RaiseLate(c, plate, e, at);
            }
        }
        return found;
    }

    /// <summary>Adds what is new, updates what changed, and withdraws what good evidence now explains. Decided problems are never touched.</summary>
    static void Save(NpgsqlConnection c, string sampleId, List<Finding> found, long at, Func<FindingRow, bool> mayWithdraw)
    {
        var existing = c.Query<FindingRow>("SELECT * FROM findings WHERE sampleId = @sampleId", new { sampleId }).ToDictionary(f => f.Identity);
        var now = found.DistinctBy(IdentityOf).ToDictionary(IdentityOf);
        foreach (var (identity, f) in now)
        {
            var row = new
            {
                sampleId,
                identity,
                f.Rule,
                severity = f.Severity.ToString().ToLowerInvariant(),
                needs = f.Needs.ToString().ToLowerInvariant(),
                f.Title,
                f.Detail,
                f.Field,
                f.Step,
                f.Paper,
                f.Device,
                seqs = string.Join(',', f.Events),
                at,
            };
            if (!existing.TryGetValue(identity, out var was))
            {
                c.Execute(
                    """
                    INSERT INTO findings (sampleId, identity, rule, severity, needs, title, detail, field, step, paper, device, seqs, status, raisedAt)
                    VALUES (@sampleId, @identity, @Rule, @severity, @needs, @Title, @Detail, @Field, @Step, @Paper, @Device, @seqs, 'open', @at)
                    """,
                    row
                );
                Audit.Add(c, "Countersign", "Problem raised", sampleId, Raised(f), at);
            }
            else if (was.Status is "withdrawn" || (was.Status is "open" && was.Severity != row.severity))
            {
                c.Execute(
                    "UPDATE findings SET status = 'open', severity = @severity, title = @Title, detail = @Detail WHERE sampleId = @sampleId AND identity = @identity",
                    row
                );
                Audit.Add(
                    c,
                    "Countersign",
                    was.Status == "withdrawn" ? "Problem raised again" : "Problem changed",
                    sampleId,
                    was.Status == "withdrawn" ? $"{f.Title}." : $"{f.Title}. It was {was.Severity}, and is now {row.severity}.",
                    at
                );
            }
        }
        foreach (var f in existing.Values.Where(f => f.Status == "open" && !now.ContainsKey(f.Identity) && mayWithdraw(f)))
        {
            // Kept, not deleted: in a lab, "there was a question here" is part of the record.
            c.Execute("UPDATE findings SET status = 'withdrawn' WHERE id = @Id", new { f.Id });
            Audit.Add(c, "Countersign", "Problem withdrawn", sampleId, $"{f.Title}. What was recorded since then explains it.", at);
        }
    }

    /// <summary>A sheet that replaced one with open problems is itself something to decide, so a rewritten page can't pass quietly.</summary>
    static IEnumerable<Finding> ReplacedSheets(NpgsqlConnection c, string sampleId) =>
        c.Query<SheetRow>(
                "SELECT id, replacedProblems, uploadedBy, uploadedAt FROM sheets WHERE sampleId = @sampleId AND replacedProblems IS NOT NULL",
                new { sampleId }
            )
            .Select(s => new Finding(
                Rules.SheetReplaced,
                Severity.Major,
                Needs.Both,
                "This sheet replaced one with open problems",
                $"The earlier sheet had: {s.ReplacedProblems}. It is kept. Ask why the page was written again.",
                null,
                null,
                $"Sheet {s.Id}, handed in by {s.UploadedBy} at {Clock.Local(s.UploadedAt):HH:mm}",
                null,
                []
            ));

    /// <summary>
    /// A failing test could be hidden by never handing in its sheet and testing the batch again under a new code.
    /// So device work on the same batch that has no sheet is put in front of whoever signs.
    /// </summary>
    static IEnumerable<Finding> AbandonedTests(NpgsqlConnection c, SampleRow s) =>
        c.Query<string>(
                "SELECT id FROM samples WHERE batch = @Batch AND product = @Product AND methodId = @MethodId AND id <> @Id AND status = 'testing' ORDER BY id",
                s
            )
            .Select(other => new Finding(
                Rules.OtherTest,
                Severity.Major,
                Needs.Device,
                "This batch was also tested under another code",
                $"The bench recorded work for {other}, and nobody finished it.",
                null,
                null,
                null,
                $"{other} has readings and was never finished",
                []
            ));

    /// <summary>Finds the signed record behind each sticker on a sheet, whichever sample it was printed for.</summary>
    public static List<SheetSticker> StickersOn(NpgsqlConnection c, long sheetId)
    {
        var list = new List<SheetSticker>();
        foreach (var s in c.Query<StickerRow>("SELECT field, code, signed FROM stickers WHERE sheetId = @sheetId", new { sheetId }).ToList())
        {
            if (StickerCode.Parse(s.Code) is not { } code)
            {
                list.Add(new(s.Field, null, null, Signed: s.Signed));
                continue;
            }
            var record = c.QueryFirstOrDefault<BoxEvent>("SELECT * FROM events WHERE boxId = @BoxId AND seq = @Seq", new { code.BoxId, code.Seq });
            var late = record is null && c.ExecuteScalar<long?>("SELECT lastSeq FROM boxes WHERE id = @BoxId", new { code.BoxId }) < code.Seq;
            list.Add(new(s.Field, code, record, late, s.Signed));
        }
        return list;
    }

    /// <summary>The number and time under a sticker come from the signed record, never from the words printed on it.</summary>
    static void FillFromStickers(NpgsqlConnection c, long sheetId, TestMethod m, List<SheetSticker> stickers)
    {
        const string sql = "UPDATE entries SET readValue = @value, value = @value WHERE sheetId = @sheetId AND key = @key";
        foreach (var s in stickers)
        {
            var field = m.Field(s.Field);
            var record = s.Record is { } r && s.Code!.Fits(r) ? r : null;
            var value = record?.Value is { } v ? Units.Convert(v, record.Unit, field.Unit) : null;
            c.Execute(
                sql,
                new
                {
                    value = value?.ToString("F" + field.Decimals, CultureInfo.InvariantCulture),
                    sheetId,
                    key = s.Field,
                }
            );
            if (m.Fields.FirstOrDefault(f => f.Kind == FieldKind.Time && f.Step == field.Step) is { } time)
                c.Execute(
                    sql,
                    new
                    {
                        value = record is null ? null : Clock.Local(record.At).ToString("HH:mm", CultureInfo.InvariantCulture),
                        sheetId,
                        key = time.Key,
                    }
                );
        }
    }

    static List<Finding> ChangedRecords(NpgsqlConnection c, List<BoxEvent> events)
    {
        var bad = new List<Finding>();
        foreach (var group in events.GroupBy(e => e.BoxId))
        {
            using var key = Keys.Public(Store.Box(c, group.Key).PublicKey!);
            foreach (var e in group.Where(e => !EventChain.IsGenuine(e, key) || PhotoChanged(c, e)))
                bad.Add(
                    new(
                        Rules.RecordChanged,
                        Severity.Critical,
                        Needs.Device,
                        "A record was changed after it was signed",
                        "Someone edited the stored record or its photo. The box's signature no longer fits it.",
                        null,
                        e.Step,
                        null,
                        e.PhotoSha is null
                            ? string.Create(CultureInfo.InvariantCulture, $"Record {e.Seq} now says {e.Value:0.####} {e.Unit}")
                            : $"The {(e.Type == EventTypes.File || e.Type == EventTypes.Run ? "file" : "photo")} in record {e.Seq}",
                        [RecordRef.Of(e)]
                    )
                );
        }
        return bad;
    }

    /// <summary>Walks a box's whole log: every signature, every link and every number in between.</summary>
    public static (int Count, List<ChainProblem> Problems) BoxProblems(NpgsqlConnection c, string boxId)
    {
        var box = Store.Box(c, boxId);
        if (box.PublicKey is null)
            throw new RuleBroken("This box has not joined yet.");
        using var key = Keys.Public(box.PublicKey);
        var all = c.Query<BoxEvent>("SELECT * FROM events WHERE boxId = @boxId ORDER BY seq", new { boxId }).ToList();
        var problems = EventChain.Verify(all, key);
        foreach (var e in all.Where(e => PhotoChanged(c, e)))
            problems.Add(new(ChainProblemKind.Edited, e.Seq, e.SampleId, $"The photo or file in record {e.Seq}, or the count stored with it, was changed."));
        if ((all.Count == 0 ? 0 : all[^1].Seq) < box.LastSeq)
            problems.Add(new(ChainProblemKind.Missing, box.LastSeq, null, $"The box reported {box.LastSeq} records, but the newest ones are gone."));
        return (all.Count, problems);
    }

    /// <summary>
    /// The box signs the photo's fingerprint. The colony count stored beside it is our own working, which nobody signed,
    /// so both are worked out again from the picture.
    /// </summary>
    static bool PhotoChanged(NpgsqlConnection c, BoxEvent e)
    {
        if (e.PhotoSha is null)
            return false;
        var photo = c.QueryFirstOrDefault<(byte[] Bytes, bool PlateFound, int Colonies)>(
            "SELECT bytes, plateFound, colonies FROM photos WHERE sha = @PhotoSha",
            new { e.PhotoSha }
        );
        if (photo.Bytes is null || EventChain.Sha(photo.Bytes) != e.PhotoSha)
            return true;
        if (e.Type != EventTypes.Photo)
            return false;
        var again = ColonyCounter.Count(photo.Bytes);
        return again.PlateFound != photo.PlateFound || again.Colonies != photo.Colonies;
    }

    /// <summary>The last four results of the same test, newest sheet of each sample only. Used to spot results that never move.</summary>
    static List<double>? EarlierResults(NpgsqlConnection c, SampleRow s, TestMethod m) =>
        m.Calculate is not null || m.Field(m.ResultField).Kind != FieldKind.Number
            ? null
            :
            [
                .. c.Query<string?>(
                        """
                        SELECT e.value FROM samples s
                        JOIN entries e ON e.sheetId = (SELECT MAX(id) FROM sheets WHERE sampleId = s.id) AND e.key = @ResultField
                        WHERE s.methodId = @MethodId AND s.id <> @Id AND s.createdAt < @CreatedAt ORDER BY s.createdAt DESC LIMIT 4
                        """,
                        new
                        {
                            s.MethodId,
                            s.Id,
                            s.CreatedAt,
                            m.ResultField,
                        }
                    )
                    .Select(Checker.Number)
                    .OfType<double>(),
            ];

    /// <summary>The same problem found again has the same identity, so it isn't raised twice.</summary>
    static string IdentityOf(Finding f) => $"{f.Rule}:{f.Field}:{f.Step}:{f.Paper ?? (f.Events.Length == 0 ? f.Device : null)}:{string.Join(',', f.Events)}";

    /// <summary>What the audit trail says about a new problem. A typed number is never called a machine's.</summary>
    static string Raised(Finding f)
    {
        var text = $"{f.Title}.";
        if (f.Paper is not null)
            text += $" Paper: {f.Paper}.";
        if (f.Device is not null && f.Events.Length > 0)
            text += $" Machine: {f.Device}.";
        return text;
    }
}

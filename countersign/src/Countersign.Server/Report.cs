using Countersign.Core;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>Every number on the overview and the site report comes from here, counted from stored records.</summary>
public sealed class Report(Db db)
{
    const long Day = 86_400_000;

    public object Overview()
    {
        using var c = db.Open();
        return new
        {
            counts = c.Query<StatusCount>("SELECT status, COUNT(*) AS n FROM samples GROUP BY status").ToDictionary(x => x.Status, x => x.N),
            open = c.ExecuteScalar<int>("SELECT COUNT(*) FROM findings WHERE status = 'open'"),
            period = Period(c, 30),
            readings = Readings(c, 30),
            overdue = Overdue(c),
            strays = Strays(c, 30),
            strayCount = StrayCount(c, 30),
            quiet = Machines(c).Where(m => m.Quiet).ToList(),
            activity = c.Query<AuditRow>("SELECT * FROM audit ORDER BY seq DESC LIMIT 12").ToList(),
        };
    }

    /// <summary>The kinds of record that carry a reading. A scan or a label is not one, and the incubator's temperature belongs to no test.</summary>
    static readonly string[] ReadingTypes =
    [
        EventTypes.Weight,
        EventTypes.WeightUnsaved,
        EventTypes.Value,
        EventTypes.Run,
        EventTypes.File,
        EventTypes.Display,
        EventTypes.Photo,
    ];

    public static bool IsReading(BoxEvent e) => ReadingTypes.Contains(e.Type);

    /// <summary>The name a machine gave a reading that fits no test. A trial run often has one.</summary>
    public static string NameGiven(BoxEvent e) => e.SampleId is null ? "" : $"It was called {e.SampleId}.";

    /// <summary>
    /// Readings that belong to no test: a trial run under a made-up name, or a machine used while no test was open.
    /// No officer would ever meet them on a test's page, so they get a list of their own.
    /// </summary>
    static int StrayCount(NpgsqlConnection c, int days) =>
        c.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM events e WHERE e.type = ANY(@ReadingTypes) AND e.at >= @from AND NOT EXISTS (SELECT 1 FROM samples s WHERE s.id = e.sampleId)",
            new { ReadingTypes, from = Clock.Now() - days * Day }
        );

    static List<StrayReading> Strays(NpgsqlConnection c, int days) =>
        [
            .. c.Query<StrayReading>(
                    """
                    SELECT e.boxId, e.seq, e.at, e.sampleId AS name, e.machine, e.value, e.unit FROM events e
                    WHERE e.type = ANY(@ReadingTypes) AND e.at >= @from AND NOT EXISTS (SELECT 1 FROM samples s WHERE s.id = e.sampleId)
                    ORDER BY e.at DESC LIMIT 20
                    """,
                    new { ReadingTypes, from = Clock.Now() - days * Day }
                )
                .Select(x =>
                {
                    x.Machine = x.Machine is null ? "A machine" : MachineList.Get(x.Machine).Name;
                    return x;
                }),
        ];

    /// <summary>How each reading got here, and what became of the ones nobody used.</summary>
    public static ReadingCounts Readings(NpgsqlConnection c, int days)
    {
        var from = Clock.Now() - days * Day;
        const string direct = "sampleId IN (SELECT id FROM samples WHERE NOT onPaper)";
        var n = c.QueryFirst<ReadingCounts>(
            $"""
            SELECT
                (SELECT COUNT(*) FROM events WHERE type = ANY(@ReadingTypes) AND {direct} AND at >= @from AND type NOT IN ('photo', 'display')) AS fromMachine,
                (SELECT COUNT(*) FROM events WHERE type = ANY(@ReadingTypes) AND {direct} AND at >= @from AND type IN ('photo', 'display')) AS fromPhoto,
                (SELECT COUNT(*) FROM typed WHERE typedAt >= @from) AS typed,
                (SELECT COUNT(*) FROM marks WHERE setAt >= @from) AS explained,
                (SELECT COUNT(*) FROM findings f WHERE {direct} AND f.rule IN ('UNREPORTED_REPEAT', 'UNSAVED_WEIGHING') AND f.status <> 'withdrawn'
                    AND f.raisedAt >= @from AND NOT EXISTS (SELECT 1 FROM marks m WHERE m.boxId || ':' || m.seq = f.seqs)) AS unexplained,
                (SELECT COUNT(*) FROM samples WHERE NOT onPaper AND finishedAt >= @from) AS tests
            """,
            new { from, ReadingTypes }
        );
        return n;
    }

    /// <summary>Plates that were given a number and never came back. Nobody would notice these from a logbook.</summary>
    static List<OverduePlate> Overdue(NpgsqlConnection c) =>
        [
            .. c.Query<OverduePlate>(
                """
                SELECT * FROM (SELECT DISTINCT ON (s.id) s.id, s.product, l.at AS labelledAt,
                       EXISTS (SELECT 1 FROM events e WHERE e.sampleId = s.id AND e.step = 'collect') AS collected
                FROM samples s JOIN events l ON l.sampleId = s.id AND l.type = 'plate_label'
                WHERE s.finishedAt IS NULL AND s.status IN ('waiting', 'testing')
                  AND ((l.at < @aDayAgo AND NOT EXISTS (SELECT 1 FROM events e WHERE e.sampleId = s.id AND e.step = 'collect'))
                    OR (l.at < @fiveDaysAgo AND NOT EXISTS (SELECT 1 FROM events e WHERE e.sampleId = s.id AND e.type = 'photo')))
                ORDER BY s.id, l.at) plates ORDER BY labelledAt
                """,
                new { aDayAgo = Clock.Now() - Day, fiveDaysAgo = Clock.Now() - 5 * Day }
            ),
        ];

    /// <summary>Every machine that has ever spoken, and when it last did.</summary>
    public static List<MachineLine> Machines(NpgsqlConnection c)
    {
        var now = Clock.Now();
        return
        [
            .. c.Query<MachineLine>(
                    """
                    SELECT DISTINCT ON (boxId, machine) machine AS id, boxId, at AS lastAt, value AS lastValue, unit AS lastUnit
                    FROM events WHERE machine IS NOT NULL ORDER BY boxId, machine, at DESC
                    """
                )
                .Select(m =>
                {
                    var model = MachineList.Get(m.Id);
                    (m.Name, m.WayIn, m.What) = (model.Name, model.WayIn.ToString().ToLowerInvariant(), model.What);
                    m.Quiet = model.QuietAfterHours > 0 && now - m.LastAt > model.QuietAfterHours * 3_600_000L;
                    return m;
                }),
        ];
    }

    public object Period(int days)
    {
        using var c = db.Open();
        return Period(c, days);
    }

    /// <summary>On the caller's connection: if every request held one and waited for a second, a busy minute would lock them all.</summary>
    static object Period(NpgsqlConnection c, int days)
    {
        var from = Clock.Now() - days * Day;
        var sheets = c.Query<SheetLine>(
                """
                SELECT h.sampleId, h.uploadedAt AS at, s.methodId, s.status FROM sheets h JOIN samples s ON s.id = h.sampleId
                WHERE h.uploadedAt >= @from AND h.id = (SELECT MAX(id) FROM sheets x WHERE x.sampleId = h.sampleId)
                """,
                new { from }
            )
            .ToList();
        var ids = sheets.Select(s => s.SampleId).ToHashSet();
        var findings = c.Query<FindingRow>("SELECT * FROM findings WHERE status <> 'withdrawn'").Where(f => ids.Contains(f.SampleId)).ToList();
        var everywhere = c.Query<FindingRow>("SELECT * FROM findings WHERE status <> 'withdrawn' AND raisedAt >= @from", new { from }).ToList();
        var real = findings.Where(f => f.Status != "cleared").ToList();
        // An entry a device can prove: a number, count, code or time tied to a bench step.
        // A sheet still waiting for a person to read it has not been compared, so it counts as neither.
        var compared = sheets.Where(s => s.Status != "confirm").ToList();
        var provable = compared.Sum(s => Methods.Get(s.MethodId).Fields.Count(f => f.Step is not null));
        var disagree = real.Where(f => f.Needs != "paper" && f.Field is not null).Select(f => (f.SampleId, f.Field)).Distinct().Count();

        return new
        {
            days,
            sheets = sheets.Count,
            provable,
            agree = provable - disagree,
            problems = everywhere.Count,
            confirmed = everywhere.Count(f => f.Status == "confirmed"),
            cleared = everywhere.Count(f => f.Status == "cleared"),
            open = everywhere.Count(f => f.Status == "open"),
            readings = Readings(c, days),
            rules = everywhere
                .GroupBy(f => f.Rule)
                .Select(g => new
                {
                    rule = g.Key,
                    title = RuleNames.GetValueOrDefault(g.Key, g.First().Title),
                    needs = g.First().Needs,
                    confirmed = g.Count(f => f.Status == "confirmed"),
                    cleared = g.Count(f => f.Status == "cleared"),
                    open = g.Count(f => f.Status == "open"),
                })
                .OrderByDescending(x => x.confirmed + x.open + x.cleared)
                .ToList(),
            boxes = c.Query<BoxCount>(
                    "SELECT b.id, b.name, COUNT(e.seq) AS records FROM boxes b LEFT JOIN events e ON e.boxId = b.id AND e.at >= @from GROUP BY b.id",
                    new { from }
                )
                .ToList(),
        };
    }

    public sealed class ReadingCounts
    {
        public int FromMachine { get; set; }
        public int FromPhoto { get; set; }
        public int Typed { get; set; }
        public int Explained { get; set; }
        public int Unexplained { get; set; }
        public int Tests { get; set; }
        public int Total => FromMachine + FromPhoto + Typed;
    }

    public sealed class OverduePlate
    {
        public string Id { get; set; } = "";
        public string Product { get; set; } = "";
        public long LabelledAt { get; set; }
        public bool Collected { get; set; }
    }

    public sealed class MachineLine
    {
        public string Id { get; set; } = "";
        public string BoxId { get; set; } = "";
        public string Name { get; set; } = "";
        public string WayIn { get; set; } = "";
        public string What { get; set; } = "";
        public long LastAt { get; set; }
        public double? LastValue { get; set; }
        public string? LastUnit { get; set; }
        public bool Quiet { get; set; }
    }

    public sealed class StrayReading
    {
        public string BoxId { get; set; } = "";
        public long Seq { get; set; }
        public long At { get; set; }
        public string? Name { get; set; } // what the machine was told it was testing, if anything
        public string? Machine { get; set; }
        public double? Value { get; set; }
        public string? Unit { get; set; }
    }

    sealed class StatusCount
    {
        public string Status { get; set; } = "";
        public int N { get; set; }
    }

    sealed class SheetLine
    {
        public string SampleId { get; set; } = "";
        public long At { get; set; }
        public string MethodId { get; set; } = "";
        public string Status { get; set; } = "";
    }

    sealed class BoxCount
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int Records { get; set; }
    }

    static readonly Dictionary<string, string> RuleNames = new()
    {
        [Rules.ValueDiffers] = "Number doesn't match the machine",
        [Rules.UnreportedRepeat] = "Reading left out",
        [Rules.NoProof] = "Entry no machine recorded",
        [Rules.NeverScanned] = "Sample never scanned",
        [Rules.TimeDiffers] = "Time doesn't match",
        [Rules.UnsavedWeighing] = "Weight not saved",
        [Rules.SignatureMissing] = "Signature missing",
        [Rules.SamePerson] = "Checked own work",
        [Rules.SumIsWrong] = "Sum is wrong",
        [Rules.RecordChanged] = "Record changed",
        [Rules.OutsideLimit] = "Result outside the limit",
        [Rules.BlankEntry] = "Entry left blank",
        [Rules.WrongSample] = "Wrong sample code",
        [Rules.TooPerfect] = "Results too alike",
        [Rules.PhotoUnclear] = "Photo can't be counted",
        [Rules.StickerUnknown] = "Sticker with no record",
        [Rules.StickerWrongSample] = "Sticker from another sample",
        [Rules.StickerWrongRow] = "Sticker in the wrong row",
        [Rules.OtherTest] = "Same batch tested under another code",
        [Rules.SheetReplaced] = "Sheet with problems replaced",
        [Rules.LateRecord] = "Reading arrived after signing",
        [Rules.UnreadableEntry] = "Entry isn't a number or time",
        [Rules.StickerReprinted] = "Sticker printed twice",
        [Rules.StickerLeftOff] = "Sticker not used",
        [Rules.StickerUnsigned] = "Sticker not signed",
        [Rules.TypedByHand] = "Number typed by hand",
        [Rules.NoResult] = "No result could be worked out",
        [Rules.WrongOrder] = "Steps in the wrong order",
        [Rules.CountedTooSoon] = "Plate counted too soon",
        [Rules.IncubatorOutOfRange] = "Incubator too hot or too cold",
        [Rules.IncubatorNotWatched] = "Incubator not watched",
    };
}

using Countersign.Core;
using Dapper;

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
            critical = c.ExecuteScalar<int>("SELECT COUNT(*) FROM findings WHERE status = 'open' AND severity = 'critical'"),
            period = Period(30),
            activity = c.Query<AuditRow>("SELECT * FROM audit ORDER BY seq DESC LIMIT 12").ToList(),
        };
    }

    public object Period(int days)
    {
        using var c = db.Open();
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
        var real = findings.Where(f => f.Status != "cleared").ToList();
        // An entry a device can prove: a number, count, code or time tied to a bench step.
        // A sheet still waiting for a person to read it has not been compared, so it counts as neither.
        var compared = sheets.Where(s => s.Status != "confirm").ToList();
        var provable = compared.Sum(s => Methods.Get(s.MethodId).Fields.Count(f => f.Step is not null));
        var disagree = real.Where(f => f.Needs != "paper" && f.Field is not null).Select(f => (f.SampleId, f.Field)).Distinct().Count();
        var flagged = real.Select(f => f.SampleId).ToHashSet();

        return new
        {
            days,
            sheets = sheets.Count,
            provable,
            agree = provable - disagree,
            clean = compared.Count(s => !flagged.Contains(s.SampleId)),
            problems = findings.Count,
            confirmed = findings.Count(f => f.Status == "confirmed"),
            cleared = findings.Count(f => f.Status == "cleared"),
            open = findings.Count(f => f.Status == "open"),
            paperOnly = real.Count(f => f.Needs == "paper"),
            needDevice = real.Count(f => f.Needs != "paper"),
            rules = findings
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
            daily = Enumerable
                .Range(0, days)
                .Select(i => Clock.Local(Clock.Now() - (days - 1 - i) * Day).Date)
                .Select(d =>
                {
                    var of = sheets.Where(s => Clock.Local(s.At).Date == d).ToList();
                    return new
                    {
                        day = d.ToString("yyyy-MM-dd"),
                        sheets = of.Count,
                        flagged = of.Count(s => flagged.Contains(s.SampleId)),
                    };
                })
                .ToList(),
            boxes = c.Query<BoxCount>(
                    "SELECT b.id, b.name, COUNT(e.seq) AS records FROM boxes b LEFT JOIN events e ON e.boxId = b.id AND e.at >= @from GROUP BY b.id",
                    new { from }
                )
                .ToList(),
        };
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
        [Rules.ValueDiffers] = "Number doesn't match the device",
        [Rules.UnreportedRepeat] = "Repeat left out",
        [Rules.NoProof] = "Entry with no device record",
        [Rules.NeverScanned] = "Sample never scanned",
        [Rules.TimeDiffers] = "Time doesn't match",
        [Rules.UnsavedWeighing] = "Weight not saved",
        [Rules.SignatureMissing] = "Signature missing",
        [Rules.SamePerson] = "Checked own work",
        [Rules.SumIsWrong] = "Sum is wrong",
        [Rules.RecordChanged] = "Device record changed",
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
        [Rules.LateRecord] = "Record arrived after sign-off",
        [Rules.UnreadableEntry] = "Entry isn't a number or time",
        [Rules.StickerReprinted] = "Sticker printed twice",
        [Rules.StickerLeftOff] = "Sticker not used",
        [Rules.StickerUnsigned] = "Sticker not signed",
    };
}

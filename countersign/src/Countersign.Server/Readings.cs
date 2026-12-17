using Countersign.Core;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>
/// A test done without paper. The machines give the readings, and a person may do only three things:
/// say that a reading doesn't count, type a number no machine can give, and sign the test as finished.
/// </summary>
public sealed class Readings(Db db, Live live, Auth auth)
{
    const int LongestReason = 120;

    /// <summary>The reading stays exactly as the box signed it. The reason is kept beside it, with a name and a time.</summary>
    public async Task DoNotUse(string sampleId, string boxId, long seq, string? reason, Person by)
    {
        var why = reason?.Trim();
        if (string.IsNullOrEmpty(why))
            throw new RuleBroken("Say why this reading doesn't count.");
        if (why.Length > LongestReason)
            throw new RuleBroken($"Keep the reason under {LongestReason} letters.");
        db.Write(c =>
        {
            var e = ReadingOf(c, MustBeOpen(c, sampleId, by), boxId, seq);
            c.Execute(
                """
                INSERT INTO marks (boxId, seq, sampleId, reason, setBy, setAt) VALUES (@boxId, @seq, @sampleId, @why, @Name, @now)
                ON CONFLICT (boxId, seq) DO UPDATE SET reason = @why, setBy = @Name, setAt = @now
                """,
                new
                {
                    boxId,
                    seq,
                    sampleId,
                    why,
                    by.Name,
                    now = Clock.Now(),
                }
            );
            Audit.Add(c, by.Name, "Reading not used", sampleId, $"Record {seq} of {boxId}, {Show(e)}. Reason: {why}.");
            Comparison.Run(c, sampleId, Clock.Now());
        });
        await live.Changed("sample", sampleId);
    }

    public async Task UseAgain(string sampleId, string boxId, long seq, Person by)
    {
        db.Write(c =>
        {
            var e = ReadingOf(c, MustBeOpen(c, sampleId, by), boxId, seq);
            if (c.Execute("DELETE FROM marks WHERE boxId = @boxId AND seq = @seq", new { boxId, seq }) > 0)
                Audit.Add(c, by.Name, "Reading used again", sampleId, $"Record {seq} of {boxId}, {Show(e)}.");
            Comparison.Run(c, sampleId, Clock.Now());
        });
        await live.Changed("sample", sampleId);
    }

    /// <summary>For a machine with no way out. The number counts, and everyone can see that no machine stands behind it.</summary>
    public async Task TypeIn(string sampleId, string stepKey, double? value, Person by)
    {
        if (value is not { } v || !double.IsFinite(v) || Math.Abs(v) > 1e9)
            throw new RuleBroken("Type a number.");
        if (v < 0)
            throw new RuleBroken("No machine here gives a number below zero.");
        db.Write(c =>
        {
            var sample = MustBeOpen(c, sampleId, by);
            var step = Methods.Get(sample.MethodId).Steps.FirstOrDefault(s => s.Key == stepKey) ?? throw new RuleBroken("This test has no such step.");
            if (step.EventType is EventTypes.Scan or EventTypes.PlateLabel)
                throw new RuleBroken("A scan can't be typed in.");
            if (step.EventType == EventTypes.Photo && v != Math.Floor(v))
                throw new RuleBroken("Type a whole number of spots.");
            if (Check(c, sample).Used.ContainsKey(stepKey))
                throw new RuleBroken("A machine already gave this reading, so it can't be typed over.");
            c.Execute(
                "INSERT INTO typed (sampleId, step, value, typedBy, typedAt) VALUES (@sampleId, @stepKey, @v, @Name, @now)",
                new
                {
                    sampleId,
                    stepKey,
                    v,
                    by.Name,
                    now = Clock.Now(),
                }
            );
            Audit.Add(c, by.Name, "Number typed by hand", sampleId, $"{step.Label}: {v:0.####} {step.Unit}.".Replace(" .", "."));
            Comparison.Run(c, sampleId, Clock.Now());
        });
        await live.Changed("sample", sampleId);
    }

    /// <summary>The analyst says the work is complete. After this nothing about it can be changed, only decided.</summary>
    /// <param name="seen">A reading that came in while the PIN was typed has to be looked at first.</param>
    public async Task Finish(string sampleId, string? pin, int? seen, Person by)
    {
        auth.MustFit(by, pin);
        db.Write(c =>
        {
            var sample = MustBeOpen(c, sampleId, by);
            if (seen != Store.EventsOf(c, sampleId).Count)
                throw new Stale("A new reading came in. Look at it, then sign.");
            var check = Check(c, sample);
            if (check.Missing.Count > 0)
                throw new RuleBroken($"Still to do: {string.Join(", ", check.Missing.Select(s => char.ToLowerInvariant(s.Label[0]) + s.Label[1..]))}.");
            c.Execute(
                "UPDATE samples SET finishedBy = @Name, finishedAt = @now WHERE id = @sampleId",
                new
                {
                    by.Name,
                    now = Clock.Now(),
                    sampleId,
                }
            );
            Audit.Add(c, by.Name, "Test finished and signed", sampleId, ResultText(sample, check.Result));
            Comparison.Run(c, sampleId, Clock.Now());
            // Another test of this batch may be waiting because this one wasn't finished. Now it is.
            var others = c.Query<string>(
                    "SELECT id FROM samples WHERE batch = @Batch AND product = @Product AND methodId = @MethodId AND id <> @Id AND status = 'review'",
                    sample
                )
                .ToList();
            foreach (var other in others)
                Comparison.Run(c, other, Clock.Now());
        });
        await live.Changed("sample", sampleId);
    }

    /// <summary>For a lab that still writes by hand. It can be switched while the test is open, until a sheet has been added.</summary>
    public async Task KeepOnPaper(string sampleId, bool on, Person by)
    {
        db.Write(c =>
        {
            var s = Store.Sample(c, sampleId);
            if (s.SignedOff || s.FinishedAt is not null)
                throw new RuleBroken("This test is already finished.");
            if (s.AnalystId != by.Id)
                throw new NotAllowed("Only the person doing this test can do that.");
            if (Store.LatestSheet(c, sampleId) is not null)
                throw new RuleBroken("A sheet has been added, so this test stays on paper.");
            if (s.OnPaper == on)
                return;
            if (on && !Methods.OnPaper.Any(m => m.Id == s.MethodId))
                throw new RuleBroken("There is no paper form for this test.");
            c.Execute("UPDATE samples SET onPaper = @on WHERE id = @sampleId", new { on, sampleId });
            Audit.Add(
                c,
                by.Name,
                on ? "Kept on paper" : "Kept without paper",
                sampleId,
                on ? "The sheet will be compared with the machines." : "The readings come from the machines."
            );
            Comparison.Run(c, sampleId, Clock.Now());
        });
        await live.Changed("sample", sampleId);
    }

    /// <summary>Runs the rules on what is stored now.</summary>
    public static DirectResult Check(NpgsqlConnection c, SampleRow sample) =>
        DirectChecker.Check(
            new(
                sample.Id,
                Methods.Get(sample.MethodId),
                Store.Counted(c, Store.EventsOf(c, sample.Id)),
                NotUsed(c, sample.Id),
                TypedIn(c, sample.Id),
                Clock.Local,
                Temperatures(c, sample),
                Late(c, sample)
            )
        );

    /// <summary>The readings that came in after the analyst signed, because a box had been offline.</summary>
    public static HashSet<RecordRef> Late(NpgsqlConnection c, SampleRow s) =>
        [.. c.Query<RecordRef>("SELECT boxId, seq FROM events WHERE sampleId = @Id AND receivedAt > @FinishedAt", s)];

    /// <summary>What the incubator said from the moment this plate first went in. The rules pick out the part that matters.</summary>
    public static List<BoxEvent> Temperatures(NpgsqlConnection c, SampleRow s) =>
        Methods.Get(s.MethodId).Warming is not { } w
            ? []
            :
            [
                .. c.Query<BoxEvent>(
                    """
                    SELECT * FROM events WHERE type = 'temperature'
                        AND at >= (SELECT MIN(at) FROM events WHERE sampleId = @Id AND step = @From)
                        AND at <= COALESCE(@FinishedAt, 9223372036854775807)
                    ORDER BY at
                    """,
                    new
                    {
                        s.Id,
                        w.From,
                        s.FinishedAt,
                    }
                ),
            ];

    public static List<SetAside> NotUsed(NpgsqlConnection c, string sampleId) =>
        [
            .. c.Query<MarkRow>("SELECT * FROM marks WHERE sampleId = @sampleId ORDER BY setAt", new { sampleId })
                .Select(m => new SetAside(new(m.BoxId, m.Seq), m.Reason, m.SetBy)),
        ];

    public static List<TypedIn> TypedIn(NpgsqlConnection c, string sampleId) =>
        [
            .. c.Query<TypedRow>("SELECT * FROM typed WHERE sampleId = @sampleId ORDER BY id", new { sampleId })
                .Select(t => new TypedIn(t.Step, t.Value, t.TypedBy, t.TypedAt)),
        ];

    static string ResultText(SampleRow s, double? result)
    {
        var m = Methods.Get(s.MethodId);
        return result is { } r
            ? $"Result {r.ToString("F" + m.Field(m.ResultField).Decimals, System.Globalization.CultureInfo.InvariantCulture)} {m.ResultUnit}."
            : "No result.";
    }

    static string Show(BoxEvent e) => e.Value is { } v ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{v:0.####} {e.Unit}") : "a photo";

    static SampleRow MustBeOpen(NpgsqlConnection c, string sampleId, Person by)
    {
        var s = Store.Sample(c, sampleId);
        if (s.OnPaper)
            throw new RuleBroken("This test is kept on paper.");
        if (s.SignedOff || s.FinishedAt is not null)
            throw new RuleBroken("This test is signed, so nothing in it can change now.");
        if (s.AnalystId != by.Id)
            throw new NotAllowed("Only the person doing this test can do that.");
        return s;
    }

    static BoxEvent ReadingOf(NpgsqlConnection c, SampleRow s, string boxId, long seq)
    {
        var e = c.QueryFirstOrDefault<BoxEvent>(
            "SELECT * FROM events WHERE boxId = @boxId AND seq = @seq AND sampleId = @Id",
            new
            {
                boxId,
                seq,
                s.Id,
            }
        ) ?? throw new NotHere("This test has no such reading.");
        if (e.Type is EventTypes.Scan or EventTypes.Label or EventTypes.PlateLabel)
            throw new RuleBroken("Only a reading can be left out.");
        return e;
    }
}

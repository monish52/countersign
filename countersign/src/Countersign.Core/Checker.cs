using System.Globalization;

namespace Countersign.Core;

public sealed record SheetEntry(string Key, string? Value);

/// <param name="ToLocal">Turns a box's time into the time on the lab's wall clock, which is what people write.</param>
public sealed record CheckInput(
    string SampleId,
    TestMethod Method,
    IReadOnlyList<SheetEntry> Sheet,
    IReadOnlyList<BoxEvent> Events,
    Func<long, DateTime> ToLocal,
    IReadOnlyList<double>? EarlierResults = null,
    IReadOnlyList<SheetSticker>? Stickers = null
);

/// <summary>
/// Compares a lab sheet with what the bench box saw. Plain rules, no AI and no database:
/// the same input always gives the same findings, which is what a regulator will ask for.
/// </summary>
public sealed class Checker
{
    static readonly TimeSpan TimeSlack = TimeSpan.FromMinutes(10);
    const double Rounding = 1e-9;

    readonly CheckInput input;
    readonly TestMethod method;
    readonly Dictionary<string, string?> sheet;
    readonly Dictionary<string, double> numbers;
    readonly Dictionary<string, SheetSticker> stuck;
    readonly List<Finding> found = [];

    public static List<Finding> Check(CheckInput input) => new Checker(input).Run();

    Checker(CheckInput input)
    {
        this.input = input;
        method = input.Method;
        sheet = input.Sheet.ToDictionary(x => x.Key, x => string.IsNullOrWhiteSpace(x.Value) ? null : x.Value.Trim());
        stuck = (input.Stickers ?? []).GroupBy(s => s.Field).ToDictionary(g => g.Key, g => g.First());
        numbers = [];
        foreach (var f in method.Fields.Where(IsNumeric))
            if (Number(Written(f.Key)) is { } v)
                numbers[f.Key] = v;
    }

    List<Finding> Run()
    {
        CheckEntriesAreFilledAndReadable();
        CheckPeople();
        CheckSampleCode();
        foreach (var step in method.Steps)
            CheckStep(step);
        CheckUnsavedWeighings();
        CheckResult();
        return [.. found.OrderBy(f => f.Severity)];
    }

    string? Written(string key) => sheet.GetValueOrDefault(key);

    // ---- The sheet on its own

    void CheckEntriesAreFilledAndReadable()
    {
        // A sticker covers the number and the time beside it, so neither is expected in ink.
        var covered = stuck.Keys.Select(k => method.Field(k).Step).ToHashSet();
        foreach (var f in method.Fields)
        {
            var written = Written(f.Key);
            if (written is null)
            {
                if (f.Required && f.Kind != FieldKind.Person && (f.Step is null || !covered.Contains(f.Step)))
                    OnPaper(Rules.BlankEntry, Severity.Major, "Entry left blank", $"{f.Label} has nothing written.", f, "Blank");
                continue;
            }
            // An entry nobody can parse must be reported. Skipping it would make the sheet look clean.
            var expected =
                IsNumeric(f) && Number(written) is null ? "number"
                : f.Kind == FieldKind.Time && ClockTime(written) is null ? "time"
                : null;
            if (expected is not null)
                OnPaper(
                    Rules.UnreadableEntry,
                    Severity.Major,
                    $"This entry isn't a {expected}",
                    $"{f.Label} can't be compared with anything until someone corrects it.",
                    f,
                    written
                );
        }
    }

    void CheckPeople()
    {
        FieldDef did = method.Field("analyst"),
            checkedBy = method.Field("checker");
        string? analyst = Written(did.Key),
            checker = Written(checkedBy.Key);
        if (analyst is null)
            OnPaper(Rules.SignatureMissing, Severity.Major, "Nobody signed for doing the work", "The \"done by\" box is empty.", did, "Blank");
        if (checker is null)
            OnPaper(Rules.SignatureMissing, Severity.Major, "Nobody signed as the checker", "The \"checked by\" box is empty.", checkedBy, "Blank");
        if (analyst is not null && checker is not null && Same(analyst, checker))
            OnPaper(
                Rules.SamePerson,
                Severity.Major,
                "One person did it and checked it",
                "A second person has to check the work.",
                checkedBy,
                $"{analyst} signed both"
            );
    }

    void CheckSampleCode()
    {
        if (Written("sample") is { } code && !Same(code, input.SampleId))
            found.Add(
                new(
                    Rules.WrongSample,
                    Severity.Critical,
                    Needs.Paper,
                    "The sheet names a different sample",
                    "This sheet may belong to another sample, or the code was copied wrongly.",
                    "sample",
                    "scan",
                    code,
                    input.SampleId,
                    []
                )
            );
    }

    void CheckResult()
    {
        if (!numbers.TryGetValue(method.ResultField, out var result))
            return;
        var f = method.Field(method.ResultField);
        var written = $"{Written(f.Key)} {f.Unit}";

        if (method.Calculate?.Invoke(numbers) is { } real && Math.Abs(real - result) > 0.5 * Math.Pow(10, -f.Decimals) + Rounding)
            OnPaper(
                Rules.SumIsWrong,
                Severity.Major,
                "The sum doesn't work out",
                $"Using the written weights, {method.Formula} gives {Fixed(real, f.Decimals)} {method.ResultUnit}.",
                f,
                written
            );
        if (!method.InLimit(result))
            OnPaper(
                Rules.OutsideLimit,
                Severity.Major,
                "The result is outside the limit",
                $"The limit is {method.LimitText}. An honest failing result still needs an investigation.",
                f,
                written
            );
        if (input.EarlierResults is { Count: >= 4 } earlier && f.Kind == FieldKind.Number && earlier.Take(4).All(x => Math.Abs(x - result) < Rounding))
            OnPaper(
                Rules.TooPerfect,
                Severity.Minor,
                "The same result five times in a row",
                "Real results move a little. These never do.",
                f,
                $"{written}, five samples running"
            );
    }

    // ---- The sheet beside the devices

    void CheckStep(StepDef step)
    {
        var events = input.Events.Where(e => e.Step == step.Key && e.Type == step.EventType).OrderBy(e => e.At).ToList();
        if (step.EventType == EventTypes.Scan)
        {
            if (events.Count == 0)
                Against(
                    Rules.NeverScanned,
                    Severity.Critical,
                    "The sample never reached the bench",
                    "The sheet is filled in, but nobody scanned this sample's label.",
                    "sample",
                    step,
                    "Listed as tested",
                    "No scan"
                );
            return;
        }

        var field = method.Fields.FirstOrDefault(f => f.Step == step.Key && IsNumeric(f));
        if (field is null)
            return;
        var sticker = stuck.GetValueOrDefault(field.Key);
        if (sticker is not null && WhatIsWrongWith(sticker, step, field) is { } wrong)
        {
            found.Add(wrong);
            return;
        }
        if (!numbers.TryGetValue(field.Key, out var written))
        {
            // Already reported as blank or unreadable. A repeat still has to be shown: spoiling the entry must not hide one.
            if (events.Count > 1)
                ReportRepeats(step, field, events, events[^1], "Nothing readable", passesOnPaper: true);
            return;
        }

        var text = $"{Written(field.Key)} {field.Unit}".Trim();
        if (events.Count == 0)
        {
            Against(
                Rules.NoProof,
                Severity.Critical,
                step.EventType switch
                {
                    EventTypes.Photo => "A count with no photo",
                    EventTypes.Run => "A result with no machine run",
                    _ => "A weight with no weighing",
                },
                $"{field.Label} is written down, but the box saw nothing for \"{step.Label.ToLowerInvariant()}\".",
                field.Key,
                step,
                text,
                "No record"
            );
            return;
        }
        if (events.All(e => e.Value is null))
        {
            Against(
                Rules.PhotoUnclear,
                Severity.Major,
                "The photo can't be counted",
                "The software found no germ-test plate in the photo, so a person has to look at it.",
                field.Key,
                step,
                text,
                $"Photo taken at {TimeOf(events[^1])}",
                events
            );
            return;
        }

        // Compare with the reading the analyst most likely meant, then report the others separately.
        // A sticker names its record, so there is nothing to guess.
        var match = sticker is not null ? events.First(sticker.Code!.Fits) : events.FirstOrDefault(e => Agrees(e, written, field)) ?? events[^1];
        if (sticker is not null)
            CheckSticker(sticker, match, step, field);
        else
            CheckInk(match, step, field, written, text);
        if (events.Count > 1)
            ReportRepeats(step, field, events, match, $"{text}, with no mention of a repeat", method.InLimit(written));
    }

    /// <summary>A number written by hand.</summary>
    void CheckInk(BoxEvent match, StepDef step, FieldDef field, double written, string text)
    {
        var prints = PrintsOf(match);
        if (!Agrees(match, written, field))
        {
            ReportDifference(match, step, field, written, text, prints);
            return;
        }
        CheckTime(match, step);
        if (prints > 0)
            Against(
                Rules.StickerLeftOff,
                Severity.Minor,
                "Written by hand, though a sticker was printed",
                "The number is right. Ask why the sticker wasn't used.",
                field.Key,
                step,
                text,
                $"Sticker {match.Seq} was printed",
                [match]
            );
    }

    /// <summary>A real sticker in its own row. Its number comes from the signed record, so only the handling is left to check.</summary>
    void CheckSticker(SheetSticker sticker, BoxEvent match, StepDef step, FieldDef field)
    {
        // India's record guide asks the person who did the work to sign and date every printout.
        if (sticker.Signed == false)
            OnPaper(
                Rules.StickerUnsigned,
                Severity.Major,
                "Nobody signed across the sticker",
                "The signature ties it to this sheet and to the person who did the work.",
                field,
                $"Sticker {match.Seq}, no signature"
            );
        if (PrintsOf(match) is > 1 and var prints)
            Against(
                Rules.StickerReprinted,
                Severity.Minor,
                "This sticker was printed more than once",
                "Ask where the other copy went, and why it was needed.",
                field.Key,
                step,
                $"Sticker {match.Seq}, print {sticker.Code!.Print}",
                $"Printed {prints} times",
                [match]
            );
    }

    void ReportDifference(BoxEvent e, StepDef step, FieldDef field, double written, string text, int prints)
    {
        var device = Units.Convert(e.Value ?? 0, e.Unit, field.Unit) ?? e.Value ?? 0;
        var hides = field.Key == method.ResultField && method.InLimit(written) && !method.InLimit(device);
        var (title, source) = step.EventType switch
        {
            EventTypes.Photo => ("The count doesn't match the photo", "The photo shows"),
            EventTypes.Run => ("The result doesn't match the lab machine", "The lab machine measured"),
            _ => ("The weight doesn't match the scale", "The scale showed"),
        };
        var detail = hides ? $"{source} a failing result. The sheet shows a pass. The limit is {method.LimitText}." : $"{source} {Show(e, field)}, not {text}.";
        if (prints > 0)
            detail += $" Sticker {e.Seq} was printed and left off.";
        Against(Rules.ValueDiffers, Severity.Critical, title, detail, field.Key, step, text, $"{Show(e, field)} at {TimeOf(e)}", [e]);
    }

    void ReportRepeats(StepDef step, FieldDef field, List<BoxEvent> events, BoxEvent match, string paper, bool passesOnPaper)
    {
        var others = events.Where(e => e != match).ToList();
        var printed = others.Where(e => PrintsOf(e) > 0).Select(e => e.Seq).ToList();
        var remarked = Written("remarks") is not null;
        // A remark softens an ordinary repeat. It never softens a failing run that was left out.
        var hidFailure = field.Key == method.ResultField && passesOnPaper && others.Any(e => e.Value is { } v && !method.InLimit(v));

        var title = printed.Count switch
        {
            1 => "A printed sticker is missing from the sheet",
            > 1 => $"{printed.Count} printed stickers are missing from the sheet",
            _ => step.EventType switch
            {
                EventTypes.Photo => "An extra photo was left out",
                EventTypes.Run => others.Count == 1 ? "An extra test run was left out" : $"{others.Count} extra test runs were left out",
                _ => "An extra weighing was left out",
            },
        };
        var detail =
            hidFailure && remarked ? $"The reading left out fails the limit of {method.LimitText}. A remark doesn't settle that."
            : remarked ? "The sheet has a remark. Read it and decide whether it explains the repeat."
            : "Nothing on the sheet says this was done more than once.";
        if (printed.Count > 0)
            detail = $"The box printed sticker {string.Join(" and ", printed)}, and it isn't here. {detail}";

        Against(
            Rules.UnreportedRepeat,
            remarked && !hidFailure ? Severity.Minor : Severity.Critical,
            title,
            detail,
            field.Key,
            step,
            paper,
            string.Join(", ", others.Select(e => $"{Show(e, field)} at {TimeOf(e)}")),
            others
        );
    }

    void CheckTime(BoxEvent e, StepDef step)
    {
        var field = method.Fields.FirstOrDefault(f => f.Step == step.Key && f.Kind == FieldKind.Time);
        if (field is null || ClockTime(Written(field.Key)) is not { } wrote)
            return;
        var real = input.ToLocal(e.At);
        var gap = wrote.ToTimeSpan() - real.TimeOfDay;
        if (gap > TimeSpan.FromHours(12))
            gap -= TimeSpan.FromDays(1); // 23:50 written for work done at 00:10
        else if (gap < TimeSpan.FromHours(-12))
            gap += TimeSpan.FromDays(1);
        if (gap.Duration() <= TimeSlack)
            return;
        var title = gap < TimeSpan.Zero ? "The time was written earlier than it happened" : "The time was written later than it happened";
        Against(
            Rules.TimeDiffers,
            Severity.Major,
            title,
            $"{(int)gap.Duration().TotalMinutes} minutes apart.",
            field.Key,
            step,
            $"{wrote:HH:mm}",
            $"{real:HH:mm}",
            [e]
        );
    }

    void CheckUnsavedWeighings()
    {
        foreach (var e in input.Events.Where(e => e.Type == EventTypes.WeightUnsaved))
            found.Add(
                new(
                    Rules.UnsavedWeighing,
                    Severity.Major,
                    Needs.Both,
                    "A weight settled but was never saved",
                    "Someone weighed it, read the number and took it off without saving.",
                    null,
                    e.Step,
                    "Nothing written",
                    $"{e.Value?.ToString("0.####", CultureInfo.InvariantCulture)} {e.Unit} at {TimeOf(e)}",
                    [RecordRef.Of(e)]
                )
            );
    }

    /// <summary>Is this sticker ours, for this sample, and in the right row? If not, its number proves nothing.</summary>
    Finding? WhatIsWrongWith(SheetSticker s, StepDef step, FieldDef field)
    {
        var name = s.Code is null ? "A square code we don't use" : $"Sticker {s.Code.Seq} from {s.Code.BoxId}";
        Finding Wrong(string rule, Severity severity, string title, string detail, string device, params RecordRef[] refs) =>
            new(rule, severity, Needs.Both, title, detail, field.Key, step.Key, name, device, refs);

        if (s.Record is null && s.Late)
            return Wrong(
                Rules.StickerUnknown,
                Severity.Critical,
                "The sticker's record hasn't arrived",
                "The box may still be offline. This clears by itself when the record comes in.",
                "No record yet"
            );
        if (s.Code is null || s.Record is not { } r || !s.Code.Fits(r))
            return Wrong(
                Rules.StickerUnknown,
                Severity.Critical,
                "This sticker didn't come from the box",
                "No signed record fits its code, so someone may have made it.",
                "No matching record"
            );
        if (r.SampleId != input.SampleId)
            return Wrong(
                Rules.StickerWrongSample,
                Severity.Critical,
                "The sticker belongs to another sample",
                $"It was printed for {r.SampleId}.",
                $"{Show(r, field)} for {r.SampleId}"
            );
        if (r.Step != step.Key || r.Type != step.EventType)
        {
            var its = method.Steps.FirstOrDefault(x => x.Key == r.Step)?.Label.ToLowerInvariant() ?? r.Step;
            return Wrong(
                Rules.StickerWrongRow,
                Severity.Major,
                "The sticker is in the wrong row",
                $"It was printed for \"{its}\".",
                Show(r, field),
                RecordRef.Of(r)
            );
        }
        return null;
    }

    // ---- Small helpers

    void OnPaper(string rule, Severity severity, string title, string detail, FieldDef field, string paper) =>
        found.Add(new(rule, severity, Needs.Paper, title, detail, field.Key, field.Step, paper, null, []));

    void Against(
        string rule,
        Severity severity,
        string title,
        string detail,
        string field,
        StepDef step,
        string paper,
        string device,
        IEnumerable<BoxEvent>? events = null
    ) => found.Add(new(rule, severity, Needs.Both, title, detail, field, step.Key, paper, device, [.. (events ?? []).Select(RecordRef.Of)]));

    int PrintsOf(BoxEvent e) => input.Events.Count(x => x.Type == EventTypes.Label && x.BoxId == e.BoxId && x.Value == e.Seq);

    /// <summary>
    /// A scale left on grams says 50.12 g where the sheet says 50.12 mg, so the unit has to fit as well as the number.
    /// And close isn't good enough when it turns a fail into a pass: 11 colonies on the photo, 10 on the sheet, and a limit of 10.
    /// </summary>
    bool Agrees(BoxEvent e, double written, FieldDef f) =>
        e.Value is { } v
        && Units.Convert(v, e.Unit, f.Unit) is { } same
        && Math.Abs(same - written) <= f.Tolerance + Rounding
        && (f.Key != method.ResultField || method.InLimit(same) == method.InLimit(written));

    string TimeOf(BoxEvent e) => input.ToLocal(e.At).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Shown in the device's own unit, because that is what it signed.</summary>
    static string Show(BoxEvent e, FieldDef f) => $"{(e.Value is { } v ? Fixed(v, f.Decimals) : "")} {e.Unit ?? f.Unit}".Trim();

    static string Fixed(double v, int decimals) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);

    static bool IsNumeric(FieldDef f) => f.Kind is FieldKind.Number or FieldKind.Count;

    static bool Same(string a, string b) => string.Equals(Squash(a), Squash(b), StringComparison.OrdinalIgnoreCase);

    static string Squash(string s) => new([.. s.Where(char.IsLetterOrDigit)]);

    /// <summary>Reads a written number, with or without its unit. Null when it isn't one.</summary>
    public static double? Number(string? s)
    {
        if (s is null)
            return null;
        if (s.Trim().ToLowerInvariant() is "nil" or "none" or "no growth")
            return 0;
        var kept = new string([.. s.Where(c => char.IsDigit(c) || c is '.' or '-')]);
        return double.TryParse(kept, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public static TimeOnly? ClockTime(string? s)
    {
        var clean = s?.Replace('.', ':').Replace(" ", "");
        return TimeOnly.TryParseExact(clean, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    }
}

using System.Globalization;

namespace Countersign.Core;

/// <summary>A reading somebody chose not to use, and why. The reading itself is never touched.</summary>
public sealed record SetAside(RecordRef Reading, string Reason, string By);

/// <summary>A number a person typed, because no machine could give it.</summary>
public sealed record TypedIn(string Step, double Value, string By);

public sealed record DirectInput(
    string SampleId,
    TestMethod Method,
    IReadOnlyList<BoxEvent> Events,
    IReadOnlyList<SetAside> NotUsed,
    IReadOnlyList<TypedIn> Typed,
    Func<long, DateTime> ToLocal
);

/// <param name="Used">The reading that counts, for each step that has one.</param>
/// <param name="Missing">The steps that still need a reading.</param>
public sealed record DirectResult(double? Result, IReadOnlyDictionary<string, BoxEvent> Used, IReadOnlyList<StepDef> Missing, List<Finding> Findings);

/// <summary>
/// Checks a test whose readings came straight from the machines, with no sheet of paper. Plain rules, like <see cref="Checker"/>:
/// the same readings always give the same answer.
/// </summary>
public sealed class DirectChecker
{
    readonly DirectInput input;
    readonly TestMethod method;
    readonly Dictionary<RecordRef, SetAside> notUsed;
    readonly Dictionary<string, BoxEvent> used = [];
    readonly List<Finding> found = [];

    public static DirectResult Check(DirectInput input) => new DirectChecker(input).Run();

    DirectChecker(DirectInput input)
    {
        this.input = input;
        method = input.Method;
        notUsed = input.NotUsed.GroupBy(x => x.Reading).ToDictionary(g => g.Key, g => g.Last());
    }

    DirectResult Run()
    {
        foreach (var step in method.Steps)
            if (ReadingsOf(step).LastOrDefault(e => !notUsed.ContainsKey(RecordRef.Of(e))) is { } last)
                used[step.Key] = last;
        var result = ResultWith(used);

        foreach (var step in method.Steps)
        {
            CheckScan(step);
            CheckLeftOut(step, result);
            CheckTyped(step);
            CheckPhoto(step);
        }
        CheckUnplaced();
        CheckResult(result);
        var missing = method.Steps.Where(s => s.EventType != EventTypes.Scan && !used.ContainsKey(s.Key) && TypedFor(s) is null).ToList();
        return new(result, used, missing, [.. found.OrderBy(f => f.Severity)]);
    }

    /// <summary>The readings of one step, oldest first. A weight nobody saved is a reading too: somebody saw it.</summary>
    IEnumerable<BoxEvent> ReadingsOf(StepDef step) =>
        input.Events.Where(e => e.Step == step.Key && e.Type == step.EventType && e.Type != EventTypes.Scan).OrderBy(e => e.At).ThenBy(e => e.Seq);

    IEnumerable<BoxEvent> UnsavedOf(StepDef step) =>
        step.EventType == EventTypes.Weight ? input.Events.Where(e => e.Step == step.Key && e.Type == EventTypes.WeightUnsaved) : [];

    TypedIn? TypedFor(StepDef step) => used.ContainsKey(step.Key) ? null : input.Typed.LastOrDefault(t => t.Step == step.Key);

    FieldDef? NumberOf(StepDef step) => method.Fields.FirstOrDefault(f => f.Step == step.Key && f.Kind is (FieldKind.Number or FieldKind.Count));

    /// <summary>What the test comes to with these readings. Null until every number it needs is there.</summary>
    double? ResultWith(IReadOnlyDictionary<string, BoxEvent> readings)
    {
        var numbers = new Dictionary<string, double>();
        foreach (var step in method.Steps)
        {
            if (NumberOf(step) is not { } field)
                continue;
            var value = readings.TryGetValue(step.Key, out var e)
                ? (e.Value is { } v ? Units.Convert(v, e.Unit, field.Unit) : null)
                : input.Typed.LastOrDefault(t => t.Step == step.Key)?.Value;
            if (value is { } n)
                numbers[field.Key] = n;
        }
        var raw =
            method.Calculate is { } sum ? sum(numbers)
            : numbers.TryGetValue(method.ResultField, out var r) ? r
            : null;
        return raw is { } x ? Math.Round(x, method.Field(method.ResultField).Decimals, MidpointRounding.AwayFromZero) : null;
    }

    void CheckScan(StepDef step)
    {
        if (step.EventType != EventTypes.Scan || input.Events.Any(e => e.Type == EventTypes.Scan && e.Step == step.Key))
            return;
        Add(
            Rules.NeverScanned,
            Severity.Major,
            "The sample was never scanned",
            "Nothing shows that this sample reached the bench. Ask where it was tested.",
            step,
            "No scan",
            []
        );
    }

    /// <summary>Every reading that doesn't count has to be explained, and one that would have failed the test is never a small matter.</summary>
    void CheckLeftOut(StepDef step, double? result)
    {
        foreach (var e in ReadingsOf(step).Concat(UnsavedOf(step)))
        {
            if (used.TryGetValue(step.Key, out var counts) && counts == e)
                continue;
            var why = notUsed.GetValueOrDefault(RecordRef.Of(e));
            var wouldFail =
                result is { } r
                && method.InLimit(r)
                && ResultWith(new Dictionary<string, BoxEvent>(used) { [step.Key] = e }) is { } other
                && !method.InLimit(other);
            var unsaved = e.Type == EventTypes.WeightUnsaved;
            var title = (why, wouldFail, unsaved) switch
            {
                (null, _, true) => "A weight was looked at and never saved",
                (null, _, _) => "A reading was left out and nobody said why",
                (_, true, _) => "The reading that was left out would have failed",
                _ => "A reading was not used, with a reason",
            };
            var detail =
                why is null ? "Ask the analyst what happened to it."
                : wouldFail ? $"With it, the result is outside the limit of {method.LimitText}. {why.By} gave the reason \"{why.Reason}\"."
                : $"{why.By} gave the reason \"{why.Reason}\".";
            Add(
                unsaved ? Rules.UnsavedWeighing : Rules.UnreportedRepeat,
                why is null || wouldFail ? Severity.Critical : Severity.Minor,
                title,
                detail,
                step,
                $"{Show(e, step)} at {input.ToLocal(e.At):HH:mm}",
                [e]
            );
        }
    }

    /// <summary>A machine spoke while this sample was on the bench, and the reading fits none of the test's steps.</summary>
    void CheckUnplaced()
    {
        string[] notReadings = [EventTypes.Scan, EventTypes.Label, EventTypes.PlateLabel];
        foreach (var e in input.Events.Where(e => !notReadings.Contains(e.Type) && !method.Steps.Any(s => s.Key == e.Step)))
        {
            var why = notUsed.GetValueOrDefault(RecordRef.Of(e));
            found.Add(
                new(
                    Rules.UnreportedRepeat,
                    why is null ? Severity.Critical : Severity.Minor,
                    Needs.Device,
                    "A reading came in that fits no step",
                    why is null ? "Ask the analyst what was being tested." : $"{why.By} gave the reason \"{why.Reason}\".",
                    null,
                    null,
                    null,
                    $"{e.Value?.ToString("0.####", CultureInfo.InvariantCulture) ?? "A file"} {e.Unit} at {input.ToLocal(e.At):HH:mm}".Trim(),
                    [RecordRef.Of(e)]
                )
            );
        }
    }

    void CheckTyped(StepDef step)
    {
        if (TypedFor(step) is not { } t)
            return;
        Add(
            Rules.TypedByHand,
            Severity.Major,
            "This number was typed by hand",
            $"{t.By} typed it. No machine can confirm it.",
            step,
            $"{Number(t.Value, NumberOf(step)?.Decimals ?? 2)} {step.Unit}".Trim(),
            []
        );
    }

    void CheckPhoto(StepDef step)
    {
        if (step.EventType == EventTypes.Photo && used.TryGetValue(step.Key, out var e) && e.Value is null)
            Add(
                Rules.PhotoUnclear,
                Severity.Major,
                "The photo doesn't show a whole plate",
                "Nothing could be counted. Look at the photo, or take it again.",
                step,
                "No count",
                [e]
            );
    }

    void CheckResult(double? result)
    {
        if (result is not { } r || method.InLimit(r))
            return;
        var field = method.Field(method.ResultField);
        found.Add(
            new(
                Rules.OutsideLimit,
                Severity.Critical,
                Needs.Device,
                "The result is outside the limit",
                $"The limit is {method.LimitText}.",
                field.Key,
                field.Step,
                null,
                $"{Number(r, field.Decimals)} {field.Unit}".Trim(),
                field.Step is { } s && used.TryGetValue(s, out var e) ? [RecordRef.Of(e)] : []
            )
        );
    }

    void Add(string rule, Severity severity, string title, string detail, StepDef step, string device, BoxEvent[] events) =>
        found.Add(new(rule, severity, Needs.Device, title, detail, NumberOf(step)?.Key, step.Key, null, device, [.. events.Select(RecordRef.Of)]));

    string Show(BoxEvent e, StepDef step) => e.Value is { } v ? $"{Number(v, NumberOf(step)?.Decimals ?? 2)} {e.Unit}".Trim() : "A photo with no count";

    static string Number(double v, int decimals) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);
}

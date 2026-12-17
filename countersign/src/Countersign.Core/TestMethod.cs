namespace Countersign.Core;

public enum FieldKind
{
    Number,
    Count,
    Time,
    Code,
    Person,
    Text,
}

/// <summary>One box on the printed lab sheet.</summary>
/// <param name="Step">The bench step that should prove this entry, if a device can.</param>
/// <param name="Tolerance">How far the written number may sit from the device's number.</param>
public sealed record FieldDef(
    string Key,
    string Label,
    FieldKind Kind,
    string? Unit = null,
    int Decimals = 0,
    string? Step = null,
    double Tolerance = 0,
    bool Required = true
);

/// <summary>One thing the analyst does at the bench.</summary>
/// <param name="Typical">A normal value, used only to set up the practice bench.</param>
public sealed record StepDef(string Key, string Label, string EventType, string? Unit, string Help, double Typical = 0);

/// <summary>
/// A lab test described as data. Adding a test means adding one of these, not new code:
/// the sheet layout, the bench steps and the checks are all read from it.
/// </summary>
public sealed record TestMethod(
    string Id,
    string Name,
    string Plain,
    string ResultField,
    double? Low,
    double? High,
    string ResultUnit,
    StepDef[] Steps,
    FieldDef[] Fields,
    Func<IReadOnlyDictionary<string, double>, double?>? Calculate = null,
    string? Formula = null
)
{
    public FieldDef Field(string key) => Fields.First(f => f.Key == key);

    public StepDef Step(string key) => Steps.First(s => s.Key == key);

    public bool InLimit(double v) => (Low is null || v >= Low) && (High is null || v <= High);

    public string LimitText =>
        (Low, High) switch
        {
            ({ } l, { } h) => $"{l} to {h} {ResultUnit}",
            (null, { } h) => $"no more than {h} {ResultUnit}",
            ({ } l, null) => $"at least {l} {ResultUnit}",
            _ => "no limit",
        };
}

/// <summary>Ordinary reasons an honest person repeats work or writes by hand. The bench offers them, and the reader expects them.</summary>
public static class Reasons
{
    public static readonly string[] All = ["Spilled and weighed again", "Power cut", "Fan shook the scale", "Printer out of labels"];
}

public static class Methods
{
    static readonly FieldDef[] Common =
    [
        new("analyst", "Done by", FieldKind.Person),
        new("checker", "Checked by", FieldKind.Person),
        new("remarks", "Remarks", FieldKind.Text, Required: false),
    ];

    static readonly FieldDef Sample = new("sample", "Sample code", FieldKind.Code, Step: "scan");

    public static readonly TestMethod Strength = new(
        "strength",
        "Strength test",
        "Does each tablet hold the right amount of medicine?",
        "result",
        98.0,
        102.0,
        "%",
        [
            new("scan", "Scan the sample", EventTypes.Scan, null, "Proves the sample reached the bench."),
            new("std", "Weigh the standard", EventTypes.Weight, "mg", "A known pure powder to compare against.", 50.12),
            new("smp", "Weigh the sample", EventTypes.Weight, "mg", "Crushed tablet powder.", 250.35),
            new("run", "Run the lab machine", EventTypes.Run, "%", "The machine measures the medicine inside.", 99.6),
        ],
        [
            Sample,
            new("std", "Standard weight", FieldKind.Number, "mg", 2, "std", 0.005),
            new("std_time", "Time", FieldKind.Time, Step: "std"),
            new("smp", "Sample weight", FieldKind.Number, "mg", 2, "smp", 0.005),
            new("smp_time", "Time", FieldKind.Time, Step: "smp"),
            new("result", "Strength found", FieldKind.Number, "%", 1, "run", 0.05),
            new("result_time", "Time", FieldKind.Time, Step: "run"),
            .. Common,
        ]
    );

    public static readonly TestMethod Germs = new(
        "germs",
        "Germ count",
        "Did anything grow on the plate after days of warmth?",
        "result",
        null,
        10,
        "colonies",
        [
            new("scan", "Scan the plate label", EventTypes.Scan, null, "Proves this plate was collected."),
            new("plate", "Photograph the plate", EventTypes.Photo, "colonies", "The box stamps the photo with its own clock.", 3),
        ],
        [
            Sample,
            new("result", "Colonies counted", FieldKind.Count, "colonies", 0, "plate", 1),
            new("result_time", "Time", FieldKind.Time, Step: "plate"),
            .. Common,
        ]
    );

    public static readonly TestMethod Water = new(
        "water",
        "Water content",
        "How much weight is lost when the powder is dried?",
        "result",
        null,
        3.0,
        "%",
        [
            new("scan", "Scan the sample", EventTypes.Scan, null, "Proves the sample reached the bench."),
            new("before", "Weigh before drying", EventTypes.Weight, "g", "Powder straight from the batch.", 2.0150),
            new("after", "Weigh after drying", EventTypes.Weight, "g", "The same powder, dried.", 1.9725),
        ],
        [
            Sample,
            new("before", "Weight before", FieldKind.Number, "g", 4, "before", 0.00005),
            new("before_time", "Time", FieldKind.Time, Step: "before"),
            new("after", "Weight after", FieldKind.Number, "g", 4, "after", 0.00005),
            new("after_time", "Time", FieldKind.Time, Step: "after"),
            new("result", "Water lost", FieldKind.Number, "%", 2),
            .. Common,
        ],
        v => v.TryGetValue("before", out var b) && v.TryGetValue("after", out var a) && b > 0 ? (b - a) / b * 100 : null,
        "(before - after) / before x 100"
    );

    public static readonly TestMethod[] All = [Strength, Germs, Water];

    public static TestMethod Get(string id) => All.First(m => m.Id == id);
}

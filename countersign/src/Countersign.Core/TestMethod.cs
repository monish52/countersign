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
/// <param name="Machine">What gives the reading, in words.</param>
/// <param name="IfMissing">For a scan or a label: what it means when there is none.</param>
/// <param name="AnyOrder">It may be done before the step above it.</param>
public sealed record StepDef(
    string Key,
    string Label,
    string EventType,
    string? Unit,
    string Help,
    double Typical = 0,
    string? Machine = null,
    MissingScan? IfMissing = null,
    bool AnyOrder = false
);

public sealed record MissingScan(Severity Severity, string Title, string Detail);

/// <summary>A plate has to be kept warm for long enough, at the right heat, before anybody counts it.</summary>
/// <param name="From">The scan into the incubator.</param>
/// <param name="Until">The photo that ends it.</param>
public sealed record Warming(string From, string Until, int MinHours, double Low, double High);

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
    string? Formula = null,
    Warming? Warming = null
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
            new("smp", "Weigh the sample", EventTypes.Weight, "mg", "Crushed tablet powder.", 250.35, AnyOrder: true),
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

    // ---- Tests made for direct reading. The paper form has no layout for these, so they can't be kept on paper.

    public static readonly TestMethod AirPlate = new(
        "air-plate",
        "Room air check",
        "Are there germs in the air of this room?",
        "result",
        null,
        10,
        "in 1,000 litres",
        [
            new(
                "label",
                "Print the plate's label",
                EventTypes.PlateLabel,
                null,
                "Gives the plate a number, so it is expected back.",
                IfMissing: new(Severity.Major, "This plate has no printed label", "Its number didn't come from the box. Ask where it came from.")
            ),
            new(
                "collect",
                "Scan the plate in the room",
                EventTypes.Scan,
                null,
                "Shows that the plate was really there.",
                IfMissing: new(
                    Severity.Critical,
                    "This plate was never collected",
                    "Nobody scanned it in the room. Ask who had it, and where the count came from."
                )
            ),
            new("air", "Draw the air", EventTypes.Run, "L", "The air sampler pulls air onto the plate and reports how much.", 1000, "Air sampler"),
            new(
                "warm",
                "Scan it into the incubator",
                EventTypes.Scan,
                null,
                "Germs need two days of warmth before they can be seen.",
                IfMissing: new(Severity.Critical, "This plate never went into the incubator", "Nobody scanned it in, so nothing could have grown as it should.")
            ),
            new("plate", "Photograph the plate", EventTypes.Photo, "spots", "The camera counts the spots, and you check the count.", 3, "Plate camera"),
        ],
        [
            new("air", "Air drawn", FieldKind.Number, "L", 0, "air"),
            new("count", "Spots counted", FieldKind.Count, "spots", 0, "plate"),
            new("result", "Spots in 1,000 litres", FieldKind.Number, "in 1,000 litres", 0),
        ],
        v => v.TryGetValue("count", out var n) && v.TryGetValue("air", out var litres) && litres > 0 ? n / litres * 1000 : null,
        "spots / litres of air x 1,000",
        new("warm", "plate", 48, 30, 35)
    );

    public static readonly TestMethod Leak = new(
        "leak",
        "Glove leak test",
        "Is there a hole in this glove?",
        "result",
        null,
        20,
        "Pa",
        [
            new("scan", "Scan the glove's tag", EventTypes.Scan, null, "Shows which glove was tested."),
            new(
                "report",
                "Run the leak tester",
                EventTypes.File,
                "Pa",
                "It blows the glove up and measures how much pressure is lost.",
                12,
                "Glove leak tester"
            ),
        ],
        [new("result", "Pressure lost", FieldKind.Number, "Pa", 1, "report")]
    );

    public static readonly TestMethod Acidity = new(
        "acidity",
        "Acidity",
        "Is this syrup as acidic as it should be?",
        "result",
        4.5,
        5.5,
        "pH",
        [
            new("scan", "Scan the sample", EventTypes.Scan, null, "Shows that the sample reached the bench."),
            new("acidity", "Dip the probe", EventTypes.Value, "pH", "The meter sends its reading by itself once it is steady.", 5.02, "pH meter"),
        ],
        [new("result", "Acidity", FieldKind.Number, "pH", 2, "acidity")]
    );

    public static readonly TestMethod Purity = new(
        "purity",
        "Water purity",
        "Is the water clean enough to make medicine with?",
        "result",
        null,
        1.3,
        "uS/cm",
        [
            new("scan", "Scan the sample", EventTypes.Scan, null, "Shows that the sample reached the bench."),
            new(
                "display",
                "Photograph the meter",
                EventTypes.Display,
                "uS/cm",
                "This meter has no way out, so the camera reads its display and you check it.",
                0.84,
                "Conductivity meter"
            ),
        ],
        [new("result", "Conductivity", FieldKind.Number, "uS/cm", 2, "display")]
    );

    /// <summary>The tests the printed paper form can hold.</summary>
    public static readonly TestMethod[] OnPaper = [Strength, Germs, Water];

    public static readonly TestMethod[] All = [AirPlate, Leak, Acidity, Purity, Water, Strength, Germs];

    public static TestMethod Get(string id) => All.First(m => m.Id == id);
}

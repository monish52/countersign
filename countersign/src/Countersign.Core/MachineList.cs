namespace Countersign.Core;

public enum WayIn
{
    Port,
    File,
    Camera,
}

/// <param name="QuietAfterHours">How long it may say nothing before somebody should look. Zero for a machine that only speaks when it is used.</param>
public sealed record MachineModel(string Id, string Name, WayIn WayIn, string What, int QuietAfterHours = 0);

/// <summary>The machines Countersign can read today. The list grows one tested machine at a time.</summary>
public static class MachineList
{
    public const string Incubator = "IN-01";

    public static readonly MachineModel[] All =
    [
        new("SC-01", "Scale", WayIn.Port, "Weight"),
        new("PH-01", "pH meter", WayIn.Port, "Acidity"),
        new("AS-01", "Air sampler", WayIn.Port, "How much air was drawn"),
        new(Incubator, "Incubator", WayIn.Port, "Temperature", 12),
        new("HPLC-01", "HPLC", WayIn.File, "Medicine strength"),
        new("LT-01", "Glove leak tester", WayIn.File, "Pressure lost"),
        new("CAM-01", "Plate camera", WayIn.Camera, "Spots on a plate"),
        new("CM-01", "Conductivity meter", WayIn.Camera, "Water purity, read from its display"),
    ];

    public static MachineModel Get(string id) => All.FirstOrDefault(m => m.Id == id) ?? new(id, id, WayIn.Port, "Unknown");
}

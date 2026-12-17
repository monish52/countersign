namespace Countersign.Core;

/// <summary>The weight units a lab scale can be switched between.</summary>
public static class Units
{
    static readonly Dictionary<string, double> Milligrams = new()
    {
        ["mg"] = 1,
        ["g"] = 1_000,
        ["kg"] = 1_000_000,
    };

    /// <summary>Null when the two units can't be compared, such as mg and %. A record with no unit is taken to be in the one asked for.</summary>
    public static double? Convert(double value, string? from, string? to) =>
        from is null || to is null || from == to ? value
        : Milligrams.TryGetValue(from, out var f) && Milligrams.TryGetValue(to, out var t) ? value * f / t
        : null;
}

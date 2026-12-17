using System.Globalization;
using System.Text.RegularExpressions;

namespace Countersign.Core;

public sealed record ScaleLine(bool Stable, double Value, string Unit);

/// <summary>
/// Reads the text lines a lab scale sends down its serial cable. This is the published MT-SICS
/// format used by Mettler-Toledo scales: "S S     50.12 mg" is settled, "S D     50.09 mg" is still moving.
/// The practice scale sends the same text, so a real scale needs a cable and no new code here.
/// </summary>
public static partial class ScaleProtocol
{
    [GeneratedRegex(@"^S\s+(?<state>[SD])\s+(?<value>-?\d+(\.\d+)?)\s+(?<unit>\w+)\s*$")]
    private static partial Regex Line();

    public static ScaleLine? Parse(string line)
    {
        var m = Line().Match(line);
        return m.Success
            ? new(m.Groups["state"].Value == "S", double.Parse(m.Groups["value"].Value, CultureInfo.InvariantCulture), m.Groups["unit"].Value)
            : null;
    }

    public static string Format(bool stable, double value, string unit, int decimals) =>
        $"S {(stable ? 'S' : 'D')} {value.ToString("F" + decimals, CultureInfo.InvariantCulture), 10} {unit}";
}

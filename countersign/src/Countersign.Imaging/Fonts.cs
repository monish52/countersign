using SkiaSharp;

namespace Countersign.Imaging;

/// <summary>
/// The fonts are built into the program, so a sheet looks the same on every machine. With fonts borrowed from Windows,
/// a Linux server would draw empty sheets and the reader would report every entry as blank. All are under the SIL Open Font Licence.
/// </summary>
public static class Fonts
{
    public static readonly SKTypeface Print = Load("IBMPlexSans"),
        Mono = Load("IBMPlexMono");

    /// <summary>Two people's handwriting.</summary>
    public static readonly SKTypeface[] Hands = [Load("Kalam"), Load("PatrickHand")];

    static SKTypeface Load(string name)
    {
        using var file = typeof(Fonts).Assembly.GetManifestResourceStream($"{name}.ttf")
            ?? throw new FileNotFoundException($"The font {name} is missing from the program.");
        using var data = SKData.Create(file);
        return SKTypeface.FromData(data) ?? throw new InvalidDataException($"The font {name} can't be read.");
    }
}

using System.Globalization;

namespace Countersign.Core;

/// <summary>
/// What the square code on a printed sticker says. It names one signed record and carries the start of that record's
/// fingerprint. The weight itself is never trusted from the sticker: it is looked up in the signed record.
/// </summary>
public sealed record StickerCode(string BoxId, long Seq, string Mark, int Print)
{
    const string Version = "CS1";

    public static StickerCode For(BoxEvent e, int print) => new(e.BoxId, e.Seq, MarkOf(e), print);

    public bool Fits(BoxEvent e) => e.BoxId == BoxId && e.Seq == Seq && MarkOf(e) == Mark;

    /// <summary>Capitals, digits and colons only, which keeps the printed square small.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Version}:{BoxId}:{Seq}:{Mark}:{Print}");

    public static StickerCode? Parse(string? text) =>
        text?.Split(':') is [Version, { Length: > 0 } box, var seq, { Length: 12 } mark, var print]
        && long.TryParse(seq, NumberStyles.None, CultureInfo.InvariantCulture, out var s)
        && int.TryParse(print, NumberStyles.None, CultureInfo.InvariantCulture, out var p)
            ? new(box, s, mark, p)
            : null;

    static string MarkOf(BoxEvent e) => e.Hash.Length < 12 ? e.Hash.ToUpperInvariant() : e.Hash[..12].ToUpperInvariant();
}

/// <summary>A sticker found on a sheet.</summary>
/// <param name="Code">Null when the square isn't one of ours.</param>
/// <param name="Record">The signed record it names, if we hold one.</param>
/// <param name="Signed">Whether a pen signature runs across the sticker's edge and onto the paper. Null when the picture can't tell us.</param>
/// <param name="Late">The box has a higher number than we have received, so the record may still be on its way.</param>
public sealed record SheetSticker(string Field, StickerCode? Code, BoxEvent? Record, bool Late = false, bool? Signed = null);

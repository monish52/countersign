namespace Countersign.Core;

public enum Severity
{
    Critical,
    Major,
    Minor,
}

/// <summary>What it takes to see a problem: the paper alone, or paper and devices side by side.</summary>
public enum Needs
{
    Paper,
    Both,
    Device,
}

/// <summary>Every kind of problem Countersign can raise. These names are stored, so changing one needs a migration.</summary>
public static class Rules
{
    // Seen on the sheet
    public const string BlankEntry = "BLANK_ENTRY",
        UnreadableEntry = "UNREADABLE_ENTRY",
        SignatureMissing = "SIGNATURE_MISSING",
        SamePerson = "SAME_PERSON",
        WrongSample = "WRONG_SAMPLE",
        SumIsWrong = "SUM_IS_WRONG",
        OutsideLimit = "OUTSIDE_LIMIT",
        TooPerfect = "TOO_PERFECT";

    // Seen by comparing the sheet with the devices
    public const string NeverScanned = "NEVER_SCANNED",
        NoProof = "NO_PROOF",
        PhotoUnclear = "PHOTO_UNCLEAR",
        ValueDiffers = "VALUE_DIFFERS",
        TimeDiffers = "TIME_DIFFERS",
        UnreportedRepeat = "UNREPORTED_REPEAT",
        UnsavedWeighing = "UNSAVED_WEIGHING",
        TypedByHand = "TYPED_BY_HAND",
        NoResult = "NO_RESULT";

    // Seen by following a plate from its label to its count
    public const string WrongOrder = "WRONG_ORDER",
        CountedTooSoon = "COUNTED_TOO_SOON",
        IncubatorOutOfRange = "INCUBATOR_OUT_OF_RANGE",
        IncubatorNotWatched = "INCUBATOR_NOT_WATCHED";

    // Stickers
    public const string StickerUnknown = "STICKER_UNKNOWN",
        StickerWrongSample = "STICKER_WRONG_SAMPLE",
        StickerWrongRow = "STICKER_WRONG_ROW",
        StickerUnsigned = "STICKER_UNSIGNED",
        StickerReprinted = "STICKER_REPRINTED",
        StickerLeftOff = "STICKER_LEFT_OFF";

    // Seen by looking at the whole history, not one sheet
    public const string RecordChanged = "RECORD_CHANGED",
        SheetReplaced = "SHEET_REPLACED",
        LateRecord = "LATE_RECORD",
        OtherTest = "OTHER_TEST";
}

/// <summary>Names one signed record. Every box counts from 1, so the number alone isn't enough.</summary>
public readonly record struct RecordRef(string BoxId, long Seq)
{
    public static RecordRef Of(BoxEvent e) => new(e.BoxId, e.Seq);

    public override string ToString() => $"{BoxId}:{Seq}";
}

/// <summary>One thing that doesn't add up.</summary>
/// <param name="Field">The entry on the sheet it is about, if it is about one.</param>
/// <param name="Step">The bench step it is about, if it is about one.</param>
/// <param name="Paper">What the sheet says.</param>
/// <param name="Device">What the device recorded.</param>
/// <param name="Events">The signed records behind it.</param>
public sealed record Finding(
    string Rule,
    Severity Severity,
    Needs Needs,
    string Title,
    string Detail,
    string? Field,
    string? Step,
    string? Paper,
    string? Device,
    RecordRef[] Events
);

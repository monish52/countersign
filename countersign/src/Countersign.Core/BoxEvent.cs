using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Countersign.Core;

public static class EventTypes
{
    public const string Scan = "scan"; // a sample label was scanned
    public const string Weight = "weight"; // a settled weight was saved
    public const string WeightUnsaved = "weight_unsaved"; // a weight settled, then was taken off without being saved
    public const string Photo = "photo"; // a timed photo was taken
    public const string Run = "run"; // a lab machine finished a run
    public const string Value = "value"; // a number a machine sent by itself, such as the acidity
    public const string File = "file"; // a results file a machine saved. The file is kept with the record
    public const string Display = "display"; // a number read from a photo of a machine's display
    public const string Temperature = "temperature"; // from an incubator. It belongs to no sample
    public const string PlateLabel = "plate_label"; // a numbered label was printed for a new plate
    public const string Label = "label"; // a sticker was printed. Value is the record it shows, Unit is which print it was
}

/// <summary>
/// One thing a bench box saw. Each event carries the hash of the one before it, so removing
/// or editing an event breaks every event after it. The signature is made with a key that
/// never leaves the box.
/// </summary>
public sealed class BoxEvent
{
    public string BoxId { get; set; } = "";
    public long Seq { get; set; }
    public string Type { get; set; } = "";
    public long At { get; set; } // Unix milliseconds, from the box clock
    public string? SampleId { get; set; }
    public string? Step { get; set; }
    public double? Value { get; set; }
    public string? Unit { get; set; }
    public string? PhotoSha { get; set; } // SHA-256 of the photo or file kept with the record, so it can't be swapped later
    public string? Machine { get; set; } // which machine it came from. Records made before machines had names have none
    public string PrevHash { get; set; } = EventChain.Start;
    public string Hash { get; set; } = "";
    public string Signature { get; set; } = "";
}

public static class EventChain
{
    public const string Start = "start";
    public const char Separator = '|';

    /// <summary>
    /// The exact text that is hashed and signed. Changing this format needs a new version prefix, so that old signatures still fit:
    /// v2 is v1 with the machine's name at the end.
    /// </summary>
    public static string Canonical(BoxEvent e) => e.Machine is null ? Text("v1", e) : Text("v2", e) + Separator + e.Machine;

    static string Text(string version, BoxEvent e) =>
        string.Join(
            Separator,
            version,
            e.BoxId,
            e.Seq.ToString(CultureInfo.InvariantCulture),
            e.Type,
            e.At.ToString(CultureInfo.InvariantCulture),
            e.SampleId ?? "",
            e.Step ?? "",
            e.Value?.ToString("0.######", CultureInfo.InvariantCulture) ?? "",
            e.Unit ?? "",
            e.PhotoSha ?? "",
            e.PrevHash
        );

    public static string HashOf(BoxEvent e) => Sha(Encoding.UTF8.GetBytes(Canonical(e)));

    public static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static void Seal(BoxEvent e, ECDsa privateKey)
    {
        e.Hash = HashOf(e);
        e.Signature = Convert.ToBase64String(privateKey.SignData(Encoding.UTF8.GetBytes(Canonical(e)), HashAlgorithmName.SHA256));
    }

    public static bool SignatureFits(BoxEvent e, ECDsa publicKey)
    {
        Span<byte> sig = new byte[128];
        if (e.Signature is null || !Convert.TryFromBase64String(e.Signature, sig, out var n))
            return false;
        return publicKey.VerifyData(Encoding.UTF8.GetBytes(Canonical(e)), sig[..n], HashAlgorithmName.SHA256);
    }

    /// <summary>The record is exactly what the box signed.</summary>
    public static bool IsGenuine(BoxEvent e, ECDsa publicKey) => HashOf(e) == e.Hash && SignatureFits(e, publicKey);

    /// <summary>Walks a box's whole log and reports everything that no longer adds up.</summary>
    public static List<ChainProblem> Verify(IEnumerable<BoxEvent> ordered, ECDsa publicKey)
    {
        var problems = new List<ChainProblem>();
        long expected = 1;
        var prev = Start;
        foreach (var e in ordered)
        {
            if (e.Seq > expected)
                problems.Add(new(ChainProblemKind.Missing, expected, e.SampleId, $"Records {expected} to {e.Seq - 1} are gone. A box never skips a number."));
            else if (e.PrevHash != prev)
                problems.Add(new(ChainProblemKind.Broken, e.Seq, e.SampleId, $"Record {e.Seq} no longer links to the one before it."));
            if (!IsGenuine(e, publicKey))
                problems.Add(new(ChainProblemKind.Edited, e.Seq, e.SampleId, $"Record {e.Seq} was changed after the box signed it."));
            expected = e.Seq + 1;
            prev = e.Hash;
        }
        return problems;
    }
}

public enum ChainProblemKind
{
    Missing,
    Broken,
    Edited,
}

public sealed record ChainProblem(ChainProblemKind Kind, long Seq, string? SampleId, string Detail);

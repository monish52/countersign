using System.Security.Cryptography;

namespace Countersign.Core;

/// <summary>A box's own numbered, signed log. The key stays inside: nothing here hands it out.</summary>
public sealed class BoxLog(string boxId, ECDsa key, long lastSeq = 0, string lastHash = EventChain.Start)
{
    const int MostLetters = 60;

    public long LastSeq { get; private set; } = lastSeq;
    public string LastHash { get; private set; } = lastHash;

    /// <summary>
    /// Adds one signed record. The signed text is split by "|", so a name holding that sign could be read two ways.
    /// Refusing it here keeps the text unambiguous for good.
    /// </summary>
    public BoxEvent Record(
        string type,
        long at,
        string? sampleId,
        string? step,
        double? value = null,
        string? unit = null,
        string? photoSha = null,
        string? machine = null
    )
    {
        if (new[] { type, sampleId, step, unit, photoSha, machine }.Any(x => x?.Contains(EventChain.Separator) == true))
            throw new ArgumentException($"A record can't contain \"{EventChain.Separator}\".");
        // The server stores these words. A record it can't store would be sent again for ever, with every later one stuck behind it.
        if (new[] { type, sampleId, step, unit, machine }.Any(x => x?.Length > MostLetters || x?.Any(char.IsControl) == true))
            throw new ArgumentException($"Each name in a record must be plain text of at most {MostLetters} letters.");
        if (value is { } v && !double.IsFinite(v))
            throw new ArgumentException("A reading has to be a real number.");
        var e = new BoxEvent
        {
            BoxId = boxId,
            Seq = LastSeq + 1,
            Type = type,
            At = at,
            SampleId = sampleId,
            Step = step,
            Value = value,
            Unit = unit,
            PhotoSha = photoSha,
            Machine = machine,
            PrevHash = LastHash,
        };
        EventChain.Seal(e, key);
        (LastSeq, LastHash) = (e.Seq, e.Hash);
        return e;
    }
}

namespace Countersign.Core;

// What a box and the server say to each other.

public sealed record PhotoUpload(string Sha, byte[] Bytes);

public sealed record Delivery(string BoxId, List<BoxEvent>? Events, List<PhotoUpload>? Photos);

/// <param name="AcceptedUpTo">The newest record the server holds. The box forgets everything up to here.</param>
/// <param name="Problem">Why the next record was refused, if it was.</param>
public sealed record Receipt(long AcceptedUpTo, string? Problem);

/// <summary>Where the server thinks a box's log ends.</summary>
/// <param name="LastHeat">When this box last sent the incubator's temperature.</param>
public sealed record Head(long LastSeq, string LastHash, string Status, long? LastHeat = null);

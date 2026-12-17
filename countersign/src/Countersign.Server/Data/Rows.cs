namespace Countersign.Server;

// One class for each table. Dapper fills them by column name.

public sealed class UserRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string Title { get; set; } = "";
    public string PinHash { get; set; } = "";
    public string Salt { get; set; } = "";
    public int PinRounds { get; set; }
    public int FailedPins { get; set; }
    public long? LockedUntil { get; set; }
}

public sealed class BoxRow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Place { get; set; } = "";
    public string? PublicKey { get; set; }
    public string? EnrolCode { get; set; }
    public string Status { get; set; } = "";
    public long LastSeq { get; set; }
    public string LastHash { get; set; } = "";
    public long? LastSeen { get; set; }
}

public sealed class SampleRow
{
    public string Id { get; set; } = "";
    public string Product { get; set; } = "";
    public string Batch { get; set; } = "";
    public string MethodId { get; set; } = "";
    public string AnalystId { get; set; } = "";
    public string Status { get; set; } = "";
    public long CreatedAt { get; set; }
    public string? DecidedBy { get; set; }
    public long? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public bool OnPaper { get; set; }
    public string? FinishedBy { get; set; }
    public long? FinishedAt { get; set; }
    public double? Result { get; set; }
    public bool SignedOff => Status is "approved" or "rejected";
}

public sealed class SheetRow
{
    public long Id { get; set; }
    public string SampleId { get; set; } = "";
    public string Mime { get; set; } = "";
    public string Sha { get; set; } = "";
    public string Reader { get; set; } = "";
    public long ReadMs { get; set; }
    public string? ReplacedProblems { get; set; }
    public string UploadedBy { get; set; } = "";
    public long UploadedAt { get; set; }
}

public sealed class EntryRow
{
    public string Key { get; set; } = "";
    public string? ReadValue { get; set; }
    public string? Value { get; set; }
    public double Confidence { get; set; }
    public string? Box { get; set; }
    public string? ConfirmedBy { get; set; }
    public bool NeedsPerson => Confidence < Lab.SureEnough && ConfirmedBy is null;
}

/// <summary>A reading somebody chose not to use.</summary>
public sealed class MarkRow
{
    public string BoxId { get; set; } = "";
    public long Seq { get; set; }
    public string Reason { get; set; } = "";
    public string SetBy { get; set; } = "";
    public long SetAt { get; set; }
}

public sealed class TypedRow
{
    public string Step { get; set; } = "";
    public double Value { get; set; }
    public string TypedBy { get; set; } = "";
    public long TypedAt { get; set; }
}

public sealed class StickerRow
{
    public string Field { get; set; } = "";
    public string Code { get; set; } = "";
    public bool? Signed { get; set; }
}

/// <summary>Seqs names the signed records behind the problem, as "BOX-01:12,BOX-01:13".</summary>
public sealed class FindingRow
{
    public long Id { get; set; }
    public string SampleId { get; set; } = "";
    public string Identity { get; set; } = "";
    public string Rule { get; set; } = "";
    public string Severity { get; set; } = "";
    public string Needs { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Field { get; set; }
    public string? Step { get; set; }
    public string? Paper { get; set; }
    public string? Device { get; set; }
    public string Seqs { get; set; } = "";
    public string Status { get; set; } = "";
    public long RaisedAt { get; set; }
    public string? DecidedBy { get; set; }
    public long? DecidedAt { get; set; }
    public string? Reason { get; set; }
}

public sealed class AuditRow
{
    public long Seq { get; set; }
    public long At { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Detail { get; set; } = "";
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";
}

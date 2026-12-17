using Countersign.Core;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>Lookups that more than one part of the server needs. Each takes the open connection, so it joins the caller's transaction.</summary>
public static class Store
{
    public static SampleRow Sample(NpgsqlConnection c, string id) =>
        c.QueryFirstOrDefault<SampleRow>("SELECT * FROM samples WHERE id = @id", new { id }) ?? throw new NotHere($"There is no sample {id}.");

    /// <summary>Everything but the picture, which is large and has its own address.</summary>
    public static SheetRow? LatestSheet(NpgsqlConnection c, string sampleId) =>
        c.QueryFirstOrDefault<SheetRow>(
            "SELECT id, sampleId, mime, sha, reader, readMs, uploadedBy, uploadedAt, replacedProblems FROM sheets WHERE sampleId = @sampleId ORDER BY id DESC LIMIT 1",
            new { sampleId }
        );

    public static List<EntryRow> Entries(NpgsqlConnection c, long sheetId) =>
        [.. c.Query<EntryRow>("SELECT * FROM entries WHERE sheetId = @sheetId", new { sheetId })];

    public static List<BoxEvent> EventsOf(NpgsqlConnection c, string sampleId) =>
        [.. c.Query<BoxEvent>("SELECT * FROM events WHERE sampleId = @sampleId ORDER BY at, boxId, seq", new { sampleId })];

    /// <summary>The camera signs the photo, not a number. The count is read from that photo, after the signature was checked.</summary>
    public static List<BoxEvent> Counted(NpgsqlConnection c, List<BoxEvent> events)
    {
        foreach (var e in events.Where(e => e.Type == EventTypes.Photo && e.PhotoSha is not null))
            e.Value = c.QueryFirstOrDefault<double?>("SELECT colonies FROM photos WHERE sha = @PhotoSha AND plateFound", new { e.PhotoSha });
        return events;
    }

    public static FindingRow Finding(NpgsqlConnection c, long id) =>
        c.QueryFirstOrDefault<FindingRow>("SELECT * FROM findings WHERE id = @id", new { id }) ?? throw new NotHere("That problem no longer exists.");

    public static string NameOf(NpgsqlConnection c, string userId) =>
        c.ExecuteScalar<string>("SELECT name FROM users WHERE id = @userId", new { userId }) ?? userId;

    public static BoxRow Box(NpgsqlConnection c, string id) =>
        c.QueryFirstOrDefault<BoxRow>("SELECT * FROM boxes WHERE id = @id", new { id }) ?? throw new NotHere("Unknown box.");
}

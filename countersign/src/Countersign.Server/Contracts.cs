using System.Text.Json;
using Countersign.Core;
using Countersign.Imaging;
using Dapper;
using Npgsql;

namespace Countersign.Server;

// ---- What the screens and boxes send

public sealed record SignIn(string? UserId, string? Pin);

public sealed record Enrol(string? BoxId, string? Code, string? PublicKey);

public sealed record NewSample(string? Product, string? Batch, string? MethodId);

public sealed record DrawSheet(Dictionary<string, string?>? Values, int Seed, string? Smudge, Dictionary<string, StickerFace>? Stickers);

public sealed record EntryFix(string? Value);

/// <param name="SheetId">For a whole sample: the sheet on screen when the person signed.</param>
public sealed record Decision(bool Yes, string? Note, string? Pin, long? SheetId);

public sealed record NewBox(string? Name, string? Place);

public sealed record SwitchBox(bool On);

public sealed record EditRecord(string? BoxId, long Seq, double? Value, bool Delete);

// ---- What the screens receive

public sealed class SampleLine
{
    public string Id { get; set; } = "";
    public string Product { get; set; } = "";
    public string Batch { get; set; } = "";
    public string MethodId { get; set; } = "";
    public string Status { get; set; } = "";
    public long CreatedAt { get; set; }
    public long? DecidedAt { get; set; }
    public string? DecidedBy { get; set; }
    public string Analyst { get; set; } = "";
    public int OpenCount { get; set; }
    public int ConfirmedCount { get; set; }
    public int EventCount { get; set; }
}

public sealed class FindingLine
{
    public long Id { get; set; }
    public string SampleId { get; set; } = "";
    public string Rule { get; set; } = "";
    public string Severity { get; set; } = "";
    public string Needs { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Field { get; set; }
    public string? Step { get; set; }
    public string? Paper { get; set; }
    public string? Device { get; set; }
    public string Status { get; set; } = "";
    public long RaisedAt { get; set; }
    public string? DecidedBy { get; set; }
    public long? DecidedAt { get; set; }
    public string? Reason { get; set; }
    public string Product { get; set; } = "";
    public string Batch { get; set; } = "";
    public string MethodId { get; set; } = "";
    public string Analyst { get; set; } = "";
}

public sealed record EventView(
    string BoxId,
    long Seq,
    string Type,
    long At,
    string? SampleId,
    string? Step,
    double? Value,
    string? Unit,
    string? PhotoSha,
    JsonElement? Spots,
    string Hash,
    string PrevHash,
    string Signature
);

public sealed record EntryView(string Key, string? ReadValue, string? Value, double Confidence, string? ConfirmedBy, JsonElement? Box, bool NeedsPerson);

public static class Views
{
    sealed class PhotoInfo
    {
        public string Sha { get; set; } = "";
        public bool PlateFound { get; set; }
        public int Colonies { get; set; }
        public string Spots { get; set; } = "[]";
    }

    public static object Method(TestMethod m) =>
        new
        {
            m.Id,
            m.Name,
            m.Plain,
            m.ResultField,
            limit = m.LimitText,
            m.Low,
            m.High,
            m.ResultUnit,
            m.Formula,
            steps = m.Steps,
            fields = m.Fields.Select(f => new
            {
                f.Key,
                f.Label,
                kind = f.Kind.ToString().ToLowerInvariant(),
                f.Unit,
                f.Decimals,
                f.Step,
                f.Required,
            }),
        };

    /// <summary>A photo's number is the count we read from it. All the photos are fetched in one query.</summary>
    public static List<EventView> Events(NpgsqlConnection c, IReadOnlyCollection<BoxEvent> events)
    {
        var shas = events.Select(e => e.PhotoSha).OfType<string>().Distinct().ToList();
        var photos =
            shas.Count == 0
                ? []
                : c.Query<PhotoInfo>("SELECT sha, plateFound, colonies, spots FROM photos WHERE sha = ANY(@shas)", new { shas }).ToDictionary(p => p.Sha);
        return
        [
            .. events.Select(e =>
            {
                var photo = e.PhotoSha is null ? null : photos.GetValueOrDefault(e.PhotoSha);
                return new EventView(
                    e.BoxId,
                    e.Seq,
                    e.Type,
                    e.At,
                    e.SampleId,
                    e.Step,
                    photo is null ? e.Value
                        : photo.PlateFound ? photo.Colonies
                        : null,
                    photo is null ? e.Unit : "colonies",
                    e.PhotoSha,
                    Json(photo?.Spots),
                    e.Hash,
                    e.PrevHash,
                    e.Signature
                );
            }),
        ];
    }

    public static EntryView Entry(EntryRow e) => new(e.Key, e.ReadValue, e.Value, e.Confidence, e.ConfirmedBy, Json(e.Box), e.NeedsPerson);

    static JsonElement? Json(string? text) => text is null ? null : JsonSerializer.Deserialize<JsonElement>(text);
}

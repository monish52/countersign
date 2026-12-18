using System.Security.Cryptography;
using System.Text.Json;
using Countersign.Core;
using Countersign.Imaging;
using Dapper;
using Npgsql;

namespace Countersign.Server;

public static class Keys
{
    public static ECDsa Public(string base64)
    {
        var k = ECDsa.Create();
        try
        {
            k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(base64), out _);
            return k;
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            k.Dispose();
            throw new RuleBroken("That is not a public key.");
        }
    }
}

/// <summary>
/// Takes in signed records from the boxes. A box may send the same record twice after a lost connection,
/// so repeats are ignored; a gap is refused, so the box sends the missing records first.
/// </summary>
public sealed class Intake(Db db, Live live)
{
    const int MaxBatch = 200;

    public async Task<Receipt> Receive(Delivery d)
    {
        var events = d.Events ?? [];
        if (events.Contains(null!))
            throw new RuleBroken("A record in that delivery is empty.");
        if (events.Count > MaxBatch)
            throw new RuleBroken($"Send at most {MaxBatch} records at a time.");
        var samples = new HashSet<string>();
        var heat = new List<BoxEvent>();
        var receipt = db.Write(c =>
        {
            var box = c.QueryFirstOrDefault<BoxRow>("SELECT * FROM boxes WHERE id = @BoxId", new { d.BoxId });
            if (box is null)
                return new Receipt(0, "Unknown box.");
            if (box.Status != "active" || box.PublicKey is null)
                return new(box.LastSeq, "This box is switched off in Countersign.");
            using var key = Keys.Public(box.PublicKey);
            var photos = (d.Photos ?? []).Where(p => p is { Sha: not null, Bytes: not null }).DistinctBy(p => p.Sha).ToDictionary(p => p.Sha, p => p.Bytes);

            // Anyone can call this address. So until the signature fits, nothing from the sender is repeated in the audit
            // trail: a stranger could otherwise fill it with made-up record numbers.
            var problem = events.Exists(e => e.BoxId != box.Id || !EventChain.IsGenuine(e, key)) ? "A record came without this box's signature." : null;
            problem ??= Contradiction(c, box, events);
            if (problem is not null)
            {
                NoteRefusal(c, box, problem);
                return new(box.LastSeq, problem);
            }
            foreach (var e in events.Where(e => e.Seq > box.LastSeq).OrderBy(e => e.Seq).DistinctBy(e => e.Seq))
            {
                problem = WhyNot(c, box, e, photos);
                if (problem is not null)
                {
                    NoteRefusal(c, box, $"Record {e.Seq}: {problem}");
                    break;
                }
                Save(c, e, Clock.Now());
                (box.LastSeq, box.LastHash) = (e.Seq, e.Hash);
                if (e.SampleId is null || c.QueryFirstOrDefault<SampleRow>("SELECT * FROM samples WHERE id = @SampleId", e) is not { } sample)
                {
                    if (e.Type == EventTypes.Temperature)
                        heat.Add(e);
                    if (Report.IsReading(e))
                        Audit.Add(c, box.Name, "Reading with no test", box.Id, $"Record {e.Seq} belongs to no test. {Report.NameGiven(e)}".TrimEnd());
                    continue;
                }
                samples.Add(e.SampleId);
                if (sample.SignedOff)
                    Comparison.RaiseLate(c, sample, e, Clock.Now());
            }
            c.Execute(
                "UPDATE boxes SET lastSeq = @LastSeq, lastHash = @LastHash, lastSeen = @now WHERE id = @Id",
                new
                {
                    box.LastSeq,
                    box.LastHash,
                    now = Clock.Now(),
                    box.Id,
                }
            );
            foreach (var id in Comparison.LateHeat(c, heat, Clock.Now()))
                samples.Add(id);
            foreach (var s in samples)
                Comparison.Run(c, s, Clock.Now());
            return new(box.LastSeq, problem);
        });
        var byHand = events.Exists(e => e.SampleId is not null); // a person was at the bench; the incubator's own readings name no test
        foreach (var s in samples)
            await live.Changed("sample", s, byHand);
        if (events.Count > 0)
            await live.Changed("box", d.BoxId);
        return receipt;
    }

    /// <summary>A repeat is harmless only if it is the same record. Two records with one number mean a copied key or a box that forgot.</summary>
    static string? Contradiction(NpgsqlConnection c, BoxRow box, List<BoxEvent> events)
    {
        foreach (var e in events.Where(e => e.Seq <= box.LastSeq))
            if (
                c.ExecuteScalar<string>("SELECT hash FROM events WHERE boxId = @BoxId AND seq = @Seq", new { BoxId = box.Id, e.Seq }) is { } held
                && held != e.Hash
            )
                return $"Record {e.Seq} came twice with different content.";
        return null;
    }

    static string? WhyNot(NpgsqlConnection c, BoxRow box, BoxEvent e, Dictionary<string, byte[]> photos) =>
        e.Seq != box.LastSeq + 1 ? $"Record {box.LastSeq + 1} is missing."
        : e.PrevHash != box.LastHash ? "The record doesn't follow the last one."
        : e.PhotoSha is not null && !HasPhoto(c, e.Type, e.PhotoSha, photos) ? "The photo or file is missing or was changed."
        : null;

    /// <summary>A box keeps trying a refused record, so the same refusal is written down once and not once a second.</summary>
    static void NoteRefusal(NpgsqlConnection c, BoxRow box, string detail)
    {
        const string sql = "SELECT COUNT(*) FROM audit WHERE subject = @Id AND action = 'Record refused' AND detail = @detail";
        if (c.ExecuteScalar<int>(sql, new { box.Id, detail }) == 0)
            Audit.Add(c, box.Name, "Record refused", box.Id, detail);
    }

    static bool HasPhoto(NpgsqlConnection c, string type, string sha, Dictionary<string, byte[]> sent)
    {
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM photos WHERE sha = @sha", new { sha }) > 0)
            return true;
        if (!sent.TryGetValue(sha, out var bytes) || EventChain.Sha(bytes) != sha)
            return false;
        SavePhoto(c, type, sha, bytes);
        return true;
    }

    /// <summary>Keeps what came with a record: the photo of a plate, which is counted, or a display or a results file, which is only kept.</summary>
    public static void SavePhoto(NpgsqlConnection c, string type, string sha, byte[] bytes)
    {
        var count = type == EventTypes.Photo ? ColonyCounter.Count(bytes) : new(false, 0, []);
        c.Execute(
            "INSERT INTO photos (sha, bytes, kind, plateFound, colonies, spots) VALUES (@sha, @bytes, @type, @PlateFound, @Colonies, @spots) ON CONFLICT (sha) DO NOTHING",
            new
            {
                sha,
                bytes,
                type,
                count.PlateFound,
                count.Colonies,
                spots = JsonSerializer.Serialize(count.Where, JsonSerializerOptions.Web),
            }
        );
    }

    public static void Save(NpgsqlConnection c, BoxEvent e, long receivedAt) =>
        c.Execute(
            """
            INSERT INTO events (boxId, seq, type, at, sampleId, step, value, unit, photoSha, machine, prevHash, hash, signature, receivedAt)
            VALUES (@BoxId, @Seq, @Type, @At, @SampleId, @Step, @Value, @Unit, @PhotoSha, @Machine, @PrevHash, @Hash, @Signature, @receivedAt)
            """,
            new
            {
                e.BoxId,
                e.Seq,
                e.Type,
                e.At,
                e.SampleId,
                e.Step,
                e.Value,
                e.Unit,
                e.PhotoSha,
                e.Machine,
                e.PrevHash,
                e.Hash,
                e.Signature,
                receivedAt,
            }
        );
}

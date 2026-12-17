using System.Security.Cryptography;
using System.Text.Json;
using Countersign.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Coldpass;

/// <summary>One SQLite file: the saved network and every signed record. Each fridge and box has its own key and its own numbered log.</summary>
public sealed class Store
{
    readonly string path,
        keyFile;
    Dictionary<string, string> keys = [];
    readonly Dictionary<string, (ECDsa Key, BoxLog Log)> signers = [];

    public Store(IConfiguration config, IHostEnvironment env)
    {
        path = Path.GetFullPath(config["Database"] ?? Path.Combine(env.ContentRootPath, "..", "..", "data", "coldpass.db"));
        keyFile = Path.ChangeExtension(path, ".keys.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var c = Open();
        c.Execute(
            """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS network (id INTEGER PRIMARY KEY CHECK (id = 1), json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS records (
                boxId TEXT NOT NULL, seq INTEGER NOT NULL, type TEXT NOT NULL, at INTEGER NOT NULL, sampleId TEXT, step TEXT, value REAL, unit TEXT, photoSha TEXT,
                prevHash TEXT NOT NULL, hash TEXT NOT NULL, signature TEXT NOT NULL, PRIMARY KEY (boxId, seq));
            CREATE INDEX IF NOT EXISTS ix_records_place ON records(boxId, at);
            CREATE INDEX IF NOT EXISTS ix_records_bag ON records(sampleId);
            """
        );
        if (File.Exists(keyFile))
            keys = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(keyFile))!;
    }

    SqliteConnection Open()
    {
        var c = new SqliteConnection($"Data Source={path};Default Timeout=10");
        c.Open();
        return c;
    }

    /// <summary>Null on the first start. Records without their keys are never thrown away: somebody has to find the keys, or choose to start again.</summary>
    public Saved? Load()
    {
        using var c = Open();
        if (c.QueryFirstOrDefault<string>("SELECT json FROM network") is not { } json)
            return null;
        if (keys.Count == 0)
            throw new InvalidOperationException(
                $"{keyFile} is missing, so the saved records can't be continued or checked. Put it back, or delete {path} to start again."
            );
        return JsonSerializer.Deserialize<Saved>(json);
    }

    /// <summary>The network and its new records are written together, so a crash can't leave one without the other.</summary>
    public void Save(Saved s, List<BoxEvent> records)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        c.Execute(
            "INSERT INTO records (boxId, seq, type, at, sampleId, step, value, unit, photoSha, prevHash, hash, signature) VALUES (@BoxId, @Seq, @Type, @At, @SampleId, @Step, @Value, @Unit, @PhotoSha, @PrevHash, @Hash, @Signature)",
            records,
            tx
        );
        c.Execute(
            "INSERT INTO network (id, json) VALUES (1, @json) ON CONFLICT (id) DO UPDATE SET json = @json",
            new { json = JsonSerializer.Serialize(s) },
            tx
        );
        tx.Commit();
    }

    public void Clear()
    {
        using var c = Open();
        c.Execute("DELETE FROM network; DELETE FROM records;");
        foreach (var s in signers.Values)
            s.Key.Dispose();
        signers.Clear();
        keys = [];
        File.Delete(keyFile);
    }

    /// <summary>Signs with the device's own key. On real hardware the key would live in a chip inside the fridge or box.</summary>
    public BoxEvent Sign(string device, string type, long at, string? bag, double? value, string? unit)
    {
        if (!signers.TryGetValue(device, out var s))
        {
            var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            if (keys.TryGetValue(device, out var saved))
                key.ImportPkcs8PrivateKey(Convert.FromBase64String(saved), out _);
            else
            {
                keys[device] = Convert.ToBase64String(key.ExportPkcs8PrivateKey());
                SaveKeys();
            }
            using var c = Open();
            var last = c.QueryFirstOrDefault<BoxEvent>("SELECT * FROM records WHERE boxId = @device ORDER BY seq DESC LIMIT 1", new { device });
            signers[device] = s = (key, last is null ? new(device, key) : new(device, key, last.Seq, last.Hash));
        }
        return s.Log.Record(type, at, bag, null, value, unit);
    }

    /// <summary>Written to a new file and swapped in, so a power cut can't leave half a file of keys.</summary>
    void SaveKeys()
    {
        File.WriteAllText(keyFile + ".new", JsonSerializer.Serialize(keys));
        File.Move(keyFile + ".new", keyFile, overwrite: true);
    }

    public bool Fits(BoxEvent e)
    {
        if (signers.TryGetValue(e.BoxId, out var s))
            return EventChain.IsGenuine(e, s.Key);
        if (!keys.TryGetValue(e.BoxId, out var saved))
            return false;
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(Convert.FromBase64String(saved), out _);
        return EventChain.IsGenuine(e, key);
    }

    /// <summary>Every time a fridge or box took this bag in or let it out.</summary>
    public List<BoxEvent> Moves(string bag)
    {
        using var c = Open();
        return [.. c.Query<BoxEvent>("SELECT * FROM records WHERE sampleId = @bag AND type IN ('in', 'out') ORDER BY at, seq", new { bag })];
    }

    public List<BoxEvent> Between(string place, long from, long to)
    {
        using var c = Open();
        return
        [
            .. c.Query<BoxEvent>(
                "SELECT * FROM records WHERE boxId = @place AND at BETWEEN @from AND @to AND type <> 'in' AND type <> 'out' ORDER BY at, seq",
                new
                {
                    place,
                    from,
                    to,
                }
            ),
        ];
    }

    /// <summary>A copy of the keys. Take it under the lab's lock: the check itself is slow and runs without it.</summary>
    public Dictionary<string, string> CopyKeys() => new(keys);

    public (int Count, List<(string Device, ChainProblem Problem)> Problems) Verify(Dictionary<string, string> known)
    {
        using var c = Open();
        var all = c.Query<BoxEvent>("SELECT * FROM records ORDER BY boxId, seq").GroupBy(e => e.BoxId).ToList();
        var problems = new System.Collections.Concurrent.ConcurrentBag<(string, ChainProblem)>();
        Parallel.ForEach(all, g =>
        {
            if (!known.TryGetValue(g.Key, out var saved))
            {
                problems.Add((g.Key, new(ChainProblemKind.Edited, 1, null, "There is no key on file for these records.")));
                return;
            }
            using var key = ECDsa.Create();
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(saved), out _);
            foreach (var p in EventChain.Verify(g, key))
                problems.Add((g.Key, p));
        });
        return (all.Sum(g => g.Count()), [.. problems.OrderBy(p => p.Item1).ThenBy(p => p.Item2.Seq)]);
    }

    public void Tamper(string device, long seq, double value)
    {
        using var c = Open();
        if (
            c.Execute(
                "UPDATE records SET value = @value WHERE boxId = @device AND seq = @seq AND type = 'reading'",
                new
                {
                    device,
                    seq,
                    value,
                }
            ) == 0
        )
            throw new NetworkError("There is no such reading.");
    }

    public long CountRecords()
    {
        using var c = Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM records");
    }
}

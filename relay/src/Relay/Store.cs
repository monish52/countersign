using System.Security.Cryptography;
using System.Text.Json;
using Countersign.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Relay;

/// <summary>One SQLite file: the saved lab, the recipes and the signed records.</summary>
public sealed class Store
{
    readonly string path,
        keyFile;

    public Store(IConfiguration config, IHostEnvironment env)
    {
        path = Path.GetFullPath(config["Database"] ?? Path.Combine(env.ContentRootPath, "..", "..", "data", "relay.db"));
        keyFile = Path.ChangeExtension(path, ".key");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var c = Open();
        c.Execute(
            """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS lab (id INTEGER PRIMARY KEY CHECK (id = 1), json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS recipes (id TEXT PRIMARY KEY, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS records (
                boxId TEXT NOT NULL, seq INTEGER PRIMARY KEY, type TEXT NOT NULL, at INTEGER NOT NULL, sampleId TEXT, step TEXT, value REAL, unit TEXT, photoSha TEXT,
                prevHash TEXT NOT NULL, hash TEXT NOT NULL, signature TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_records_sample ON records(sampleId);
            """
        );
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM recipes") == 0)
            foreach (var r in Relay.Recipes.Standard)
                AddRecipe(r);
    }

    SqliteConnection Open()
    {
        var c = new SqliteConnection($"Data Source={path};Default Timeout=10");
        c.Open();
        return c;
    }

    /// <summary>Null on the first start. Records without their key are never thrown away: somebody has to find the key, or choose to start again.</summary>
    public Saved? Load()
    {
        using var c = Open();
        if (c.QueryFirstOrDefault<string>("SELECT json FROM lab") is not { } json)
            return null;
        if (!File.Exists(keyFile))
            throw new InvalidOperationException(
                $"{keyFile} is missing, so the saved records can't be continued or checked. Put it back, or delete {path} to start a new lab."
            );
        return JsonSerializer.Deserialize<Saved>(json);
    }

    /// <summary>Writes the lab and its new records together. After a crash they can't disagree, so no step is signed twice or lost.</summary>
    public void Save(Saved s, List<BoxEvent> records)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        c.Execute(
            "INSERT INTO records (boxId, seq, type, at, sampleId, step, value, unit, photoSha, prevHash, hash, signature) VALUES (@BoxId, @Seq, @Type, @At, @SampleId, @Step, @Value, @Unit, @PhotoSha, @PrevHash, @Hash, @Signature)",
            records,
            tx
        );
        c.Execute("INSERT INTO lab (id, json) VALUES (1, @json) ON CONFLICT (id) DO UPDATE SET json = @json", new { json = JsonSerializer.Serialize(s) }, tx);
        tx.Commit();
    }

    /// <summary>Starts a new lab: no history, and a new key to sign the next one.</summary>
    public void Clear()
    {
        using (var c = Open())
            c.Execute("DELETE FROM lab; DELETE FROM records; DELETE FROM recipes;");
        foreach (var r in Relay.Recipes.Standard)
            AddRecipe(r);
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(keyFile, Convert.ToBase64String(k.ExportPkcs8PrivateKey()));
    }

    /// <summary>The lab's signing key. A real machine would keep it in a security chip.</summary>
    public ECDsa Key()
    {
        var k = ECDsa.Create();
        k.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(keyFile)), out _);
        return k;
    }

    public (long Seq, string Hash) Head()
    {
        using var c = Open();
        return c.QueryFirstOrDefault<BoxEvent>("SELECT * FROM records ORDER BY seq DESC LIMIT 1") is { } e ? (e.Seq, e.Hash) : (0, EventChain.Start);
    }

    public List<BoxEvent> Records(string? q, int limit = 300)
    {
        using var c = Open();
        return
        [
            .. c.Query<BoxEvent>(
                "SELECT * FROM records WHERE @q IS NULL OR sampleId LIKE @q ORDER BY seq DESC LIMIT @limit",
                new { q = string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim()}%", limit }
            ),
        ];
    }

    /// <param name="last">The newest record the running lab signed. Without it, deleting the newest rows would go unseen.</param>
    public (int Count, List<ChainProblem> Problems) Verify((long Seq, string Hash) last)
    {
        using var c = Open();
        using var key = Key();
        var all = c.Query<BoxEvent>("SELECT * FROM records ORDER BY seq").ToList();
        var problems = EventChain.Verify(all, key);
        var end = all.Count == 0 ? (0, EventChain.Start) : (all[^1].Seq, all[^1].Hash);
        if (end != last)
            problems.Add(new(ChainProblemKind.Missing, last.Seq, null, $"The lab has signed {last.Seq} records, but the stored history ends at {end.Item1}."));
        return (all.Count, problems);
    }

    public void Tamper(long seq, double value)
    {
        using var c = Open();
        c.Execute("UPDATE records SET value = @value WHERE seq = @seq", new { seq, value });
    }

    public List<Recipe> Recipes()
    {
        using var c = Open();
        return [.. c.Query<string>("SELECT json FROM recipes ORDER BY rowid").Select(j => JsonSerializer.Deserialize<Recipe>(j)!)];
    }

    /// <summary>False if there is already a test with that name. Orders in the lab may be using it, so it is never replaced.</summary>
    public bool AddRecipe(Recipe r)
    {
        using var c = Open();
        return c.Execute("INSERT INTO recipes (id, json) VALUES (@Id, @json) ON CONFLICT (id) DO NOTHING", new { r.Id, json = JsonSerializer.Serialize(r) })
            > 0;
    }
}

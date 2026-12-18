using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Countersign.Core;
using Countersign.Imaging;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>
/// Fills the practice lab with four weeks of made-up work, including planted mistakes and cheats. Most of it was done at the machines
/// (see PracticeWork), and some on paper. Nothing is marked as a problem here: everything is checked by the real code.
/// </summary>
public sealed class Seeder(Db db, OfflineReader reader, IConfiguration config, ILogger<Seeder> log, IHostEnvironment env)
{
    static readonly (string Id, string Name, string Role, string Title)[] People =
    [
        ("meera", "Meera N", Roles.Analyst, "Lab analyst"),
        ("joseph", "Joseph T", Roles.Analyst, "Lab analyst"),
        ("kavya", "Kavya R", Roles.Analyst, "Senior analyst"),
        ("farah", "Farah A", Roles.Quality, "Quality officer"),
        ("arjun", "Arjun S", Roles.Admin, "Head of the lab"),
    ];
    static readonly string[] Products = ["Metformin 500 mg tablets", "Paracetamol 650 mg tablets", "Amlodipine 5 mg tablets", "Cetirizine 10 mg tablets"];
    const long Min = 60_000,
        Hour = 60 * Min,
        Day = 24 * Hour;

    public const string PracticePin = "1234";
    public string KeyFolder => Path.GetFullPath(config["KeyFolder"] ?? Path.Combine(env.ContentRootPath, "..", "..", "data", "box-keys"));
    string BoxKeyFile => Path.Combine(KeyFolder, "BOX-01.key");

    /// <summary>
    /// A free host forgets its files whenever it sleeps, but the database remembers the practice box. So its key can be given
    /// as a secret setting, and is put back in its place at each start. A real box keeps its key in a chip, and the server never sees it.
    /// </summary>
    public void RestoreBoxKey()
    {
        if (config["PracticeBoxKey"] is not { Length: > 0 } key || File.Exists(BoxKeyFile))
            return;
        Directory.CreateDirectory(KeyFolder);
        File.WriteAllText(BoxKeyFile, key);
    }

    sealed class Plan
    {
        public required string Id,
            Product,
            Batch,
            Analyst;
        public required TestMethod Method;
        public long Created,
            SheetAt;
        public string Box = "BOX-01";
        public List<(string Type, long At, string Step, double? Value, string? Unit, byte[]? Photo)> Events = [];
        public Dictionary<string, string?> Sheet = [];
        public string? Smudge;
        public bool Printer; // the box printed a sticker for every weight
        public Dictionary<string, StickerFace> Stickers = []; // the ones that were stuck on the sheet
        public string Stage = "done"; // done, sheet, bench or new
        public string Clears = "Checked with the analyst. The remark on the sheet explains it.";
    }

    public void Run()
    {
        log.LogInformation("Setting up the practice lab. This takes a few seconds the first time.");
        var plans = MakePlans(new Random(11));
        var work = new PracticeWork(new Random(7), Clock.Now());
        var direct = work.Make();
        using var key1 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (config["PracticeBoxKey"] is { Length: > 0 } given)
            key1.ImportPkcs8PrivateKey(Convert.FromBase64String(given), out _);
        using var key2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Directory.CreateDirectory(KeyFolder);
        // The practice box picks this key up. The key of BOX-02 is thrown away, so nobody can add to its history.
        File.WriteAllText(BoxKeyFile, Convert.ToBase64String(key1.ExportPkcs8PrivateKey()));
        var logs = new Dictionary<string, BoxLog> { ["BOX-01"] = new("BOX-01", key1), ["BOX-02"] = new("BOX-02", key2) };

        // Signed first, because a sticker carries part of its record's fingerprint.
        var signed = new List<(BoxEvent Event, byte[]? Photo)>();
        var seen = plans
            .SelectMany(p =>
                p.Events.Select(e =>
                    (Paper: (Plan?)p, Id: (string?)p.Id, p.Box, Saw: new Saw(e.Type, e.At, e.Step, e.Value, e.Unit, e.Photo, MachineFor(e.Type)))
                )
            )
            .Concat(direct.SelectMany(p => p.Events.Select(e => (Paper: (Plan?)null, Id: (string?)p.Id, Box: "BOX-01", Saw: e))))
            .Concat(work.Incubator().Select(e => (Paper: (Plan?)null, Id: (string?)null, Box: "BOX-01", Saw: e)))
            .Concat(work.Strays().Select(x => (Paper: (Plan?)null, Id: (string?)x.Name, Box: "BOX-01", x.Saw)));
        var recordOf = new Dictionary<Saw, RecordRef>(ReferenceEqualityComparer.Instance);
        foreach (var (p, id, box, e) in seen.OrderBy(x => x.Saw.At))
        {
            var record = logs[box].Record(e.Type, e.At, id, e.Step, e.Value, e.Unit, e.Kept is null ? null : EventChain.Sha(e.Kept), e.Machine);
            signed.Add((record, e.Kept));
            recordOf[e] = RecordRef.Of(record);
            if (p is not { Printer: true } || e.Type != EventTypes.Weight)
                continue;
            signed.Add((logs[box].Record(EventTypes.Label, e.At + 900, p.Id, e.Step, record.Seq, "print 1"), null));
            var field = p.Method.Fields.First(f => f.Step == e.Step && f.Kind == FieldKind.Number);
            p.Stickers[field.Key] = StickerFace.Of(record, 1, field.Decimals, Clock.Local(record.At)) with
            {
                SignedBy = $"{p.Analyst} {Clock.Local(record.At):dd/MM/yy}",
            }; // the newest one wins, and an earlier one is left off
        }

        // Reading the sheets is the slow part, so it runs on every core before the database is touched.
        var names = People.Select(p => p.Name).ToList();
        var pictures = new ConcurrentDictionary<string, (byte[] Png, SheetRead Read)>();
        var workers = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }; // without this, a slow machine starts more and more at once and runs out of memory
        Parallel.ForEach(plans.Where(p => p.Stage is "done" or "sheet"), workers, p =>
        {
            var png = SheetRenderer.Draw(p.Method, p.Batch, p.Product, p.Sheet, int.Parse(p.Id[2..], CultureInfo.InvariantCulture), p.Smudge, p.Stickers);
            pictures[p.Id] = (png, reader.Read(png, p.Method, names, default).Result);
        });

        // Slow on purpose, so it is done before the one writer's turn begins.
        var pins = People
            .ToDictionary(p => p.Id, _ => Convert.ToHexString(RandomNumberGenerator.GetBytes(8)))
            .ToDictionary(x => x.Key, x => (Salt: x.Value, Hash: Auth.HashPin(PracticePin, x.Value)));

        db.Write(c =>
        {
            foreach (var t in (string[])["audit", "marks", "typed", "findings", "stickers", "entries", "sheets", "photos", "events", "samples", "boxes"])
                c.Execute($"DELETE FROM {t}");
            // The people are written over and not deleted, so everybody who is signed in stays signed in. Another visitor may be half-way through a tour.
            foreach (var p in People)
            {
                c.Execute(
                    """
                    INSERT INTO users (id, position, name, role, title, pinHash, salt, pinRounds) VALUES (@Id, @position, @Name, @Role, @Title, @pin, @salt, @rounds)
                    ON CONFLICT (id) DO UPDATE SET position = EXCLUDED.position, name = EXCLUDED.name, role = EXCLUDED.role, title = EXCLUDED.title,
                        pinHash = EXCLUDED.pinHash, salt = EXCLUDED.salt, pinRounds = EXCLUDED.pinRounds, failedPins = 0, lockedUntil = NULL
                    """,
                    new
                    {
                        p.Id,
                        position = Array.IndexOf(People, p),
                        p.Name,
                        p.Role,
                        p.Title,
                        pin = pins[p.Id].Hash,
                        salt = pins[p.Id].Salt,
                        rounds = Auth.PinRounds,
                    }
                );
            }
            var start = Math.Min(plans.Min(p => p.Created), direct.Min(p => p.Created)) - Day;
            c.Execute(
                "INSERT INTO boxes (id, name, place, publicKey, status) VALUES ('BOX-01', 'Bench 1', 'Main lab', @k1, 'active'), ('BOX-02', 'Bench 2', 'Paper tests only', @k2, 'active')",
                new { k1 = Convert.ToBase64String(key1.ExportSubjectPublicKeyInfo()), k2 = Convert.ToBase64String(key2.ExportSubjectPublicKeyInfo()) }
            );
            Audit.Add(c, "Arjun S", "Box added", "BOX-01", "Bench 1 joined. Its public key is on file.", start);
            Audit.Add(c, "Arjun S", "Box added", "BOX-02", "Bench 2 joined. Its public key is on file.", start + Min);

            foreach (var p in plans)
                c.Execute(
                    "INSERT INTO samples (id, product, batch, methodId, analystId, status, createdAt, onPaper) VALUES (@Id, @Product, @Batch, @method, @analyst, 'waiting', @Created, TRUE)",
                    new
                    {
                        p.Id,
                        p.Product,
                        p.Batch,
                        method = p.Method.Id,
                        analyst = People.First(x => x.Name == p.Analyst).Id,
                        p.Created,
                    }
                );

            foreach (var p in direct)
                c.Execute(
                    "INSERT INTO samples (id, product, batch, methodId, analystId, status, createdAt, onPaper) VALUES (@Id, @Product, @Batch, @method, @analyst, 'waiting', @Created, FALSE)",
                    new
                    {
                        p.Id,
                        p.Product,
                        p.Batch,
                        method = p.Method.Id,
                        analyst = People.First(x => x.Name == p.Analyst).Id,
                        p.Created,
                    }
                );

            foreach (var (e, photo) in signed)
            {
                if (photo is not null)
                    Intake.SavePhoto(c, e.Type, e.PhotoSha!, photo);
                Intake.Save(c, e, e.At + 400);
            }
            foreach (var (id, l) in logs)
                c.Execute(
                    "UPDATE boxes SET lastSeq = @LastSeq, lastHash = @LastHash, lastSeen = (SELECT MAX(at) FROM events WHERE boxId = @id) WHERE id = @id",
                    new
                    {
                        l.LastSeq,
                        l.LastHash,
                        id,
                    }
                );

            foreach (var p in plans.Where(p => p.Stage == "bench"))
                Comparison.Run(c, p.Id, p.Created);

            // Play the month back in order, so the audit trail reads the way it would have been written.
            var steps = new List<(long At, Action Do)>();
            foreach (var p in plans.Where(p => pictures.ContainsKey(p.Id)))
            {
                steps.Add((p.SheetAt, () =>
                    {
                        var sheetId = Lab.SaveSheet(c, p.Id, pictures[p.Id].Png, "image/png", pictures[p.Id].Read, p.Analyst, p.SheetAt);
                        if (p.Smudge is null)
                            ConfirmUnsure(c, p, sheetId);
                    }));
                var decideAt = p.SheetAt + (1 + p.Id[^1] % 4) * Hour;
                if (p.Stage == "done")
                    steps.Add((decideAt, () => Decide(c, p.Id, decideAt, p.Clears, p.Sheet["remarks"] is not null)));
            }
            foreach (var p in direct)
                Replay(c, p, recordOf, steps);
            foreach (var s in steps.OrderBy(s => s.At))
                s.Do();
            foreach (var p in direct.Where(p => p.FinishedAt is null && p.Events.Count > 0))
                Comparison.Run(c, p.Id, p.Created);
        });
        log.LogInformation("The practice lab is ready: {Count} tests.", plans.Count + direct.Count);
    }

    static string? MachineFor(string type) =>
        type switch
        {
            EventTypes.Weight or EventTypes.WeightUnsaved => "SC-01",
            EventTypes.Run => "HPLC-01",
            EventTypes.Photo => "CAM-01",
            _ => null,
        };

    /// <summary>Does what the analyst did: leaves readings out with a reason, types what no machine gave, and signs.</summary>
    static void Replay(NpgsqlConnection c, DirectPlan p, Dictionary<Saw, RecordRef> recordOf, List<(long At, Action Do)> steps)
    {
        foreach (var (reading, why, at) in p.NotUsed)
            steps.Add((at, () =>
                {
                    var r = recordOf[reading];
                    c.Execute(
                        "INSERT INTO marks (boxId, seq, sampleId, reason, setBy, setAt) VALUES (@BoxId, @Seq, @Id, @why, @Analyst, @at)",
                        new
                        {
                            r.BoxId,
                            r.Seq,
                            p.Id,
                            why,
                            p.Analyst,
                            at,
                        }
                    );
                    Audit.Add(c, p.Analyst, "Reading not used", p.Id, $"Record {r.Seq} of {r.BoxId}. Reason: {why}.", at);
                }));
        foreach (var (step, value, at) in p.Typed)
            steps.Add((at, () =>
                {
                    c.Execute(
                        "INSERT INTO typed (sampleId, step, value, typedBy, typedAt) VALUES (@Id, @step, @value, @Analyst, @at)",
                        new
                        {
                            p.Id,
                            step,
                            value,
                            p.Analyst,
                            at,
                        }
                    );
                    Audit.Add(
                        c,
                        p.Analyst,
                        "Number typed by hand",
                        p.Id,
                        $"{p.Method.Step(step).Label}: {value.ToString(CultureInfo.InvariantCulture)} {p.Method.Step(step).Unit}.",
                        at
                    );
                }));
        if (p.FinishedAt is not { } finished)
            return;
        steps.Add((finished, () =>
            {
                var result = Readings.Check(c, Store.Sample(c, p.Id)).Result;
                c.Execute(
                    "UPDATE samples SET finishedBy = @Analyst, finishedAt = @finished WHERE id = @Id",
                    new
                    {
                        p.Analyst,
                        finished,
                        p.Id,
                    }
                );
                Audit.Add(
                    c,
                    p.Analyst,
                    "Test finished and signed",
                    p.Id,
                    $"Result {result?.ToString(CultureInfo.InvariantCulture) ?? "none"} {p.Method.ResultUnit}.",
                    finished
                );
                Comparison.Run(c, p.Id, finished);
            }));
        if (p.Decided)
            steps.Add((finished + 2 * Hour, () => Decide(c, p.Id, finished + 2 * Hour, "The reason fits what the machine recorded.", false)));
    }

    /// <summary>Where the reader was unsure, someone looked at the sheet and typed what it says.</summary>
    static void ConfirmUnsure(NpgsqlConnection c, Plan p, long sheetId)
    {
        var unsure = c.Query<EntryRow>("SELECT * FROM entries WHERE sheetId = @sheetId AND confidence < @limit", new { sheetId, limit = Lab.SureEnough })
            .ToList();
        if (unsure.Count == 0)
            return;
        foreach (var e in unsure)
        {
            var real = p.Sheet.GetValueOrDefault(e.Key);
            c.Execute(
                "UPDATE entries SET value = @real, confirmedBy = @Analyst WHERE sheetId = @sheetId AND key = @Key",
                new
                {
                    real,
                    p.Analyst,
                    sheetId,
                    e.Key,
                }
            );
            Audit.Add(
                c,
                p.Analyst,
                "Reading corrected",
                p.Id,
                $"{p.Method.Field(e.Key).Label}: the reader saw {e.ReadValue ?? "blank"}, a person says {real ?? "blank"}.",
                p.SheetAt + Min
            );
        }
        Comparison.Run(c, p.Id, p.SheetAt + Min);
    }

    /// <param name="explained">The analyst wrote a remark that explains a late time.</param>
    static void Decide(NpgsqlConnection c, string id, long at, string clears, bool explained)
    {
        var rejects = false;
        foreach (var f in c.Query<FindingRow>("SELECT * FROM findings WHERE sampleId = @Id AND status = 'open'", new { Id = id }).ToList())
        {
            at += 6 * Min;
            var clear = f.Severity == "minor" || (f.Rule == Rules.TimeDiffers && explained);
            rejects |= !clear && f.Severity == "critical";
            var reason =
                clear ? clears
                : f.Severity == "critical" ? "The analyst could not explain the difference. Retest ordered."
                : "Looked into and written up.";
            c.Execute(
                "UPDATE findings SET status = @s, decidedBy = 'Farah A', decidedAt = @at, reason = @reason WHERE id = @Id",
                new
                {
                    s = clear ? "cleared" : "confirmed",
                    at,
                    reason,
                    f.Id,
                }
            );
            Audit.Add(c, "Farah A", clear ? "Problem cleared" : "Problem confirmed", id, $"{f.Title}. {reason}", at);
        }
        at += 4 * Min;
        var confirmed = c.ExecuteScalar<int>("SELECT COUNT(*) FROM findings WHERE sampleId = @Id AND status = 'confirmed'", new { Id = id });
        var note =
            rejects ? "Rejected until the retest is complete."
            : confirmed > 0 ? "The error was corrected and does not change the result."
            : null;
        c.Execute(
            "UPDATE samples SET status = @s, decidedBy = 'Farah A', decidedAt = @at, decisionNote = @note WHERE id = @Id",
            new
            {
                s = rejects ? "rejected" : "approved",
                at,
                note,
                Id = id,
            }
        );
        Audit.Add(c, "Farah A", rejects ? "Sample rejected" : "Sample approved", id, note ?? "No problems found.", at);
    }

    static List<Plan> MakePlans(Random rng)
    {
        var today = new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds();
        var plans = new List<Plan>();
        var number = 261140;
        // What goes wrong, by position in the history. Everything else is honest work.
        var trouble = new Dictionary<int, string>
        {
            [1] = "target",
            [2] = "remark",
            [4] = "hidden-run",
            [5] = "nochecker",
            [7] = "count",
        };
        var i = 0;
        for (var d = 26; d >= 2; d -= 3)
        {
            var day = today - d * Day;
            if (Clock.Local(day + 12 * Hour).DayOfWeek == DayOfWeek.Sunday)
                day -= Day;
            var t = trouble.GetValueOrDefault(i);
            // Each kind of trouble needs a test it can happen in.
            var m = t switch
            {
                "count" => Methods.Germs,
                "hidden-run" or "target" => Methods.Strength,
                _ => Methods.OnPaper[i % 3],
            };
            plans.Add(Make(rng, $"S-{++number}", m, day + 10 * Hour + rng.Next(40) * Min, i, t));
            i++;
        }

        // Still open when the page is first shown.
        var b = Math.Min(today - Day + 10 * Hour, Clock.Now() - 24 * Hour);
        (TestMethod M, string? T, string Stage)[] open =
        [
            (Methods.Germs, "count", "sheet"),
            (Methods.Strength, "smudge", "sheet"),
            (Methods.Water, null, "sheet"),
            (Methods.Water, null, "new"),
        ];
        for (var n = 0; n < open.Length; n++)
        {
            var p = Make(rng, $"S-{++number}", open[n].M, b + n * 35 * Min, i + n, open[n].T);
            p.Stage = open[n].Stage;
            if (p.Stage == "bench")
                p.Events = [.. p.Events.Take(2)];
            if (p.Stage == "new")
                p.Events.Clear();
            plans.Add(p);
        }
        return plans;
    }

    static Plan Make(Random rng, string id, TestMethod m, long at, int i, string? trouble)
    {
        string analyst = People[i % 2].Name,
            checker = i % 4 == 0 ? People[(i + 1) % 2].Name : "Kavya R";
        var germs = m == Methods.Germs;
        var p = new Plan
        {
            Id = id,
            Method = m,
            Analyst = analyst,
            Created = at - Hour,
            Box = germs ? "BOX-02" : "BOX-01",
            Product = germs ? $"Filling room {1 + i % 3}, air plate" : Products[i % Products.Length],
            Batch = germs ? $"AIR-{Clock.Local(at):ddMM}" : $"B-26{Clock.Local(at):MM}-{10 + i % 80}",
        };
        var t = at;
        string Time(long ms) => Clock.Local(ms).ToString("HH:mm", CultureInfo.InvariantCulture);
        string Num(double v, int dp) => v.ToString("F" + dp, CultureInfo.InvariantCulture);
        double Near(double v, double spread, int dp) => Math.Round(v + (rng.NextDouble() * 2 - 1) * spread, dp);
        void Saw(string type, string step, double? v = null, string? unit = null, byte[]? photo = null)
        {
            t += (3 + rng.Next(5)) * Min;
            p.Events.Add((type, t, step, v, unit, photo));
        }
        void Wrote(string key, string value)
        {
            p.Sheet[key] = value;
            p.Sheet[key + "_time"] = Time(t + rng.Next(3) * Min);
        }

        p.Sheet["sample"] = id;
        if (trouble != "never")
            Saw(EventTypes.Scan, "scan");
        if (m == Methods.Strength)
        {
            double std = Near(50.1, 0.3, 2),
                smp = Near(250.2, 1.4, 2),
                result = Near(99.8, 0.9, 1);
            Saw(EventTypes.Weight, "std", trouble == "target" ? Math.Round(std - 1.4, 2) : std, "mg");
            Wrote("std", Num(trouble == "target" ? 50.00 : std, 2));
            if (trouble == "remark")
            {
                Saw(EventTypes.Weight, "smp", Math.Round(smp + 8.2, 2), "mg");
                p.Sheet["remarks"] = "Reweighed after spill";
            }
            if (trouble == "unsaved")
                Saw(EventTypes.WeightUnsaved, "smp", Math.Round(smp + 11.6, 2), "mg");
            Saw(EventTypes.Weight, "smp", smp, "mg");
            Wrote("smp", Num(smp, 2));
            t += 25 * Min;
            if (trouble == "hidden-run")
            {
                Saw(EventTypes.Run, "run", Near(96.2, 0.6, 1), "%");
                t += 20 * Min;
            }
            Saw(EventTypes.Run, "run", result, "%");
            Wrote("result", Num(result, 1));
        }
        else if (germs)
        {
            var grew = trouble == "count" ? 14 + rng.Next(7) : rng.Next(0, 7);
            Saw(EventTypes.Photo, "plate", null, null, PlateCamera.Shoot(grew, $"{id}  {Clock.Local(t + 5 * Min):yyyy-MM-dd HH:mm}  BOX-02", i));
            Wrote("result", (trouble == "count" ? 2 : grew).ToString(CultureInfo.InvariantCulture));
            if (trouble == "remark")
            {
                Saw(EventTypes.Photo, "plate", null, null, PlateCamera.Shoot(grew + 3, $"{id}  retake  BOX-02", i + 500));
                p.Sheet["remarks"] = "Photo retaken glare";
            }
        }
        else
        {
            double before = Near(2.02, 0.03, 4),
                after = Math.Round(before * (1 - (1.6 + rng.NextDouble() * 0.9) / 100), 4);
            if (trouble == "sticker-off")
            {
                p.Printer = true;
                Saw(EventTypes.Weight, "before", Math.Round(before - 0.12, 4), "g");
            }
            if (trouble == "remark")
            {
                Saw(EventTypes.Weight, "before", Math.Round(before - 0.31, 4), "g");
                p.Sheet["remarks"] = "First dish cracked";
            }
            Saw(EventTypes.Weight, "before", before, "g");
            Wrote("before", Num(before, 4));
            t += 185 * Min;
            Saw(EventTypes.Weight, "after", after, "g");
            Wrote("after", Num(after, 4));
            p.Sheet["result"] = Num((before - after) / before * 100 + (trouble == "sum" ? -0.6 : 0), 2);
        }

        var lastTime = m.Fields.Last(f => f.Kind == FieldKind.Time).Key;
        if (trouble == "backdate")
            p.Sheet[lastTime] = Time(t - 95 * Min);
        if (trouble == "late-remark")
        {
            p.Sheet[lastTime] = Time(t + 40 * Min);
            p.Sheet["remarks"] = "Written late power cut";
            p.Clears = "The power cut is in the site log for that hour.";
        }
        if (trouble == "smudge")
            p.Smudge = "smp";
        p.Sheet["analyst"] = analyst;
        p.Sheet["checker"] = trouble switch
        {
            "nochecker" => null,
            "sameperson" => analyst,
            _ => checker,
        };
        p.Sheet.TryAdd("remarks", null);
        p.SheetAt = t + (12 + rng.Next(20)) * Min;
        return p;
    }
}

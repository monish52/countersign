using System.Text.Json;
using Countersign.Core;
using Countersign.Imaging;
using Dapper;
using Npgsql;

namespace Countersign.Server;

/// <summary>The life of a sample: created, worked on, written up, read, checked, decided.</summary>
public sealed class Lab(Db db, ReaderChoice readers, Live live, IConfiguration config)
{
    /// <summary>An opened picture takes far more memory than its file. One at a time keeps a small server alive.</summary>
    readonly SemaphoreSlim reading = new(1);

    /// <summary>Below this the reader is guessing, so a person has to look.</summary>
    public const double SureEnough = 0.85;

    public async Task<string> AddSample(NewSample r, Person by)
    {
        if (string.IsNullOrWhiteSpace(r.Product) || string.IsNullOrWhiteSpace(r.Batch))
            throw new RuleBroken("Give the product and the batch.");
        if (r.Product.Length > 120 || r.Batch.Length > 60)
            throw new RuleBroken("That product or batch name is too long.");
        var method = Methods.All.FirstOrDefault(m => m.Id == r.MethodId) ?? throw new RuleBroken("Choose a test.");
        if (r.OnPaper && !Methods.OnPaper.Contains(method))
            throw new RuleBroken("There is no paper form for this test.");
        string product = r.Product.Trim(),
            batch = r.Batch.Trim();
        var id = db.Write(c =>
        {
            var next = c.ExecuteScalar<long?>("SELECT MAX(CAST(SUBSTR(id, 3) AS INTEGER)) FROM samples") ?? 0;
            var id = $"S-{next + 1}";
            c.Execute(
                "INSERT INTO samples (id, product, batch, methodId, analystId, status, createdAt, onPaper) VALUES (@id, @product, @batch, @method, @analyst, 'waiting', @now, @OnPaper)",
                new
                {
                    id,
                    product,
                    batch,
                    method = method.Id,
                    analyst = by.Id,
                    now = Clock.Now(),
                    r.OnPaper,
                }
            );
            Audit.Add(c, by.Name, "Sample added", id, $"{product}, batch {batch}, {method.Name.ToLowerInvariant()}.");
            return id;
        });
        await live.Changed("sample", id);
        return id;
    }

    public async Task<long> AddSheet(string sampleId, byte[] image, Person by, string? reader, CancellationToken ct)
    {
        var mime = Picture.TypeOf(image); // from the bytes, never from what the browser claims
        SampleRow sample;
        List<string> people;
        using (var c = db.Open())
        {
            sample = Store.Sample(c, sampleId);
            people = [.. c.Query<string>("SELECT name FROM users")];
            MustHaveRoom(c);
        }
        MustBeOpen(sample);
        if (!sample.OnPaper)
            throw new RuleBroken("This test is kept without paper. Switch it to paper first.");
        await reading.WaitAsync(ct);
        SheetRead read;
        try
        {
            read = await readers.Read(reader, image, Methods.Get(sample.MethodId), people, ct);
        }
        finally
        {
            reading.Release();
        }
        var id = db.Write(c =>
        {
            MustBeOpen(Store.Sample(c, sampleId)); // reading takes seconds, and someone may have signed meanwhile
            return SaveSheet(c, sampleId, image, mime, read, by.Name, Clock.Now());
        });
        await live.Changed("sample", sampleId);
        return id;
    }

    public static long SaveSheet(NpgsqlConnection c, string sampleId, byte[] image, string mime, SheetRead read, string by, long at)
    {
        var sha = EventChain.Sha(image);
        // Handing in a new sheet must not be a way to make a problem disappear, so the new sheet remembers what it replaced.
        var open = c.Query<string>(
                "SELECT title FROM findings WHERE sampleId = @sampleId AND status = 'open' AND rule <> @replaced",
                new { sampleId, replaced = Rules.SheetReplaced }
            )
            .Distinct()
            .ToList();
        var replaced = Store.LatestSheet(c, sampleId) is not null && open.Count > 0 ? string.Join(". ", open) : null;
        var id = c.ExecuteScalar<long>(
            """
            INSERT INTO sheets (sampleId, image, mime, sha, reader, readMs, uploadedBy, uploadedAt, replacedProblems)
            VALUES (@sampleId, @image, @mime, @sha, @Reader, @Ms, @by, @at, @replaced)
            RETURNING id
            """,
            new
            {
                sampleId,
                image,
                mime,
                sha,
                read.Reader,
                read.Ms,
                by,
                at,
                replaced,
            }
        );
        c.Execute(
            "INSERT INTO entries (sheetId, key, readValue, value, confidence, box) VALUES (@id, @Key, @Value, @Value, @Confidence, @Box)",
            read.Entries.Select(e => new
            {
                id,
                e.Key,
                e.Value,
                e.Confidence,
                Box = e.Box is null ? null : JsonSerializer.Serialize(e.Box, JsonSerializerOptions.Web),
            })
        );
        c.Execute(
            "INSERT INTO stickers (sheetId, field, code, signed) VALUES (@id, @Field, @Text, @signed)",
            read.Stickers.Select(s => new
            {
                id,
                s.Field,
                s.Text,
                signed = read.Flat ? s.Signed : (bool?)null,
            })
        );
        var stickers = read.Stickers.Count switch
        {
            0 => "",
            1 => " One sticker on it.",
            var n => $" {n} stickers on it.",
        };
        Audit.Add(
            c,
            by,
            replaced is null ? "Sheet added" : "Sheet replaced",
            sampleId,
            $"Read by {read.Reader} in {read.Ms} ms. Picture fingerprint {sha[..12]}.{stickers}",
            at
        );
        Comparison.Run(c, sampleId, at);
        return id;
    }

    /// <summary>
    /// A person settles what an entry says. Anyone in the lab may do it where the reader was unsure. Changing an entry the
    /// reader was sure of, or that someone already settled, takes a quality officer: otherwise an analyst could make the
    /// written number fit the device after seeing the problem. For the same reason nobody settles their own test.
    /// </summary>
    public async Task ConfirmEntry(string sampleId, string key, string? value, Person by)
    {
        var clean = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (clean?.Length > 200)
            throw new RuleBroken("That is too long for one entry.");
        db.Write(c =>
        {
            var sample = Store.Sample(c, sampleId);
            MustBeOpen(sample);
            var sheet = Store.LatestSheet(c, sampleId) ?? throw new RuleBroken("There is no sheet to correct yet.");
            var was = Store.Entries(c, sheet.Id).FirstOrDefault(e => e.Key == key) ?? throw new RuleBroken("No such entry.");
            var method = Methods.Get(sample.MethodId);
            var field = method.Field(key);
            var stuck = c.Query<string>("SELECT field FROM stickers WHERE sheetId = @Id", new { sheet.Id }).ToList();
            if (stuck.Any(f => f == key || (field.Kind == FieldKind.Time && field.Step == method.Field(f).Step)))
                throw new RuleBroken("This entry comes from a sticker, so nobody types it in.");
            if (sample.AnalystId == by.Id)
                throw new NotAllowed("You did this test, so someone else has to say what the sheet shows.");
            if (!by.MayDecide && !was.NeedsPerson)
                throw new NotAllowed("The reading is settled. Only a quality officer can change it now.");

            c.Execute(
                "UPDATE entries SET value = @clean, confirmedBy = @Name WHERE sheetId = @Id AND key = @key",
                new
                {
                    clean,
                    by.Name,
                    sheet.Id,
                    key,
                }
            );
            var same = clean == was.Value;
            Audit.Add(
                c,
                by.Name,
                same ? "Reading confirmed" : "Reading corrected",
                sampleId,
                same ? $"{field.Label}: {clean ?? "blank"}." : $"{field.Label}: the reader saw {was.ReadValue ?? "blank"}, a person says {clean ?? "blank"}."
            );
            Comparison.Run(c, sampleId, Clock.Now());
        });
        await live.Changed("sample", sampleId);
    }

    public async Task DecideFinding(long id, bool confirm, string? reason, Person by)
    {
        var sampleId = db.Write(c =>
        {
            var f = Store.Finding(c, id);
            if (f.Status != "open")
                throw new Stale(f.DecidedBy is null ? "This problem was withdrawn." : $"{f.DecidedBy} already decided this one.");
            if (Store.Sample(c, f.SampleId).AnalystId == by.Id)
                throw new NotAllowed("You tested this sample, so someone else has to decide its problems.");
            if (!confirm && string.IsNullOrWhiteSpace(reason))
                throw new RuleBroken("Write a reason before you clear a problem.");
            c.Execute(
                "UPDATE findings SET status = @status, decidedBy = @Name, decidedAt = @now, reason = @reason WHERE id = @id",
                new
                {
                    status = confirm ? "confirmed" : "cleared",
                    by.Name,
                    now = Clock.Now(),
                    reason = reason?.Trim(),
                    id,
                }
            );
            Audit.Add(c, by.Name, confirm ? "Problem confirmed" : "Problem cleared", f.SampleId, $"{f.Title}. {reason?.Trim()}".TrimEnd());
            Comparison.Run(c, f.SampleId, Clock.Now());
            return f.SampleId;
        });
        await live.Changed("sample", sampleId);
    }

    /// <param name="sheetId">The sheet the person was looking at. If a newer one has come in, nothing is signed.</param>
    public async Task DecideSample(string id, bool approve, string? note, long? sheetId, int? seen, Person by)
    {
        // Checked again now, in case something changed since it became ready. This is saved on its own: a refusal below undoes
        // everything in its turn, and the officer would be told to decide a problem that is shown nowhere.
        var status = db.Write(c =>
        {
            Comparison.Run(c, id, Clock.Now());
            return Store.Sample(c, id).Status;
        });
        if (status is "review")
            await live.Changed("sample", id);
        db.Write(c =>
        {
            var s = Store.Sample(c, id);
            if (s.SignedOff)
                throw new Stale("This sample is already signed off.");
            if (s.AnalystId == by.Id)
                throw new NotAllowed("You tested this sample, so someone else has to sign it off.");
            if (s.Status != "ready")
                throw new RuleBroken(s.Status == "review" ? "Decide every open problem first." : "This test isn't finished yet.");
            if (!s.OnPaper && seen != Store.EventsOf(c, id).Count)
                throw new Stale("A new reading came in while you were looking. Look at it, then sign.");
            if (s.OnPaper && Store.LatestSheet(c, id)?.Id != sheetId)
                throw new Stale("A newer sheet was handed in while you were reading. Look at it, then sign.");
            if (approve)
                // The incubator may hang on another box than the one that read this plate.
                foreach (var boxId in Store.EventsOf(c, id).Concat(Readings.Temperatures(c, s)).Select(e => e.BoxId).Distinct().ToList())
                    if (Comparison.BoxProblems(c, boxId).Problems.Count > 0)
                        throw new RuleBroken(
                            $"The log of {boxId} was changed after it was signed. Nothing it recorded can be approved until that is explained."
                        );
            var confirmed = c.ExecuteScalar<int>("SELECT COUNT(*) FROM findings WHERE sampleId = @id AND status = 'confirmed'", new { id });
            if ((confirmed > 0 || !approve) && string.IsNullOrWhiteSpace(note))
                throw new RuleBroken(
                    approve ? "This sample has a confirmed problem. Write why it can still be approved." : "Write why the sample is rejected."
                );
            c.Execute(
                "UPDATE samples SET status = @status, decidedBy = @Name, decidedAt = @now, decisionNote = @note WHERE id = @id",
                new
                {
                    status = approve ? "approved" : "rejected",
                    by.Name,
                    now = Clock.Now(),
                    note = note?.Trim(),
                    id,
                }
            );
            Audit.Add(c, by.Name, approve ? "Sample approved" : "Sample rejected", id, string.IsNullOrWhiteSpace(note) ? "No problems found." : note.Trim());
        });
        await live.Changed("sample", id);
    }

    /// <summary>The free database is small, and on the public demo anyone can add pictures. Not set means no limit.</summary>
    void MustHaveRoom(NpgsqlConnection c)
    {
        if (config.GetValue<long?>("MostPictureMB") is not { } most)
            return;
        const string sql = "SELECT (SELECT COALESCE(SUM(OCTET_LENGTH(image)), 0) FROM sheets) + (SELECT COALESCE(SUM(OCTET_LENGTH(bytes)), 0) FROM photos)";
        if (c.ExecuteScalar<long>(sql) > most * 1_000_000)
            throw new RuleBroken("The practice lab is full of pictures. Start it again from the menu at the bottom left.");
    }

    static void MustBeOpen(SampleRow sample)
    {
        if (sample.SignedOff)
            throw new RuleBroken("This sample has been signed off, so its sheet is locked.");
    }
}

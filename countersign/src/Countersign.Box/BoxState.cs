using System.Security.Cryptography;
using Countersign.Core;

namespace Countersign.Box;

/// <summary>The box says no, with a reason the person at the bench can act on.</summary>
public sealed class BoxRefused(string message) : Exception(message);

/// <summary>A reading the box can print a sticker for, and how many times it already has.</summary>
public sealed record Printable(long Seq, string? SampleId, string? Step, int Prints);

/// <summary>Everything the box must still know after a power cut.</summary>
/// <param name="KeyMark">Which key signed this. A file left over from an older key is ignored.</param>
public sealed record Memory(List<BoxEvent> Events, List<PhotoUpload> Photos, long LastSeq, string? LastHash, string? KeyMark);

/// <summary>The box's key, its signed log and the records still waiting to be sent. One lock guards all of it.</summary>
public sealed class BoxState
{
    const int BatchBytes = 8_000_000;
    const int BatchSize = 20,
        PrintableKept = 500;

    readonly object gate = new();
    readonly SemaphoreSlim loading = new(1, 1);
    readonly IHttpClientFactory http;
    readonly ILogger<BoxState> log;
    readonly string keyFile,
        memoryFile,
        stickerFile;
    readonly string? joinCode;
    List<BoxEvent> outbox = [];
    Dictionary<string, byte[]> photos = [];
    Dictionary<long, Printable> printable = [];
    HashSet<(string? Machine, string? Sha)> signed = []; // the photos and files signed since the start, or still waiting then
    ECDsa? key;
    BoxLog? chain;
    long lastSent;

    public string BoxId { get; }
    public bool Online { get; set; } = true; // the practice network cable
    public bool PrinterOn { get; set; } = true; // the sticker printer's switch
    public bool Connected { get; private set; } // whether the server answered last time
    public string? Problem { get; private set; }
    public bool Joined => chain is not null;
    public int Waiting
    {
        get
        {
            lock (gate)
                return outbox.Count;
        }
    }
    public long LastSeq
    {
        get
        {
            lock (gate)
                return chain?.LastSeq ?? 0;
        }
    }

    public BoxState(IConfiguration config, IHttpClientFactory http, ILogger<BoxState> log, IHostEnvironment env)
    {
        (this.http, this.log) = (http, log);
        BoxId = config["BoxId"] ?? "BOX-01";
        joinCode = config["JoinCode"];
        var folder = Path.GetFullPath(config["DataFolder"] ?? Path.Combine(env.ContentRootPath, "..", "..", "data"));
        // On a real box the key is made inside a security chip and can't be read out. This file stands in for the chip.
        keyFile = Path.Combine(config["KeyFolder"] ?? Path.Combine(folder, "box-keys"), $"{BoxId}.key");
        memoryFile = Path.Combine(folder, $"{BoxId}.outbox.json");
        stickerFile = Path.Combine(folder, $"{BoxId}.stickers.json");
    }

    /// <summary>
    /// Picks up where the box stopped. Its own memory comes first, so after a power cut it can work without the network.
    /// The server is asked only when there is no memory yet.
    /// </summary>
    /// <param name="forget">Practice lab only: start again with nothing.</param>
    public async Task Load(bool forget = false)
    {
        await loading.WaitAsync();
        try
        {
            lock (gate)
                chain = null;
            if (forget)
            {
                File.Delete(memoryFile);
                File.Delete(stickerFile);
            }
            if (!File.Exists(keyFile) && !await Join())
                return;

            var fresh = ECDsa.Create();
            fresh.ImportPkcs8PrivateKey(Convert.FromBase64String(await File.ReadAllTextAsync(keyFile)), out _);
            var memory = SafeFile.Read<Memory>(memoryFile);
            if (memory?.KeyMark is { } mark && mark != MarkOf(fresh))
                memory = null;
            var (seq, hash) =
                memory is { LastSeq: > 0, LastHash: { } last } ? (memory.LastSeq, last)
                : memory is { Events: [.., var newest] } ? (newest.Seq, newest.Hash)
                : await AskServer();
            var stickers = memory is null ? null : SafeFile.Read<List<Printable>>(stickerFile);

            lock (gate)
            {
                key?.Dispose();
                key = fresh;
                outbox = memory?.Events ?? [];
                photos = (memory?.Photos ?? []).DistinctBy(p => p.Sha).ToDictionary(p => p.Sha, p => p.Bytes);
                printable = (stickers ?? []).ToDictionary(p => p.Seq);
                signed = [.. outbox.Where(e => e.PhotoSha is not null).Select(e => (e.Machine, e.PhotoSha))];
                chain = new(BoxId, fresh, seq, hash);
            }
            Problem = null;
            log.LogInformation("{Box} is ready at record {Seq}, with {Waiting} waiting to be sent.", BoxId, LastSeq, Waiting);
        }
        catch (System.Text.Json.JsonException e)
        {
            // Starting again from the server's number could reuse numbers this box already signed, so a person decides.
            Problem = "This box's memory is damaged. Don't use it until it has been checked.";
            log.LogError(e, "Could not read {File}.", memoryFile);
        }
        finally
        {
            loading.Release();
        }
    }

    async Task<(long, string)> AskServer()
    {
        var head = await Head();
        return (head.LastSeq, head.LastHash);
    }

    public async Task<Head> Head() =>
        await http.CreateClient("server").GetFromJsonAsync<Head>($"/api/boxes/{BoxId}/head") ?? throw new HttpRequestException("The server sent no answer.");

    /// <summary>First start of a new box: make a key here, and send only the public half with a one-time code.</summary>
    async Task<bool> Join()
    {
        if (joinCode is null)
        {
            Problem = "This box has no key yet. Add it in Countersign, then start it with the joining code.";
            return false;
        }
        // Saved before it is sent. If the power goes in between, the next try offers the same key, and the server takes it as the same join.
        var offered = keyFile + ".offered";
        using var fresh = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(offered))
            fresh.ImportPkcs8PrivateKey(Convert.FromBase64String(await File.ReadAllTextAsync(offered)), out _);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
            await File.WriteAllTextAsync(offered, Convert.ToBase64String(fresh.ExportPkcs8PrivateKey()));
        }
        var request = new
        {
            boxId = BoxId,
            code = joinCode,
            publicKey = Convert.ToBase64String(fresh.ExportSubjectPublicKeyInfo()),
        };
        var answer = await http.CreateClient("server").PostAsJsonAsync("/api/boxes/enrol", request);
        if (!answer.IsSuccessStatusCode)
        {
            Problem = "The joining code was refused.";
            return false;
        }
        File.Move(offered, keyFile);
        return true;
    }

    /// <summary>Signs one reading and keeps it until the server has it.</summary>
    /// <param name="photo">A photo or a results file, kept with the record.</param>
    /// <param name="at">For a machine that kept its own log while the box was off. Otherwise the time is now.</param>
    public BoxEvent Record(
        string type,
        string? sampleId,
        string? step,
        double? value = null,
        string? unit = null,
        byte[]? photo = null,
        string? machine = null,
        long? at = null
    )
    {
        lock (gate)
        {
            if (chain is null)
                throw new BoxRefused(Problem ?? "The box is still starting.");
            var sha = photo is null ? null : EventChain.Sha(photo);
            BoxEvent e;
            try
            {
                e = chain.Record(type, at ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), sampleId, step, value, unit, sha, machine);
            }
            catch (ArgumentException x)
            {
                throw new BoxRefused(x.Message);
            }
            outbox.Add(e);
            if (photo is not null)
            {
                photos[sha!] = photo;
                signed.Add((machine, sha));
            }
            Save(); // on disk before anyone is told it worked, so a power cut can't lose it
            return e;
        }
    }

    /// <summary>Whether this machine's file is already in a record. After a power cut, the record can be there and the machine's own list not.</summary>
    public bool HasSigned(string machine, string sha)
    {
        lock (gate)
            return signed.Contains((machine, sha));
    }

    /// <summary>Records a reading and, when the printer is on, prints its sticker.</summary>
    public List<BoxEvent> RecordAndPrint(string type, string? sampleId, string? step, double value, string unit, string? machine = null)
    {
        lock (gate)
        {
            var reading = Record(type, sampleId, step, value, unit, machine: machine);
            printable[reading.Seq] = new(reading.Seq, sampleId, step, 0);
            foreach (var old in printable.Keys.Order().SkipLast(PrintableKept).ToList())
                printable.Remove(old);
            SafeFile.Write(stickerFile, printable.Values);
            return PrinterOn ? [reading, Print(reading.Seq)] : [reading];
        }
    }

    /// <summary>Every print is a signed record too, so a second copy can't be made quietly.</summary>
    public BoxEvent Print(long seq)
    {
        lock (gate)
        {
            if (!PrinterOn)
                throw new BoxRefused("The sticker printer is off.");
            if (!printable.TryGetValue(seq, out var p))
                throw new BoxRefused("The box no longer holds that reading, so it can't print it.");
            p = p with { Prints = p.Prints + 1 };
            var e = Record(EventTypes.Label, p.SampleId, p.Step, seq, $"print {p.Prints}");
            printable[seq] = p;
            SafeFile.Write(stickerFile, printable.Values);
            return e;
        }
    }

    public async Task Send(CancellationToken ct)
    {
        if (!Joined)
        {
            await Load();
            return;
        }
        if (!Online)
        {
            Connected = false;
            return;
        }
        Delivery d;
        lock (gate)
        {
            // With nothing to send, say hello now and then, so the server can tell "quiet" from "unplugged".
            if (outbox.Count == 0 && Connected && Environment.TickCount64 - lastSent < 5000)
                return;
            var batch = new List<BoxEvent>();
            var size = 0;
            foreach (var e in outbox.Take(BatchSize))
            {
                // The server refuses a delivery that is too big, so one day of photos taken offline goes in several.
                size += e.PhotoSha is not null && photos.TryGetValue(e.PhotoSha, out var picture) ? picture.Length : 0;
                if (batch.Count > 0 && size > BatchBytes)
                    break;
                batch.Add(e);
            }
            var shas = batch.Select(e => e.PhotoSha).OfType<string>().Distinct().Where(photos.ContainsKey);
            d = new(BoxId, batch, [.. shas.Select(sha => new PhotoUpload(sha, photos[sha]))]);
        }
        var answer = await http.CreateClient("server").PostAsJsonAsync("/api/boxes/deliver", d, ct);
        answer.EnsureSuccessStatusCode();
        var receipt = await answer.Content.ReadFromJsonAsync<Receipt>(ct) ?? throw new HttpRequestException("The server sent no receipt.");
        Connected = true;
        lastSent = Environment.TickCount64;
        lock (gate)
        {
            if (outbox.RemoveAll(e => e.Seq <= receipt.AcceptedUpTo) > 0)
            {
                foreach (var sha in photos.Keys.Except(outbox.Select(e => e.PhotoSha).OfType<string>()).ToList())
                    photos.Remove(sha);
                Save();
            }
            // The server once confirmed these records and no longer has them, so somebody removed them there.
            var lost = outbox.Count == 0 && chain is not null && receipt.AcceptedUpTo < chain.LastSeq;
            Problem = receipt.Problem
                ?? (lost ? $"The server has lost records. It ends at {receipt.AcceptedUpTo}, and this box signed up to {chain!.LastSeq}." : null);
        }
    }

    public void Lost() => Connected = false;

    void Save() =>
        SafeFile.Write(memoryFile, new Memory(outbox, [.. photos.Select(p => new PhotoUpload(p.Key, p.Value))], chain!.LastSeq, chain.LastHash, MarkOf(key!)));

    static string MarkOf(ECDsa key) => EventChain.Sha(key.ExportSubjectPublicKeyInfo())[..16];
}

/// <summary>Sends waiting records, oldest first, and keeps trying whatever goes wrong. If this loop died, the box would look fine and deliver nothing.</summary>
public sealed class Sender(BoxState box, ILogger<Sender> log) : BackgroundService
{
    const int Quick = 300,
        Slow = 5000;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var pause = Quick;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await box.Send(stop);
                pause = box.Problem is null ? Quick : Slow; // a refused record won't be accepted 300 ms later either
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                if (e is not (HttpRequestException or TaskCanceledException))
                    log.LogError(e, "Sending failed. Records are kept here, and it will be tried again.");
                else if (pause == Quick)
                    log.LogWarning("The server can't be reached. Records are kept here until it can.");
                box.Lost();
                pause = Math.Min(pause * 2, Slow);
            }
            await Task.Delay(pause, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }
}

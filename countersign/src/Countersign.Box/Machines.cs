using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Countersign.Core;

namespace Countersign.Box;

/// <summary>What the box knows about one machine plugged into it.</summary>
/// <param name="WayIn">port, file or camera.</param>
/// <param name="Problem">What the box couldn't read from it, in words for the person at the bench.</param>
public sealed record MachineView(string Id, string Name, string WayIn, long? LastAt, string? LastText, string? Problem = null);

/// <summary>Something the box can read. However it is read, what comes out is one signed reading with the machine's name on it.</summary>
public interface IMachine
{
    MachineView View { get; }
}

/// <summary>
/// Which sample is on the bench, and which step is being done. A machine only sends a number. This is how the box knows what the number is for.
/// </summary>
public sealed class Bench
{
    const int LongestBy = 40;

    static readonly TimeSpan Grace = TimeSpan.FromSeconds(3); // a page that only lost its connection is back by then
    readonly object gate = new();
    readonly Dictionary<string, int> watching = []; // the open live connections of each page
    (string? SampleId, string? Step, string? Type, string? By) now;

    /// <summary>The page that has the bench. Empty after a start, so a page can tell that the box forgot its test.</summary>
    public string? By
    {
        get
        {
            lock (gate)
                return now.By;
        }
    }

    /// <param name="sampleId">Empty to free the bench.</param>
    /// <param name="type">The kind of reading this step waits for.</param>
    /// <param name="by">A random word the page picked for itself.</param>
    public void Set(string? sampleId, string? step, string? type, string? by = null)
    {
        if (by?.Length > LongestBy)
            throw new BoxRefused($"A page's own word can have at most {LongestBy} letters.");
        lock (gate)
        {
            if (sampleId is not null)
                now = (sampleId, step, type, by);
            else if (by is null || by == now.By) // a page that closes must not free a bench another page has taken since
                now = default;
        }
    }

    /// <summary>A page began to listen to the box.</summary>
    public void Arrived(string by)
    {
        lock (gate)
            watching[by] = watching.GetValueOrDefault(by) + 1;
    }

    /// <summary>A page stopped listening. A closed tab or a sleeping phone never says goodbye, so the bench is freed for it.</summary>
    public async Task Left(string by)
    {
        lock (gate)
            if (--watching[by] == 0)
                watching.Remove(by);
        await Task.Delay(Grace);
        lock (gate)
            if (now.By == by && !watching.ContainsKey(by))
                now = default;
    }

    /// <summary>Whether this page has the bench. A page that gives no word is known by its sample.</summary>
    public bool IsHeldBy(string? by, string? sampleId)
    {
        lock (gate)
            return by is null ? now.SampleId == sampleId : now.By == by;
    }

    /// <summary>The sample on the bench, and the step if it was waiting for this kind of reading.</summary>
    public (string? SampleId, string? Step) For(string type)
    {
        lock (gate)
            return (now.SampleId, now.Type == type ? now.Step : null);
    }
}

/// <summary>One line from a machine, understood.</summary>
/// <param name="Done">False while the number is still moving. Only a finished reading is signed.</param>
public sealed record PortLine(string Type, double Value, string Unit, bool Done);

/// <summary>A machine read through the port its maker put there. Nobody presses anything: a finished reading is signed as it arrives.</summary>
public sealed class PortMachine(string id, string name, IPortLink link, Func<string, PortLine?> parse, BoxState box, Bench bench, ILogger log)
    : BackgroundService,
        IMachine
{
    public const string NotUnderstood = "The box didn't understand the last line this machine sent, so nothing was recorded from it.";

    MachineView view = new(id, name, "port", null, null);

    public MachineView View => view;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await foreach (var line in link.Lines(stop))
                    Heard(line);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("{Machine} can't be read: {Reason}", id, e.Message);
            }
            await Task.Delay(3000, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    public BoxEvent? Heard(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;
        // A line the box doesn't understand is shown on the machine's page, and never guessed at.
        var understood = parse(line);
        view = view with
        {
            LastAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            LastText = line.Trim(),
            Problem = understood is null ? NotUnderstood : null,
        };
        if (understood is not { Done: true } r)
            return null;
        var (sampleId, step) = r.Type == EventTypes.Temperature ? (null, null) : bench.For(r.Type);
        return box.Record(r.Type, sampleId, step, r.Value, r.Unit, machine: id);
    }
}

/// <summary>What a results file says.</summary>
public sealed record FileResult(string SampleId, double Value, string Unit);

/// <summary>
/// A machine that saves its results as files. The box watches the folder and takes a copy of each file as it appears.
/// Some machines use one file name every time, so without the copy each result would wipe out the one before it.
/// </summary>
public sealed class FileMachine(string id, string name, string folder, string type, string step, Func<string, FileResult?> parse, BoxState box, ILogger log)
    : BackgroundService,
        IMachine
{
    const int MostBytes = 1_000_000,
        Patience = 5; // looks, about 2 seconds. A file the machine is still writing is whole by then
    const string NoFolder = "The box can't read or write in this machine's folder.";
    readonly string memory = Path.Combine(folder, ".taken.json");
    readonly HashSet<string> taken = [.. SafeFile.Read<List<string>>(Path.Combine(folder, ".taken.json")) ?? []];
    readonly SortedDictionary<string, (int Looks, string Why)> stuck = [];
    MachineView view = new(id, name, "file", null, null);

    public MachineView View => view;

    public string Folder => folder;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Look();
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                if (view.Problem != NoFolder)
                    log.LogWarning("{Machine}'s folder can't be read: {Reason}", id, e.Message);
                view = view with { Problem = NoFolder };
            }
            await Task.Delay(400, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    /// <summary>Takes every file it hasn't taken before. The same name with different content is a new result.</summary>
    public List<BoxEvent> Look()
    {
        var found = new List<BoxEvent>();
        if (!box.Joined)
            return found;
        var files = Directory.EnumerateFiles(folder, "*.csv").Order().ToList();
        foreach (var gone in stuck.Keys.Except(files).ToList())
            stuck.Remove(gone);
        foreach (var path in files)
        {
            var before = taken.Count;
            try
            {
                if (Take(path) is { } e)
                    found.Add(e);
                stuck.Remove(path);
            }
            catch (Exception e) // whatever is wrong with this file, the next one still gets its turn
            {
                NotTaken(path, e);
            }
            if (taken.Count > before)
                SafeFile.Write(memory, taken); // outside the try, because if this fails the file isn't to blame
        }
        var named = stuck.Where(s => s.Value.Looks >= Patience).Take(3).Select(s => $"{Path.GetFileName(s.Key)} wasn't recorded, because {s.Value.Why}.");
        view = view with { Problem = string.Join(" ", named) is { Length: > 0 } problem ? problem : null };
        return found;
    }

    BoxEvent? Take(string path)
    {
        if (new FileInfo(path).Length > MostBytes)
            throw new InvalidDataException("it is bigger than 1 MB");
        var bytes = File.ReadAllBytes(path);
        var mark = EventChain.Sha(bytes);
        if (taken.Contains(mark))
            return null;
        var r = parse(Encoding.UTF8.GetString(bytes)) ?? throw new InvalidDataException("the box can't find a result in it");
        BoxEvent? e = null;
        if (!box.HasSigned(id, mark))
        {
            e = box.Record(type, r.SampleId, step, r.Value, r.Unit, bytes, id);
            view = view with
            {
                LastAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                LastText = $"{Path.GetFileName(path)}: {r.Value.ToString(CultureInfo.InvariantCulture)} {r.Unit}",
            };
        }
        taken.Add(mark);
        return e;
    }

    /// <summary>"Out of range" is a result too. The next file may replace this one, so it is signed as it is, with no number and no test.</summary>
    void Keep(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length > 0 && taken.Add("unread " + EventChain.Sha(bytes)))
            box.Record(type, null, null, photo: bytes, machine: id);
    }

    /// <summary>Half a file looks like a bad one, so a file is named only after it has stayed that way for a few looks.</summary>
    void NotTaken(string path, Exception e)
    {
        var looks = stuck.GetValueOrDefault(path).Looks + 1;
        var why = e switch
        {
            InvalidDataException => e.Message,
            BoxRefused => "its sample name or unit is too long or has a sign in it that a record can't hold",
            _ => "the box can't open it",
        };
        stuck[path] = (looks, why);
        if (looks == Patience && e is InvalidDataException && new FileInfo(path).Length <= MostBytes)
            Keep(path);
        if (looks == Patience)
            log.LogWarning("{Machine}: {File} wasn't recorded: {Reason}", id, Path.GetFileName(path), e.Message);
    }
}

/// <summary>A camera pointed at something with no way out: a germ plate, or the display of a simple machine.</summary>
public sealed class CameraMachine(string id, string name) : IMachine
{
    MachineView view = new(id, name, "camera", null, null);

    public MachineView View => view;

    public void Took(string what) => view = view with { LastAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), LastText = what };
}

/// <summary>
/// How each machine's text is read. The scale uses its maker's published format (see ScaleProtocol). These layouts are our own
/// stand-ins, because we had no real machine to copy them from. Supporting a real model means writing one small function like these.
/// </summary>
public static class Formats
{
    /// <summary>"PH-01,6.82,pH,25.1 C,STEADY". MOVING while the number still changes.</summary>
    public static PortLine? Acidity(string line) =>
        line.Trim().Split(',') is [_, var v, "pH", _, var state] && Number(v) is { } n ? new(EventTypes.Value, n, "pH", state == "STEADY") : null;

    /// <summary>"AS-01,DONE,1000,L". Sent once, when the sampler has drawn its air.</summary>
    public static PortLine? AirSampler(string line) =>
        line.Trim().Split(',') is [_, var state, var v, "L"] && Number(v) is { } n ? new(EventTypes.Run, n, "L", state == "DONE") : null;

    /// <summary>"IN-01,32.4,C".</summary>
    public static PortLine? Incubator(string line) =>
        line.Trim().Split(',') is [_, var v, "C"] && Number(v) is { } n ? new(EventTypes.Temperature, n, "°C", true) : null;

    /// <summary>A results file: one "name,value" on each line, and the result on the last, with its unit.</summary>
    public static FileResult? Results(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(',')).ToList();
        var sample = lines.FirstOrDefault(l => l is ["Sample", _])?[1];
        return sample is not null && lines is [.., ["Result", var v, var unit]] && Number(v) is { } n ? new(sample, n, unit) : null;
    }

    static double? Number(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}

/// <summary>A made-up machine on a cable. It sends what it is told to, a line at a time.</summary>
public sealed class PracticePort : IPortLink
{
    readonly Channel<(string Line, int WaitMs)> lines = Channel.CreateBounded<(string, int)>(
        new BoundedChannelOptions(60) { FullMode = BoundedChannelFullMode.DropOldest }
    );

    public bool IsReal => false;

    public void Send(string line, int waitMs = 0) => lines.Writer.TryWrite((line, waitMs));

    public async IAsyncEnumerable<string> Lines([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var (line, wait) in lines.Reader.ReadAllAsync(ct))
        {
            await Task.Delay(wait, ct);
            yield return line;
        }
    }
}

/// <summary>
/// Speaks for the practice incubator: a temperature every hour. The free host sleeps when nobody visits, and a real incubator would
/// not, so at the start it also hands over what it logged while the box was off.
/// </summary>
public sealed class PracticeIncubator(PracticePort port, BoxState box) : BackgroundService
{
    const long Hour = 3_600_000;
    const int MostDays = 40;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!box.Joined) // nothing can be signed before that
            await Task.Delay(500, stop);
        if (await LastHeat(stop) is { } last)
            CatchUp(last, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        using var hour = new PeriodicTimer(TimeSpan.FromHours(1));
        do port.Send($"IN-01,{Warmth().ToString("F1", CultureInfo.InvariantCulture)},C");
        while (await hour.WaitForNextTickAsync(stop));
    }

    /// <summary>After a restart the box is often awake before the server is, so it asks until it gets an answer.</summary>
    async Task<long?> LastHeat(CancellationToken stop)
    {
        while (true)
        {
            try
            {
                return (await box.Head()).LastHeat;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
            {
                await Task.Delay(3000, stop);
            }
        }
    }

    /// <summary>One temperature for every four hours it missed, with the time the incubator measured it.</summary>
    public void CatchUp(long last, long now)
    {
        for (var at = Math.Max(last, now - MostDays * 24 * Hour) + 4 * Hour; at < now; at += 4 * Hour)
            box.Record(EventTypes.Temperature, null, null, Math.Round(Warmth(), 1), "°C", machine: MachineList.Incubator, at: at);
    }

    static double Warmth() => 32 + Random.Shared.NextDouble();
}

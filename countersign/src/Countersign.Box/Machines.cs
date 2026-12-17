using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Countersign.Core;

namespace Countersign.Box;

/// <summary>What the box knows about one machine plugged into it.</summary>
/// <param name="WayIn">port, file or camera.</param>
public sealed record MachineView(string Id, string Name, string WayIn, long? LastAt, string? LastText);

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
    readonly object gate = new();
    (string? SampleId, string? Step, string? Type) now;

    /// <param name="type">The kind of reading this step waits for.</param>
    public void Set(string? sampleId, string? step, string? type)
    {
        lock (gate)
            now = (sampleId, step, type);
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
        // A line the box doesn't understand is shown on the machine's page, and never guessed at.
        view = view with { LastAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), LastText = line.Trim() };
        if (parse(line) is not { Done: true } r)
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
    const int MostBytes = 1_000_000;
    readonly string memory = Path.Combine(folder, ".taken.json");
    readonly HashSet<string> taken = [];
    MachineView view = new(id, name, "file", null, null);

    public MachineView View => view;

    public string Folder => folder;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        taken.UnionWith(SafeFile.Read<List<string>>(memory) ?? []);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Look();
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("{Machine}'s folder can't be read: {Reason}", id, e.Message);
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
        foreach (var path in Directory.EnumerateFiles(folder, "*.csv").Order())
        {
            byte[] bytes;
            try
            {
                if (new FileInfo(path).Length > MostBytes)
                    continue;
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                continue; // the machine is still writing it. It will be there next time
            }
            var mark = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (bytes.Length == 0 || taken.Contains(mark))
                continue;
            var text = Encoding.UTF8.GetString(bytes);
            if (parse(text) is not { } r)
                continue; // half a file, or not a result
            found.Add(box.Record(type, r.SampleId, step, r.Value, r.Unit, bytes, id));
            taken.Add(mark);
            SafeFile.Write(memory, taken);
            view = view with
            {
                LastAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                LastText = $"{Path.GetFileName(path)}: {r.Value.ToString(CultureInfo.InvariantCulture)} {r.Unit}",
            };
        }
        return found;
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

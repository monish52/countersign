using System.IO.Ports;
using System.Runtime.CompilerServices;
using Countersign.Core;

namespace Countersign.Box;

/// <summary>A cable with a machine on the other end, sending lines of text.</summary>
public interface IPortLink
{
    bool IsReal { get; }
    IAsyncEnumerable<string> Lines(CancellationToken ct);
}

/// <summary>A real machine on a serial port. Not yet tried on one.</summary>
/// <param name="ask">What to send first, for a machine that speaks only when asked. The box never sends anything that could change the machine.</param>
public sealed class SerialLink(string port, string? ask = null) : IPortLink
{
    public bool IsReal => true;

    public async IAsyncEnumerable<string> Lines([EnumeratorCancellation] CancellationToken ct)
    {
        using var serial = new SerialPort(port, 9600, Parity.None, 8, StopBits.One) { NewLine = "\r\n" };
        serial.Open();
        if (ask is not null)
            serial.WriteLine(ask);
        using var reader = new StreamReader(serial.BaseStream);
        while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
            yield return line;
    }
}

/// <summary>A made-up scale that sends the same text a real one would, including the wobble before it settles.</summary>
public sealed class PracticeScale : IPortLink
{
    readonly object gate = new();
    double target,
        shown;
    string unit = "mg";
    int decimals = 2,
        settling;

    public bool IsReal => false;

    public void Put(double value, string u, int dp)
    {
        lock (gate)
            (target, unit, decimals, settling) = (value, u, dp, 9);
    }

    public void TakeOff()
    {
        lock (gate)
            (target, settling) = (0, 4);
    }

    string Next()
    {
        lock (gate)
        {
            if (settling > 0)
            {
                settling--;
                shown += (target - shown) * 0.55;
                if (settling == 0)
                    shown = target;
            }
            var wobble = settling > 0 ? (Random.Shared.NextDouble() - 0.5) * target * 0.004 : 0;
            return ScaleProtocol.Format(settling == 0, shown + wobble, unit, decimals);
        }
    }

    public async IAsyncEnumerable<string> Lines([EnumeratorCancellation] CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            yield return Next();
            await Task.Delay(140, ct);
        }
    }
}

/// <summary>Listens to the scale and notices when a weight settles and is taken off without being saved.</summary>
public sealed class ScaleWatcher(IPortLink link, BoxState box, ILogger<ScaleWatcher> log) : BackgroundService
{
    // The scale's loop and the screen's requests both touch these, so every use is under the lock.
    readonly object gate = new();
    (string? SampleId, string? Step) work;
    (double Value, string Unit)? unsaved;
    bool saved,
        byItself;
    ScaleLine now = new(false, 0, "mg");
    string lastLine = "";
    long? heardAt;

    public const string Machine = "SC-01";

    public bool IsReal => link.IsReal;

    public MachineView View
    {
        get
        {
            lock (gate)
                return new(Machine, "Scale", "port", heardAt, lastLine);
        }
    }

    public (ScaleLine Line, string Text) Reading
    {
        get
        {
            lock (gate)
                return (now, lastLine);
        }
    }

    static bool IsEmpty(ScaleLine r) => Math.Abs(r.Value) < 0.001;

    /// <summary>The person has moved to this step. Adding more powder in the same step is still the same weighing.</summary>
    /// <param name="recordByItself">For a test without paper: a steady weight is signed at once, and nobody presses anything.</param>
    public void WorkingOn(string sampleId, string step, bool recordByItself = false)
    {
        lock (gate)
        {
            if (work == (sampleId, step))
                return;
            Leave();
            (work, saved, byItself) = ((sampleId, step), false, recordByItself);
        }
    }

    /// <summary>Signs the settled weight, once for each time something is put on the scale.</summary>
    public List<BoxEvent> Save(string sampleId, string step)
    {
        lock (gate)
        {
            if (!now.Stable || IsEmpty(now))
                throw new BoxRefused("Wait for the weight to settle.");
            if (saved)
                throw new BoxRefused("This weight is already saved. Take it off before you weigh again.");
            var records = box.RecordAndPrint(EventTypes.Weight, sampleId, step, now.Value, now.Unit, Machine);
            (saved, unsaved) = (true, null); // only after it was recorded, so a failure still counts as unsaved
            return records;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await foreach (var line in link.Lines(stop))
                    if (ScaleProtocol.Parse(line) is { } r)
                        Heard(line, r);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("The scale can't be read: {Reason}", e.Message);
            }
            await Task.Delay(3000, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    public void Heard(string line, ScaleLine r)
    {
        lock (gate)
        {
            (lastLine, now, heardAt) = (line, r, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            if (!r.Stable)
                return;
            if (!IsEmpty(r) && !saved && byItself && work is { SampleId: { } sample, Step: { } step })
            {
                box.Record(EventTypes.Weight, sample, step, r.Value, r.Unit, machine: Machine);
                saved = true;
            }
            else if (!IsEmpty(r) && !saved)
                unsaved = (r.Value, r.Unit);
            else if (IsEmpty(r))
            {
                Leave();
                saved = false;
            }
        }
    }

    void Leave()
    {
        if (unsaved is not { } u || work.SampleId is null)
            return;
        box.Record(EventTypes.WeightUnsaved, work.SampleId, work.Step, u.Value, u.Unit, machine: Machine);
        unsaved = null;
    }
}

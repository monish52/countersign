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
    bool emptyFirst;

    public bool IsReal => false;

    /// <param name="afterEmpty">Show an empty pan once before this weight, as if the dish from the last step was taken off first.</param>
    public void Put(double value, string u, int dp, bool afterEmpty = false)
    {
        lock (gate)
        {
            (target, unit, decimals, settling) = (value, u, dp, 9);
            emptyFirst |= afterEmpty;
        }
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
            if (emptyFirst)
            {
                (emptyFirst, shown) = (false, 0);
                return ScaleProtocol.Format(true, 0, unit, decimals);
            }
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

/// <summary>Listens to the scale. Every weight that settles is recorded: saved, or as one that was taken off without being saved.</summary>
public sealed class ScaleWatcher(IPortLink link, BoxState box, ILogger<ScaleWatcher> log) : BackgroundService
{
    // The scale's loop and the screen's requests both touch these, so every use is under the lock.
    readonly object gate = new();
    (string? SampleId, string? Step) work;
    ScaleLine? signed, // what is on the pan and already in a record
        unsaved; // what settled on the pan and is in no record yet
    bool byItself,
        clearFirst,
        moved; // the scale has said "moving" since the last weight was signed
    ScaleLine now = new(false, 0, "mg");
    string lastLine = "";
    long? heardAt;
    string? problem;

    public const string Machine = "SC-01";

    public bool IsReal => link.IsReal;

    public MachineView View
    {
        get
        {
            lock (gate)
                return new(Machine, "Scale", "port", heardAt, lastLine, problem);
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

    /// <summary>What is on the pan was put there for the step before, so nothing is signed for this one until the pan has been empty.</summary>
    public bool ClearFirst
    {
        get
        {
            lock (gate)
                return clearFirst;
        }
    }

    /// <summary>A scale set to zero with the dish on it shows less than nothing once the dish is lifted off.</summary>
    static bool IsEmpty(ScaleLine r) => r.Value < 0.001;

    /// <summary>More than 0.1 % apart. Less than that is only the last digit flickering.</summary>
    static bool Differs(ScaleLine a, ScaleLine b) => a.Unit != b.Unit || Math.Abs(a.Value - b.Value) > a.Value * 0.001;

    /// <summary>The person has moved to this step. Adding more powder in the same step is still the same weighing.</summary>
    /// <param name="sampleId">Empty when no test is open.</param>
    /// <param name="recordByItself">For a test without paper: a steady weight is signed at once, and nobody presses anything.</param>
    public void WorkingOn(string? sampleId, string? step, bool recordByItself = false)
    {
        lock (gate)
        {
            if (work != (sampleId, step))
            {
                Leave();
                work = (sampleId, step);
                clearFirst = heardAt is not null && !(now.Stable && IsEmpty(now));
            }
            byItself = recordByItself;
        }
    }

    /// <summary>Signs the settled weight, once for each time something is put on the scale.</summary>
    public List<BoxEvent> Save(string? sampleId, string? step)
    {
        lock (gate)
        {
            if (!now.Stable || IsEmpty(now))
                throw new BoxRefused("Wait for the weight to settle.");
            if (clearFirst)
                throw new BoxRefused("This was on the scale before this step. Take it off first.");
            if (signed is not null)
                throw new BoxRefused("This weight is already saved. Take it off before you weigh again.");
            var records = box.RecordAndPrint(EventTypes.Weight, sampleId, step, now.Value, now.Unit, Machine);
            (signed, unsaved, moved) = (now, null, false); // only after it was recorded, so a failure still counts as unsaved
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
                    Heard(line);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("The scale can't be read: {Reason}", e.Message);
            }
            await Task.Delay(3000, stop).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    public void Heard(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        if (ScaleProtocol.Parse(line) is { } r)
        {
            Heard(line, r);
            return;
        }
        lock (gate)
        {
            (lastLine, heardAt, problem) = (line.Trim(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), PortMachine.NotUnderstood);
            now = now with { Stable = false }; // the last weight may not be what is on it any more
        }
    }

    public void Heard(string line, ScaleLine r)
    {
        lock (gate)
        {
            (lastLine, now, heardAt, problem) = (line, r, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null);
            if (!r.Stable)
            {
                moved = true;
                return;
            }
            if (IsEmpty(r))
            {
                Leave();
                (signed, clearFirst) = (null, false);
            }
            else if (signed is null && !clearFirst && byItself && work is { SampleId: { } sample, Step: { } step })
            {
                box.Record(EventTypes.Weight, sample, step, r.Value, r.Unit, machine: Machine);
                (signed, unsaved, moved) = (r, null, false);
            }
            // Dried powder takes up water from the air, so a weight that creeps while the scale stays steady is still the same one.
            else if (signed is null || (moved && Differs(signed, r)))
            {
                if (signed is not null && unsaved is not null && Differs(unsaved, r))
                    Leave(); // this one settled too, before it changed again
                unsaved = r;
            }
        }
    }

    /// <summary>Signs a weight nobody saved, for the test that was open when it settled. With no test open it belongs to none.</summary>
    void Leave()
    {
        if (unsaved is not { } u)
            return;
        box.Record(EventTypes.WeightUnsaved, work.SampleId, work.Step, u.Value, u.Unit, machine: Machine);
        (signed, unsaved, moved) = (u, null, false); // it may still be on the pan, and once is enough
    }
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Flasher.Usb;

/// <summary>One transfer a <see cref="ScriptedUsbLink"/> expects, and what the device answers; <see cref="Fails"/> makes it fail instead.</summary>
public abstract record UsbStep
{
    /// <summary>The failure the transfer ends in (a timeout, a stall); null: it works.</summary>
    public UsbFailure? Fails { get; init; }
}

/// <summary>A write of exactly <paramref name="Data"/> to the OUT endpoint <paramref name="Endpoint"/>.</summary>
public sealed record UsbWrite(int Endpoint, byte[] Data) : UsbStep;

/// <summary>A read from the IN endpoint <paramref name="Endpoint"/>, which <paramref name="Reply"/> answers.</summary>
public sealed record UsbRead(int Endpoint, byte[] Reply) : UsbStep;

/// <summary>A control request whose data comes from the device: <paramref name="Reply"/>; <paramref name="Asked"/> the length asked for, when it must be that.</summary>
public sealed record UsbControlIn(UsbRequest Request, byte[] Reply, int? Asked = null) : UsbStep;

/// <summary>A control request that sends exactly <paramref name="Data"/>.</summary>
public sealed record UsbControlOut(UsbRequest Request, byte[] Data) : UsbStep;

/// <summary>
/// A fake device that expects transfers in an exact order (a script: written from a protocol's documents, or recorded
/// from a real programmer with <see cref="UsbHost.TraceVariable"/> and read with <see cref="FromTrace"/>) and answers
/// each as the script says. A transfer other than the next one expected throws a <see cref="UsbScriptException"/> that
/// shows both; <see cref="Done"/> says whether every step was taken. For proofs of a flasher without the programmer.
/// </summary>
public sealed partial class ScriptedUsbLink(UsbFound device, IEnumerable<UsbStep> steps, int interfaceNumber = 0) : IUsbLink
{
    private readonly List<UsbStep> _steps = [.. steps];
    private int _next;
    private int _current;

    public UsbFound Device { get; } = device;

    public int Interface { get; } = interfaceNumber;

    /// <summary>How many steps were taken.</summary>
    public int Taken => _next;

    /// <summary>True when every step of the script was taken.</summary>
    public bool Done => _next == _steps.Count;

    /// <summary>True once <see cref="Dispose"/> was called.</summary>
    public bool Closed { get; private set; }

    public int ControlIn(UsbRequest request, Span<byte> data, int timeoutMilliseconds)
    {
        var step = Expect<UsbControlIn>($"control-in {UsbTrace.Setup(request)} ({data.Length})");
        if (step.Request != request || (step.Asked is { } asked && asked != data.Length))
        {
            throw Mismatch($"control-in {UsbTrace.Setup(step.Request)}{(step.Asked is { } a ? $" ({a})" : "")}",
                $"control-in {UsbTrace.Setup(request)} ({data.Length})");
        }

        Fail(step);
        if (step.Reply.Length > data.Length)
        {
            throw new UsbException(UsbFailure.Other, "overflow: the reply is longer than the length asked for");
        }

        step.Reply.CopyTo(data);
        return step.Reply.Length;
    }

    public void ControlOut(UsbRequest request, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        var got = $"control-out {UsbTrace.Setup(request)}: {UsbTrace.Bytes(data)}";
        var step = Expect<UsbControlOut>(got);
        if (step.Request != request || !data.SequenceEqual(step.Data))
        {
            throw Mismatch($"control-out {UsbTrace.Setup(step.Request)}: {UsbTrace.Bytes(step.Data)}", got);
        }

        Fail(step);
    }

    public void Write(int endpoint, ReadOnlySpan<byte> data, int timeoutMilliseconds)
    {
        var got = string.Create(CultureInfo.InvariantCulture, $"write {endpoint}: {UsbTrace.Bytes(data)}");
        var step = Expect<UsbWrite>(got);
        if (step.Endpoint != endpoint || !data.SequenceEqual(step.Data))
        {
            throw Mismatch(string.Create(CultureInfo.InvariantCulture, $"write {step.Endpoint}: {UsbTrace.Bytes(step.Data)}"), got);
        }

        Fail(step);
    }

    public int Read(int endpoint, Span<byte> data, int timeoutMilliseconds)
    {
        var step = Expect<UsbRead>(string.Create(CultureInfo.InvariantCulture, $"read {endpoint} ({data.Length})"));
        if (step.Endpoint != endpoint)
        {
            throw Mismatch(string.Create(CultureInfo.InvariantCulture, $"read {step.Endpoint}"),
                string.Create(CultureInfo.InvariantCulture, $"read {endpoint} ({data.Length})"));
        }

        Fail(step);
        if (step.Reply.Length > data.Length)
        {
            throw new UsbException(UsbFailure.Other, string.Create(CultureInfo.InvariantCulture,
                $"overflow: {step.Reply.Length} bytes came for a read of {data.Length}"));
        }

        step.Reply.CopyTo(data);
        return step.Reply.Length;
    }

    public void Dispose() => Closed = true;

    /// <summary>
    /// The steps of a trace <see cref="UsbHost.TraceVariable"/> wrote (<see cref="UsbTrace"/>'s lines); "open" and
    /// "close" lines, blank ones and those that start with # are skipped. A line it cannot read throws a
    /// <see cref="FormatException"/> that names it.
    /// </summary>
    public static IReadOnlyList<UsbStep> FromTrace(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var steps = new List<UsbStep>();
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("open ", StringComparison.Ordinal) || line == "close")
            {
                continue;
            }

            if (TraceLine().Match(line) is not { Success: true } match)
            {
                throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"Trace line {number} is not a transfer: {line}"));
            }

            var bytes = Parse(match.Groups["bytes"].Value);
            UsbFailure? fails = match.Groups["fail"].Success
                ? Enum.Parse<UsbFailure>(match.Groups["fail"].Value, ignoreCase: true)
                : null;
            int? Number(string group) => match.Groups[group].Success
                ? int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture)
                : null;
            UsbRequest Request() => new(Hex(match.Groups["type"].Value), Hex(match.Groups["request"].Value),
                (ushort)Hex4(match.Groups["value"].Value), (ushort)Hex4(match.Groups["index"].Value));

            steps.Add(match.Groups["kind"].Value switch
            {
                "write" => new UsbWrite(Number("endpoint")!.Value, bytes) { Fails = fails },
                "read" => new UsbRead(Number("endpoint")!.Value, bytes) { Fails = fails },
                "control-in" => new UsbControlIn(Request(), bytes, Number("asked")) { Fails = fails },
                _ => new UsbControlOut(Request(), bytes) { Fails = fails },
            });
        }

        return steps;
    }

    private T Expect<T>(string got) where T : UsbStep
    {
        ObjectDisposedException.ThrowIf(Closed, this);
        if (_next >= _steps.Count)
        {
            throw new UsbScriptException(string.Create(CultureInfo.InvariantCulture,
                $"The script has {_steps.Count} steps, all taken, and then came: {got}"));
        }

        var step = _steps[_next];
        _current = _next + 1;
        if (step is not T expected)
        {
            throw Mismatch(Describe(step), got);
        }

        _next++;
        return expected;
    }

    private static void Fail(UsbStep step)
    {
        if (step.Fails is { } failure)
        {
            throw new UsbException(failure, $"the script's {UsbTrace.Name(failure)}");
        }
    }

    /// <summary>The step being checked (<see cref="_current"/>, 1 for the first), whose transfer is not the one that came.</summary>
    private UsbScriptException Mismatch(string expected, string got) => new(string.Create(CultureInfo.InvariantCulture,
        $"Step {_current} of the script: expected {expected}\n  but came {got}"));

    private static string Describe(UsbStep step) => step switch
    {
        UsbWrite w => string.Create(CultureInfo.InvariantCulture, $"write {w.Endpoint}: {UsbTrace.Bytes(w.Data)}"),
        UsbRead r => string.Create(CultureInfo.InvariantCulture, $"read {r.Endpoint}"),
        UsbControlIn c => $"control-in {UsbTrace.Setup(c.Request)}",
        UsbControlOut c => $"control-out {UsbTrace.Setup(c.Request)}: {UsbTrace.Bytes(c.Data)}",
        _ => step.ToString(),
    };

    private static byte[] Parse(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Hex)];

    private static byte Hex(string text) => byte.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static int Hex4(string text) => int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?:(?<kind>write|read) (?<endpoint>\d+)(?: \((?<asked>\d+)\))?|(?<kind>control-in|control-out) (?<type>[0-9a-f]{2}) (?<request>[0-9a-f]{2}) (?<value>[0-9a-f]{4}) (?<index>[0-9a-f]{4})(?: \((?<asked>\d+)\))?)(?:: ?(?<bytes>(?:[0-9a-f]{2}(?: |$))*))?(?: ! (?<fail>[a-z]+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex TraceLine();
}

/// <summary>A transfer a <see cref="ScriptedUsbLink"/> did not expect: the flasher and the script disagree.</summary>
public sealed class UsbScriptException(string message) : InvalidOperationException(message);

/// <summary>
/// A fake computer's USB, for proofs of a flasher: the devices it lists, what opening each gives (a
/// <see cref="ScriptedUsbLink"/>, a model of a programmer), and what it refuses; it records every open.
/// </summary>
public sealed class FakeUsbHost : IUsbHost
{
    private readonly List<(UsbFound Device, Func<int, IUsbLink>? Open, UsbFailure? Refused)> _devices = [];
    private UsbFailure? _unsupported;

    /// <summary>Every open asked for, in order: the device and the interface.</summary>
    public List<(UsbFound Device, int Interface)> Opened { get; } = [];

    /// <summary>A device it lists, which <paramref name="open"/> opens (given the interface claimed).</summary>
    public FakeUsbHost Add(UsbFound device, Func<int, IUsbLink> open)
    {
        _devices.Add((device, open, null));
        return this;
    }

    /// <summary>A device it lists, whose open fails with <paramref name="failure"/> (no permission, in use, the wrong driver).</summary>
    public FakeUsbHost Refuse(UsbFound device, UsbFailure failure)
    {
        _devices.Add((device, null, failure));
        return this;
    }

    /// <summary>A computer whose USB cannot be listed: every <see cref="Find"/> fails with <paramref name="failure"/>.</summary>
    public FakeUsbHost CannotList(UsbFailure failure = UsbFailure.Unsupported)
    {
        _unsupported = failure;
        return this;
    }

    public IReadOnlyList<UsbFound> Find(UsbId id) => _unsupported is { } failure
        ? throw new UsbException(failure, "the fake host cannot list its devices")
        : [.. _devices.Where(entry => entry.Device.Id == id).Select(entry => entry.Device)];

    public IUsbLink Open(UsbFound device, int interfaceNumber)
    {
        Opened.Add((device, interfaceNumber));
        var entry = _devices.FirstOrDefault(entry => ReferenceEquals(entry.Device, device) || entry.Device == device);
        return entry.Device is null ? throw new UsbException(UsbFailure.Disconnected, $"{device} is not plugged into the fake host")
            : entry.Refused is { } refused ? throw new UsbException(refused, $"the fake host refuses {device}")
            : entry.Open!(interfaceNumber);
    }
}

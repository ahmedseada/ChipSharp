using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChipSharp.Simulators;

namespace ChipSharp.Tests.Measurements;

/// <summary>A runtime function that waits (<see cref="CycleProfile.WaitKindOf"/>): for a peripheral, or for time.</summary>
internal enum WaitKind
{
    None = 0,
    Io = 1,
    Delay = 2,
}

/// <summary>
/// Where a run's CPU cycles went: from the first instruction of the window's start (the engine's
/// <see cref="IMeasureEngine.WindowStart"/>), the cycles of every instruction address, the stack pointer's lowest value,
/// and how long the core slept (no instruction ran); before it, the start-up's cycles (the warm-up, left out of the
/// window). The runtime's waits (<see cref="WaitKindOf"/>) are counted apart, each from its entry to its return with all
/// it calls (the clock it reads, the interrupts it turns off and on): its return is the first instruction outside it
/// with the stack pointer back where it was at its entry, or above. Made in process for chipsim (as its
/// <see cref="ICycleProfiler"/>), or read from the JSON tools/rp2040-sim/profile.mjs writes, which does the same (chipsim's
/// RP2040 writes it as profile.mjs does; avr8js's run.mjs in Node.js).
/// </summary>
internal sealed partial class CycleProfile : ICycleProfiler
{
    private readonly Dictionary<long, long> _cycles = [];
    private readonly long _from;
    private readonly Func<long, long> _normalize;
    private readonly IReadOnlyDictionary<long, MeasuredFunction> _waits;
    private readonly SimulatedChip? _chip;
    private readonly long[] _waited = new long[3];
    private MeasuredFunction? _wait;
    private long _waitStackPointer;

    /// <summary>
    /// A profile chipsim fills (its time from <paramref name="chip"/>; none: 0): <paramref name="normalize"/> maps an
    /// address the core runs at to the .elf's (an alias of the flash), <paramref name="waits"/> are the runtime's
    /// functions that wait.
    /// </summary>
    public CycleProfile(SimulatedChip? chip, long from, Func<long, long> normalize, IEnumerable<MeasuredFunction> waits)
    {
        _chip = chip;
        _from = from;
        _normalize = normalize;
        _waits = waits.GroupBy(f => f.Start).ToDictionary(g => g.Key, g => g.First());
    }

    private CycleProfile()
    {
        _normalize = address => address;
        _waits = new Dictionary<long, MeasuredFunction>();
    }

    public bool Started { get; private set; }

    public long StartupCycles { get; private set; }

    /// <summary>Every cycle of the window, the waits' included.</summary>
    public long WindowCycles { get; private set; }

    public long IoCycles => _waited[(int)WaitKind.Io];

    public long DelayCycles => _waited[(int)WaitKind.Delay];

    public long MinStackPointer { get; private set; } = long.MaxValue;

    public double StartNanos { get; private set; }

    public double EndNanos { get; set; }

    public double SleptNanos { get; set; }

    /// <summary>The window's cycles by instruction address, but the waits'.</summary>
    public IReadOnlyDictionary<long, long> Cycles => _cycles;

    public void Executed(int address, int cycles, int stackPointer)
    {
        var at = _normalize((uint)address);
        if (!Started)
        {
            if (at != _from)
            {
                StartupCycles += cycles;
                return;
            }

            Started = true;
            StartNanos = _chip?.Nanoseconds ?? 0;
        }

        WindowCycles += cycles;
        var sp = (long)(uint)stackPointer;
        if (sp < MinStackPointer)
        {
            MinStackPointer = sp;
        }

        if (_wait is not null && (at < _wait.Start || at >= _wait.End) && sp >= _waitStackPointer)
        {
            _wait = null; // it has returned (or jumped on, as a tail call does)
        }

        if (_wait is null && _waits.TryGetValue(at, out var wait))
        {
            (_wait, _waitStackPointer) = (wait, sp);
        }

        if (_wait is not null)
        {
            _waited[(int)WaitKindOf(_wait.Name)] += cycles;
        }
        else
        {
            CollectionsMarshal.GetValueRefOrAddDefault(_cycles, at, out _) += cycles;
        }
    }

    /// <summary>The end of a chipsim run: its time, and the time the core slept, the window's time no instruction filled.</summary>
    public void Finish(long clockHz)
    {
        EndNanos = _chip?.Nanoseconds ?? EndNanos;
        if (Started && clockHz > 0)
        {
            SleptNanos = Math.Max(0, EndNanos - StartNanos - (WindowCycles * 1e9 / clockHz));
        }
    }

    /// <summary>What profile.mjs wrote (tools/rp2040-sim, tools/avr-sim: --profile).</summary>
    public static CycleProfile ReadJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var profile = new CycleProfile
        {
            Started = root.GetProperty("started").GetBoolean(),
            StartupCycles = root.GetProperty("startupCycles").GetInt64(),
            WindowCycles = root.GetProperty("windowCycles").GetInt64(),
            MinStackPointer = root.GetProperty("minStackPointer").GetInt64(),
            StartNanos = root.GetProperty("startNanos").GetDouble(),
            EndNanos = root.GetProperty("endNanos").GetDouble(),
            SleptNanos = root.GetProperty("sleptNanos").GetDouble(),
        };
        profile._waited[(int)WaitKind.Io] = root.GetProperty("ioCycles").GetInt64();
        profile._waited[(int)WaitKind.Delay] = root.GetProperty("delayCycles").GetInt64();
        foreach (var pair in root.GetProperty("cycles").EnumerateArray())
        {
            profile._cycles[pair[0].GetInt64()] = pair[1].GetInt64();
        }

        return profile;
    }

    /// <summary>The waits as profile.mjs's --profile-waits takes them: [[start, end, kind], ...].</summary>
    public static string WaitsJson(IEnumerable<MeasuredFunction> waits) =>
        JsonSerializer.Serialize(waits.Select(f => new[] { f.Start, f.End, (long)WaitKindOf(f.Name) }));

    /// <summary>
    /// The window's cycles by what they were spent on: the program's own functions, the runtime's computing, its waits
    /// for peripherals and its delays; and the cycles of each function that is not a wait (its own, not those of what it
    /// calls), the waits as two more: "(waits for peripherals)", "(delays)".
    /// </summary>
    public CycleSplit Split(LinkedProgram linked, IMeasureEngine engine)
    {
        var byFunction = new Dictionary<string, (long Cycles, bool Program)>(StringComparer.Ordinal);
        foreach (var (address, cycles) in _cycles)
        {
            var function = linked.FunctionAt(address);
            var name = function?.Name ?? "(unknown)";
            ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(byFunction, name, out _);
            entry = (entry.Cycles + cycles, function is not null && engine.IsProgram(name, function.DefinedByProgram));
        }

        var program = byFunction.Values.Where(f => f.Program).Sum(f => f.Cycles);
        var runtime = byFunction.Values.Where(f => !f.Program).Sum(f => f.Cycles);
        IEnumerable<(string, long, bool)> waits = [("(waits for peripherals)", IoCycles, false), ("(delays)", DelayCycles, false)];
        return new CycleSplit(program, runtime, IoCycles, DelayCycles,
            [.. byFunction.Select(pair => (pair.Key, pair.Value.Cycles, pair.Value.Program)).Concat(waits)
                .Where(f => f.Item2 > 0).OrderByDescending(f => f.Item2)]);
    }

    /// <summary>
    /// Whether a runtime function waits, and for what. For time: the delays (Timing.Delay...) and what they wait in (each
    /// chip's runtime names them: sleep_microseconds, sleep_until, wait_until, ch32_sleep, chipsharp_delay_wait, the
    /// Uno's wait); a program that spends any cycles there is a timed one. For a peripheral: the console's and the serial
    /// ports' sending (its busy wait for room: send, write_bytes, chipsharp_console_write, the Espressif chips' USB
    /// Serial/JTAG functions, which wait for the host, and the ESP32-S3's UART0 console), reading (console_byte, Console.Read), the I2C and SPI transfers,
    /// and the flush before the end (chipsharp_before_halt). The bytes are the same whatever the engine, so these cycles
    /// are counted apart from the computing. (A wait that ends in a jump to another function, as a tail call does, ends
    /// there: so the functions it jumps to are waits of their own here.)
    /// </summary>
    public static WaitKind WaitKindOf(string function) =>
        DelayFunction().IsMatch(function) ? WaitKind.Delay : IoFunction().IsMatch(function) ? WaitKind.Io : WaitKind.None;

    [GeneratedRegex(@"^(ChipSharp_Runtime_Delay\w*|sleep_\w+|wait_until|ch32_sleep|chipsharp_delay_wait|wait)$")]
    private static partial Regex DelayFunction();

    [GeneratedRegex(@"^(send|write_bytes|usb_\w+|chipsharp_esp_usb_\w+|chipsharp_esp_uart_console_\w+|chipsharp_console_write|chipsharp_failure_write|chipsharp_uart1_write|chipsharp_before_halt|console_byte|ChipSharp_Runtime_ConsoleRead\w*|ChipSharp_Runtime_Uart\w*|ChipSharp_Runtime_I2c\w*|ChipSharp_Runtime_Spi\w*)$")]
    private static partial Regex IoFunction();
}

/// <summary>A window's cycles by what they were spent on (<see cref="CycleProfile.Split"/>), and each function's own.</summary>
internal sealed record CycleSplit(long Program, long Runtime, long IoWait, long Delay,
    IReadOnlyList<(string Function, long Cycles, bool Program)> Functions)
{
    /// <summary>The computing: the program's cycles and the runtime's, not its waits.</summary>
    public long Compute => Program + Runtime;
}

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ChipSharp.Simulators.Devices;

/// <summary>A runtime function that waits, for --profile-waits: its first address, one past its last (in bytes), its kind (1 a peripheral, 2 a delay).</summary>
public sealed record ProfileWait(long Start, long End, int Kind);

/// <summary>
/// --profile, --profile-from and --profile-waits: where the CPU's cycles went, for the tests' measurement harness
/// (tests/ChipSharp.Tests/Measurements), as tools/rp2040-sim/profile.mjs counts them for rp2040-sim and avr-sim. From the
/// first time the program reaches the address --profile-from gives (from the start without one), every instruction's
/// cycles are added up by its address (in bytes), and the stack pointer's lowest value is kept; the cycles before that
/// address are the start-up's.
/// <para>
/// --profile-waits names a JSON file of the runtime's functions that wait, [[start, end, kind], ...] (addresses in bytes,
/// end one past the last; kind 1 for a wait for a peripheral, such as the console's room, 2 for a delay): from the first
/// instruction of one to its return, with everything it calls, the cycles are counted as that kind of wait, not by
/// address. Its return is the first instruction outside it with the stack pointer back where it was at its entry (or
/// above: a return that pops the return address); a call from it leaves the stack pointer below.
/// </para>
/// <para>
/// When the run stops, the file --profile names gets it all as JSON, as profile.mjs writes it:
/// <code>
/// { "started": true, "startupCycles": 1234, "windowCycles": 56789, "ioCycles": 300, "delayCycles": 0,
///   "minStackPointer": 536993536, "startNanos": 1000, "endNanos": 2000000, "sleptNanos": 0,
///   "cycles": [[268436000, 120], ...] }
/// </code>
/// windowCycles has every cycle of the window, the waits' too; cycles has the others, by address. startNanos is the
/// simulated time the window started at, endNanos the time the run stopped at, sleptNanos the time the core slept since
/// the start of the window, when no instruction ran (as the chip tells it through <see cref="Slept"/>: 0 from a chip that
/// does not).
/// </para>
/// <para>
/// A chip tells it each instruction through <see cref="Executed(long, long, long, double, long)"/>, profile.mjs's executed,
/// with the stack pointer after the instruction and before it; one that only has chipsim's <see cref="ICycleProfiler"/>
/// gives the stack pointer before it for both, and its time is the chip's when it tells.
/// </para>
/// </summary>
public sealed class Profile : ICycleProfiler
{
    private readonly SimulatedChip? _chip;
    private readonly long? _from;
    private readonly Dictionary<long, ProfileWait> _entries = [];
    private readonly Dictionary<long, int> _index = [];
    private readonly List<(long Address, long Cycles)> _cycles = [];
    private readonly Dictionary<int, long> _waited = []; // by kind
    private bool _started;
    private long _startupCycles;
    private long _windowCycles;
    private long _minStackPointer = 9007199254740991; // Number.MAX_SAFE_INTEGER
    private double? _startNanos;
    private double _sleptNanos;
    private ProfileWait? _wait; // the wait being run
    private long _waitStackPointer; // the stack pointer at its entry

    /// <summary>
    /// A profile that adds up cycles by address from the first time the address <paramref name="from"/> runs (null: from
    /// the start), the cycles of the <paramref name="waits"/> apart; <paramref name="chip"/> gives the time to the
    /// instructions <see cref="ICycleProfiler"/> tells of.
    /// </summary>
    public Profile(SimulatedChip? chip, long? from, IReadOnlyList<ProfileWait> waits)
    {
        ArgumentNullException.ThrowIfNull(waits);
        _chip = chip;
        _from = from;
        foreach (var wait in waits)
        {
            _entries[wait.Start] = wait;
        }

        _started = from is null;
        _startNanos = _started ? 0 : null;
    }

    /// <summary>The options profile.mjs takes.</summary>
    public static IReadOnlySet<string> Options { get; } = new HashSet<string>(StringComparer.Ordinal) { "--profile", "--profile-from", "--profile-waits" };

    /// <summary>--profile-from's address, e.g. 0x10000234; a <see cref="UsageException"/> when it is no whole number from 0 on.</summary>
    public static long ParseFrom(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = value.Trim();
        long? address = text.Length == 0 ? 0
            : text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Parse(text[2..], 16)
            : text.StartsWith("0o", StringComparison.OrdinalIgnoreCase) ? Parse(text[2..], 8)
            : text.StartsWith("0b", StringComparison.OrdinalIgnoreCase) ? Parse(text[2..], 2)
            : double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture, out var number) && number >= 0 && number == Math.Floor(number) && number < 9.2e18
                ? (long)number : null;
        return address ?? throw new UsageException($"--profile-from takes an address, e.g. 0x10000234, not '{value}'.");

        static long? Parse(string digits, int radix)
        {
            if (digits.Length == 0)
            {
                return null;
            }

            long result = 0;
            foreach (var digit in digits)
            {
                var value = digit is >= '0' and <= '9' ? digit - '0' : char.ToLowerInvariant(digit) is >= 'a' and <= 'z' and var low ? low - 'a' + 10 : 99;
                if (value >= radix || result > (long.MaxValue - value) / radix)
                {
                    return null;
                }

                result = (result * radix) + value;
            }

            return result;
        }
    }

    /// <summary>--profile-waits' file: the waits; a <see cref="UsageException"/> when it cannot be read.</summary>
    public static IReadOnlyList<ProfileWait> ReadWaits(string file)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            return
            [
                .. document.RootElement.EnumerateArray().Select(wait => new ProfileWait(
                    (long)wait[0].GetDouble(), (long)wait[1].GetDouble(), (int)wait[2].GetDouble())),
            ];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or IndexOutOfRangeException or FormatException)
        {
            throw new UsageException($"--profile-waits: cannot read '{file}': {e.Message}");
        }
    }

    /// <summary>
    /// One instruction, at <paramref name="address"/> (bytes), took <paramref name="count"/> cycles, and left the stack
    /// pointer at <paramref name="stackPointer"/>; <paramref name="nanoseconds"/> is the simulated time it started at;
    /// <paramref name="entered"/> is the stack pointer before it ran.
    /// </summary>
    public void Executed(long address, long count, long stackPointer, double nanoseconds, long entered)
    {
        if (!_started)
        {
            if (address != _from)
            {
                _startupCycles += count;
                return;
            }

            _started = true;
            _startNanos = nanoseconds;
        }

        _windowCycles += count;
        if (stackPointer < _minStackPointer)
        {
            _minStackPointer = stackPointer;
        }

        if (_wait is not null && (address < _wait.Start || address >= _wait.End) && entered >= _waitStackPointer)
        {
            _wait = null; // it has returned (or jumped on, as a tail call does)
        }

        if (_wait is null && _entries.TryGetValue(address, out var wait))
        {
            (_wait, _waitStackPointer) = (wait, entered);
        }

        if (_wait is not null)
        {
            _waited[_wait.Kind] = _waited.GetValueOrDefault(_wait.Kind) + count;
        }
        else if (_index.TryGetValue(address, out var at))
        {
            _cycles[at] = (address, _cycles[at].Cycles + count);
        }
        else
        {
            _index[address] = _cycles.Count;
            _cycles.Add((address, count));
        }
    }

    /// <summary>chipsim's chips: the instruction's address, its cycles and the stack pointer as it started, after it ran.</summary>
    void ICycleProfiler.Executed(int address, int cycles, int stackPointer) =>
        Executed((uint)address, cycles, (uint)stackPointer, _chip?.Nanoseconds ?? 0, (uint)stackPointer);

    /// <summary>The core slept for <paramref name="nanoseconds"/> of simulated time.</summary>
    public void Slept(double nanoseconds)
    {
        if (_started)
        {
            _sleptNanos += nanoseconds;
        }
    }

    /// <summary>Writes the profile to <paramref name="file"/>, the run having stopped at <paramref name="endNanoseconds"/>.</summary>
    public void Write(string file, double endNanoseconds)
    {
        var json = new StringBuilder();
        json.Append(CultureInfo.InvariantCulture, $"{{\"started\":{(_started ? "true" : "false")},\"startupCycles\":{_startupCycles},")
            .Append(CultureInfo.InvariantCulture, $"\"windowCycles\":{_windowCycles},\"ioCycles\":{_waited.GetValueOrDefault(1)},")
            .Append(CultureInfo.InvariantCulture, $"\"delayCycles\":{_waited.GetValueOrDefault(2)},")
            .Append(CultureInfo.InvariantCulture, $"\"minStackPointer\":{(_started && _windowCycles > 0 ? _minStackPointer : 0)},")
            .Append(CultureInfo.InvariantCulture, $"\"startNanos\":{Json(_startNanos ?? 0)},\"endNanos\":{Json(endNanoseconds)},")
            .Append(CultureInfo.InvariantCulture, $"\"sleptNanos\":{Json(_sleptNanos)},\"cycles\":[")
            .AppendJoin(',', _cycles.Select(entry => string.Create(CultureInfo.InvariantCulture, $"[{entry.Address},{entry.Cycles}]")))
            .Append("]}");
        File.WriteAllText(file, json.ToString());
    }

    // A number as JSON.stringify writes it: null for one that is not finite.
    private static string Json(double value) => double.IsFinite(value) ? JsText.Number(value) : "null";
}

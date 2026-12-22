using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>A --pin: a device on a pin that watches its edges (a chain of WS2812 LEDs on a bit stream).</summary>
public sealed record PinDevice(string Pin, string Device);

/// <summary>
/// A chain of WS2812B LEDs (or SK6812 ones) on a pin the program times itself (ChipSharp.Hardware's Bitstream:
/// ChipSharp.Components' Ws2812Pin), for chipsim's --pin option: tools/rp2040-sim/devices/ws2812-pin.mjs in C#, with
/// the same devices, tables and lines, so a test reads a chain the same way on every simulator:
/// <code>
/// --pin &lt;pin&gt;=&lt;device&gt;     a device on a pin, which watches its edges:
///                          ws2812           24 bits an LED (green, red, blue), held to the WS2812B-V5's table and the
///                                           SK6812's
///                          ws2812-classic   24 bits, held to the earlier WS2812B datasheet's table
///                          sk6812rgbw       32 bits (red, green, blue, white), held to the SK6812RGBW's
/// </code>
/// It watches the pin's edges with their simulated times, as the LED's DIN would: each bit a high and a low, the high's
/// length the bit (a 0 short, a 1 long: the middle between the first table's longest 0 and shortest 1 tells them apart);
/// a low longer than the reset time ends the frame, and every LED shows what it took. What it prints:
/// <code>
/// WS2812 GPIO48 ff0000 000000 0000ff       a frame: each LED's colour as red, green, blue in hex, the first LED first
/// WS2812 GPIO48 bits: 0 is 312/938 ns, 1 is 625/625 ns   the highs and lows of a frame's bits, when they differ from
///                                          the frame before's (a range, 312-375, where they vary)
/// WS2812 GPIO48 a 0 is high 500 ns: a WS2812B-V5 wants high 220 to 380 ns   a bit outside a table, once a shape and table
/// </code>
/// The pin's own changes are not printed meanwhile (<see cref="GpioPort.Quiet"/>). Its times are the chip's
/// (<see cref="SimulatedChip.EventNanoseconds"/>): on a chip that counts ticks of 16 MHz (62.5 ns), an edge a peripheral
/// makes is at the nearest tick, so a time between two ticks is printed as one of them; it is timed by the time its event
/// was scheduled for, not the end of the instruction during which that event came.
/// </summary>
public static partial class Ws2812Pin
{
    /// <summary>The [lowest, highest] nanoseconds of a 0's high and low and a 1's high and low, and the reset.</summary>
    private sealed record Table(string Name, (double Min, double Max) ZeroHigh, (double Min, double Max) ZeroLow,
        (double Min, double Max) OneHigh, (double Min, double Max) OneLow, double Reset);

    private static readonly Table V5 = new("WS2812B-V5", (220, 380), (580, 1000), (580, 1000), (580, 1000), 280_000);
    private static readonly Table Sk6812 = new("SK6812", (150, 450), (750, 1050), (450, 750), (450, 750), 80_000);
    private static readonly Table Earlier = new("WS2812B before V5", (250, 550), (700, 1000), (650, 950), (300, 600), 50_000);
    private static readonly Table Sk6812Rgbw = new("SK6812RGBW", (150, 450), (750, 1050), (450, 750), (450, 750), 80_000);

    /// <summary>The devices by the names the option takes: their name as printed, their bits an LED, their tables.</summary>
    private static readonly Dictionary<string, (string Name, int Bits, Table[] Tables)> Devices = new(StringComparer.Ordinal)
    {
        ["ws2812"] = ("WS2812", 24, [V5, Sk6812]),
        ["ws2812-classic"] = ("WS2812", 24, [Earlier]),
        ["sk6812rgbw"] = ("SK6812RGBW", 32, [Sk6812Rgbw]),
    };

    /// <summary>The device a --pin value names, e.g. "GPIO48=ws2812"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static PinDevice Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = PinPattern().Match(value);
        if (!match.Success || !Devices.ContainsKey(match.Groups[2].Value))
        {
            throw new UsageException($"--pin takes a pin and a device on it ({string.Join(", ", Devices.Keys)}), e.g. " +
                $"GPIO48=ws2812, not '{value}'.");
        }

        return new PinDevice(match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value);
    }

    /// <summary>
    /// Puts each device on its pin of <paramref name="chip"/> (<paramref name="pin"/> finds a pin by name); returns what
    /// the run calls at its end, which shows a frame the line has not ended yet.
    /// </summary>
    public static Action Attach(SimulatedChip chip, IReadOnlyList<PinDevice> devices, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(pin);
        var chains = new List<Chain>();
        foreach (var device in devices)
        {
            var (port, bit) = pin(device.Pin);
            port.Quiet |= (byte)(1 << bit);
            var chain = new Chain(chip, device.Device, port.PinName(bit));
            chains.Add(chain);
            chip.PinLevelChanged += (changed, changedBit, high) =>
            {
                if (changed == port && changedBit == bit)
                {
                    chain.Level(high);
                }
            };
        }

        return () => chains.ForEach(chain => chain.Finish());
    }

    [GeneratedRegex(@"^([A-Za-z]*[0-9]+)=([a-z0-9-]+)\z")]
    private static partial Regex PinPattern();

    /// <summary>"288" or "288-296": the lowest and highest of some times, in whole nanoseconds.</summary>
    private static string Span(List<double> times)
    {
        var low = Math.Round(times.Min(), MidpointRounding.AwayFromZero);
        var high = Math.Round(times.Max(), MidpointRounding.AwayFromZero);
        return low == high ? Whole(low) : $"{Whole(low)}-{Whole(high)}";
    }

    private static string Whole(double value) => value.ToString("F0", CultureInfo.InvariantCulture);

    /// <summary>One chain on one pin: ws2812-pin.mjs's Ws2812PinChain.</summary>
    private sealed class Chain
    {
        private readonly SimulatedChip _chip;
        private readonly string _label;
        private readonly int _size;
        private readonly Table[] _tables;
        private readonly double _threshold;
        private readonly DeviceAlarm _latch;
        private readonly HashSet<string> _checked = [];
        private readonly List<int> _bits = [];
        private readonly List<double>[] _times = [[], [], [], []]; // a 0's highs and lows, a 1's highs and lows
        private bool _high;
        private double? _rise;
        private double? _fall;
        private string? _printedTimes;

        public Chain(SimulatedChip chip, string kind, string pinName)
        {
            var (name, bits, tables) = Devices[kind];
            _chip = chip;
            _label = $"{name} {pinName}";
            _size = bits;
            _tables = tables;
            // the middle between the longest 0 and the shortest 1 the first table takes
            _threshold = (tables[0].ZeroHigh.Max + tables[0].OneHigh.Min) / 2;
            _latch = chip.CreateAlarm(Show);
        }

        public void Level(bool high)
        {
            if (high == _high)
            {
                return;
            }

            // the time the edge was made for: a peripheral's event's own time (SimulatedChip.EventNanoseconds)
            var now = _chip.EventNanoseconds;
            _high = high;
            if (high)
            {
                // the low of the bit before, when it ended no frame
                if (_fall is { } fall && _bits.Count > 0)
                {
                    Check(_bits[^1], null, now - fall);
                }

                _latch.Cancel();
                _rise = now;
                return;
            }

            if (_rise is not { } rise)
            {
                return; // low before the first high: the line resting
            }

            var width = now - rise;
            var bit = width >= _threshold ? 1 : 0;
            _bits.Add(bit);
            Check(bit, width, null);
            _fall = now;
            _latch.Schedule(_tables[0].Reset);
        }

        /// <summary>A bit's high (or low, the other null) against each table: what is outside is printed once a shape and table.</summary>
        private void Check(int bit, double? high, double? low)
        {
            var value = high ?? low!.Value;
            _times[(bit * 2) + (high is null ? 1 : 0)].Add(value);
            foreach (var table in _tables)
            {
                var (min, max) = (bit, high is not null) switch
                {
                    (0, true) => table.ZeroHigh,
                    (0, false) => table.ZeroLow,
                    (_, true) => table.OneHigh,
                    _ => table.OneLow,
                };
                if (value >= min && value <= max)
                {
                    continue;
                }

                var what = high is not null ? "high" : "low";
                var key = $"{table.Name} {bit} {what} {Whole(Math.Round(value, MidpointRounding.AwayFromZero))}";
                if (_checked.Add(key))
                {
                    _chip.Print($"{_label} a {bit} is {what} {Whole(Math.Round(value, MidpointRounding.AwayFromZero))} ns: a {table.Name} wants {what} " +
                        $"{Whole(min)} to {Whole(max)} ns");
                }
            }
        }

        /// <summary>The line has been low for the reset time: every LED shows the bits it took (no line when no bit came).</summary>
        private void Show()
        {
            if (_bits.Count == 0)
            {
                return;
            }

            var shapes = new List<string>();
            if (_times[0].Count > 0)
            {
                shapes.Add($"0 is {Span(_times[0])}/{(_times[1].Count > 0 ? Span(_times[1]) : "-")} ns");
            }

            if (_times[2].Count > 0)
            {
                shapes.Add($"1 is {Span(_times[2])}/{(_times[3].Count > 0 ? Span(_times[3]) : "-")} ns");
            }

            var times = string.Join(", ", shapes);
            if (times != _printedTimes)
            {
                _chip.Print($"{_label} bits: {times}");
                _printedTimes = times;
            }

            var colours = new List<string>();
            for (var at = 0; at + _size <= _bits.Count; at += _size)
            {
                var bytes = new int[_size / 8];
                for (var channel = 0; channel < bytes.Length; channel++)
                {
                    for (var i = 0; i < 8; i++)
                    {
                        bytes[channel] = (bytes[channel] << 1) | _bits[at + (8 * channel) + i];
                    }
                }

                // a WS2812B takes green, red, blue: shown as red, green, blue; an SK6812RGBW red, green, blue, white
                colours.Add(_size == 32
                    ? $"{bytes[0]:x2}{bytes[1]:x2}{bytes[2]:x2}{bytes[3]:x2}"
                    : $"{bytes[1]:x2}{bytes[0]:x2}{bytes[2]:x2}");
            }

            var left = _bits.Count % _size;
            var line = new StringBuilder($"{_label} {string.Join(' ', colours)}");
            if (left != 0)
            {
                line.Append(CultureInfo.InvariantCulture, $" (and {left} bits more)");
            }

            _chip.Print(line.ToString().TrimEnd());
            _bits.Clear();
            Array.ForEach(_times, list => list.Clear());
            _fall = null;
        }

        /// <summary>The run ends with a frame not yet shown (the line not low for the reset time): shows what it has.</summary>
        public void Finish()
        {
            _latch.Cancel();
            Show();
        }
    }
}

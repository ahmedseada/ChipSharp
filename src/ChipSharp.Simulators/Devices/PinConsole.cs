using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>A --console: the pin a program sends its console's text on, bit by bit, and its speed (null: the first character's).</summary>
public sealed record PinConsoleOption(string Pin, int? Baud);

/// <summary>
/// The console of a chip that has no UART for it, read on its pin as a USB-UART adapter's RX, or easypdkprog's run mode,
/// reads it: the Padauk chips' (src/ChipSharp.Runtime.Padauk/padauk_console.s, PA7), for chipsim's --console option, as
/// tools/avr-sim/attiny85.mjs reads the ATtiny85's:
/// <code>
/// --console &lt;pin&gt;[@&lt;baud&gt;]   the program's text, 8N1 on the pin; its speed the one given, else the first
///                              character's, timed as easypdkprog's run mode times it: a 'U' (0x55), whose bits
///                              alternate, as the Padauk console's first character is
/// </code>
/// The line is high while nothing drives it low (the receiver's pull-up). Each character is read at its bits' middles; the
/// first, when it is a 'U' (0x55), is the console's own, sent so that easypdkprog's run mode finds the speed, and is not
/// text, as easypdkprog shows none of it. What it prints:
/// <code>
/// CONSOLE 115942 baud, 8N1 on PA7 (bit 8.625 us)   the first character's speed, as measured (and how far it is from the
///                                                  one given: "0.6% fast of 115200")
/// CONSOLE: Hello World!                            a line of text (without its line ending)
/// CONSOLE error: ...                               a character whose bits are more than 2% off the speed, whose edges
///                                                  are not where its bits are, or without its stop bit
/// </code>
/// The pin's own changes are not printed meanwhile (<see cref="GpioPort.Quiet"/>). Each edge is timed at the chip's time
/// (<see cref="SimulatedChip.Nanoseconds"/>) of the instruction that made it, counted in sixteenths of a microsecond
/// (62.5 ns, the ticks of chipsim's 16 MHz base clock), the step the reader works in: a speed is measured to about 0.1%.
/// </summary>
public static partial class PinConsole
{
    /// <summary>How far a character's bits may be from the speed: what the runtime keeps its own within.</summary>
    public const double Tolerance = 0.02;

    /// <summary>The name its lines and bytes go by.</summary>
    public const string Name = "CONSOLE";

    // The step the reader counts its times in, in nanoseconds (a 16 MHz tick), and those steps a second.
    private const double StepNanoseconds = 62.5, StepsPerSecond = 16_000_000;

    /// <summary>The console a --console value names, e.g. "PA7" or "PA7@115200"; a <see cref="UsageException"/> when it is not valid.</summary>
    public static PinConsoleOption Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var match = ConsolePattern().Match(value);
        int? baud = null;
        if (match.Success && match.Groups[2].Success)
        {
            baud = int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var given)
                && given is >= 50 and <= 2_000_000 ? given : -1;
        }

        if (!match.Success || baud == -1)
        {
            throw new UsageException($"--console takes the pin the program sends its text on and maybe its speed, e.g. " +
                $"PA7 or PA7@115200 (50 to 2000000 baud), not '{value}'.");
        }

        return new PinConsoleOption(match.Groups[1].Value.ToUpperInvariant(), baud);
    }

    /// <summary>
    /// Reads <paramref name="option"/>'s pin of <paramref name="chip"/> (<paramref name="pin"/> finds a pin by name); null
    /// for none. The reader's <see cref="Reader.Text"/> has what it read.
    /// </summary>
    public static Reader? Attach(SimulatedChip chip, PinConsoleOption? option, Func<string, (GpioPort Port, int Bit)> pin)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(pin);
        if (option is null)
        {
            return null;
        }

        var (port, bit) = pin(option.Pin);
        port.Quiet |= (byte)(1 << bit);
        var reader = new Reader(chip, port.PinName(bit), option.Baud);
        chip.PinLevelChanged += (changed, changedBit, high) =>
        {
            if (changed == port && changedBit == bit)
            {
                reader.Level(high);
            }
        };
        return reader;
    }

    [GeneratedRegex(@"^(P[A-Fa-f][0-7]|GPIO\d{1,2})(?:@(\d+))?\z", RegexOptions.IgnoreCase)]
    private static partial Regex ConsolePattern();

    /// <summary>The reader on one pin: its characters, as they end.</summary>
    public sealed class Reader
    {
        private readonly SimulatedChip _chip;
        private readonly string _pin;
        private readonly int? _baud;
        private readonly List<(double At, bool High)> _edges = [];
        private bool _line = true;
        private double? _start;
        private double? _width;
        private bool _first = true;
        private double? _lastStart;

        internal Reader(SimulatedChip chip, string pin, int? baud)
        {
            _chip = chip;
            _pin = pin;
            _baud = baud;
            Text = new SerialMonitor(chip, Name);
            _width = baud is { } given ? StepsPerSecond / given : null;
        }

        /// <summary>The text: every byte read but the first 'U', and each line printed as it ends.</summary>
        public SerialMonitor Text { get; }

        /// <summary>Prints the last line when it has no line ending.</summary>
        public void Finish() => Text.Finish();

        internal void Level(bool high)
        {
            if (high == _line)
            {
                return;
            }

            _line = high;
            var now = Math.Round(_chip.Nanoseconds / StepNanoseconds);
            if (_start is not null)
            {
                _edges.Add((now, high));
                var shortest = _width is null && high ? Shortest(_start.Value) : 0;
                if (shortest > 0 && now - _start.Value >= 8.5 * shortest)
                {
                    // the first character, its speed unknown, its shortest pulse a bit: a rise 9 bits after the start is
                    // its stop bit's, so it has ended once the line is still high half a bit later
                    var edges = _edges.Count;
                    _chip.Schedule(Math.Ceiling(shortest / 2) * StepNanoseconds, () =>
                    {
                        if (_edges.Count == edges && _line)
                        {
                            Decode();
                        }
                    });
                }

                return;
            }

            if (high)
            {
                return;
            }

            if (_lastStart is { } last && _width is { } width && now - last < 9.75 * width)
            {
                Error(string.Create(CultureInfo.InvariantCulture,
                    $"a start bit {(now - last) / width:0.00} bits after the one before: the stop bit is too short"));
            }

            _lastStart = now;
            _start = now;
            _edges.Clear();
            if (_width is { } bit)
            {
                _chip.Schedule(Math.Ceiling(9.6 * bit) * StepNanoseconds, Decode);
            }
        }

        /// <summary>The shortest time between two edges of the character so far, its start bit's fall the first.</summary>
        private double Shortest(double start)
        {
            var shortest = double.MaxValue;
            var before = start;
            foreach (var (at, _) in _edges)
            {
                shortest = Math.Min(shortest, at - before);
                before = at;
            }

            return shortest;
        }

        private void Decode()
        {
            if (_start is not { } start)
            {
                return;
            }

            _start = null;
            // the bit: the speed given, else the shortest pulse; then from the edges, each a whole number of bits after the
            // start, that number taken with the width the edges before it gave (so a width a little off still counts right)
            var width = _width ?? Shortest(start);
            var span = 0;
            foreach (var (at, _) in _edges)
            {
                var n = (int)Math.Round((at - start) / width);
                if (n is >= 1 and <= 9 && n >= span)
                {
                    span = n;
                    width = (at - start) / n;
                }
            }

            var jitter = _edges.Count == 0 ? 0 : _edges.Max(edge =>
            {
                var offset = (edge.At - start) / width;
                return Math.Abs(offset - Math.Round(offset));
            });
            if (_first)
            {
                var baud = StepsPerSecond / width;
                var against = _baud is { } given
                    ? string.Create(CultureInfo.InvariantCulture,
                        $", {Math.Abs(baud / given - 1) * 100:0.0}% {(baud >= given ? "fast" : "slow")} of {given}")
                    : "";
                _chip.Print(string.Create(CultureInfo.InvariantCulture,
                    $"{Name} {baud:0} baud, 8N1 on {_pin} (bit {width * 1e6 / StepsPerSecond:0.000} us{against})"));
                _width ??= width;
            }

            if (_baud is not null && span > 0 && Math.Abs(width / _width!.Value - 1) > Tolerance)
            {
                Error(string.Create(CultureInfo.InvariantCulture,
                    $"the bits of a character are {Math.Abs(width / _width.Value - 1) * 100:0.0}% " +
                    $"{(width < _width.Value ? "short of" : "long for")} {_baud} baud"));
                return;
            }

            if (jitter > 0.1)
            {
                Error(string.Create(CultureInfo.InvariantCulture,
                    $"an edge is {jitter * 100:0}% of a bit off the character's bit times"));
                return;
            }

            // each bit's level at its middle: the start bit, 8 bits from bit 0, the stop bit
            var value = 0;
            for (var k = 0; k < 10; k++)
            {
                var middle = start + (k + 0.5) * width;
                var level = false;
                foreach (var (at, high) in _edges)
                {
                    if (at <= middle)
                    {
                        level = high;
                    }
                }

                if ((k == 0 && level) || (k == 9 && !level))
                {
                    var at = start * 1000.0 / StepsPerSecond;
                    Error(string.Create(CultureInfo.InvariantCulture,
                        $"a framing error at {at:0.000} ms: {(k == 0 ? "the start bit is high" : "no stop bit")}"));
                    return;
                }

                if (k is >= 1 and <= 8 && level)
                {
                    value |= 1 << (k - 1);
                }
            }

            var wasFirst = _first;
            _first = false;
            if (!(wasFirst && value == 0x55))
            {
                Text.Write((byte)value);
            }
        }

        private void Error(string text)
        {
            _first = false;
            _chip.Print($"{Name} error: {text}");
        }
    }
}

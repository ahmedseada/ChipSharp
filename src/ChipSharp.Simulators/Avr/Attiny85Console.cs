using System.Text;
using ChipSharp.Simulators.Devices;

namespace ChipSharp.Simulators.Avr;

/// <summary>
/// The ATtiny85's console as tools/avr-sim/attiny85.mjs reads it (ChipSharp's own code): a ChipSharp program sends
/// Console.Write's text bit by bit on a pin, 8N1, and this reads that pin as a USB-UART adapter's RX would (the line high
/// while nothing drives it low, as the adapter's pull-up holds it), each byte timed in the CPU's cycles. It prints each
/// line as "CONSOLE: ..."; the first byte's bit width as measured ("CONSOLE 115942 baud, 8N1 on PB3 (bit 8.625 us = 69.00
/// cycles, 0.6% fast)"); and an error line for a byte whose bits are more than 2% off the speed or whose edges are not
/// where its bits are, or a framing error, which stops the run (exit code 3). Devices/PinConsole.cs, chipsim's console of
/// its other chips, counts in 62.5 ns steps and words its lines differently.
/// </summary>
internal sealed class Attiny85Console
{
    private readonly AvrCpu _cpu;
    private readonly double _clockHz;
    private readonly double _baud;
    private readonly double _bitCycles;
    private readonly string _name;
    private readonly Action<string> _print;
    private readonly Action<string> _fail;
    private readonly Action _decode;
    private readonly List<byte> _bytes = [];
    private List<byte> _line = [];
    private bool _high = true; // high while nothing drives it low (the adapter's pull-up)
    private long _frameStart; // the byte coming: its start bit's edge
    private List<(long At, bool High)>? _frameEdges; // and the edges after it (null: no byte coming)
    private long? _lastStart;
    private bool _measured;

    /// <summary>
    /// The console on pin <paramref name="name"/> at <paramref name="baud"/>: its lines go to <paramref name="print"/>, a
    /// timing error to <paramref name="fail"/> too (what stops the run).
    /// </summary>
    public Attiny85Console(AvrCpu cpu, double clockHz, double baud, string name, Action<string> print, Action<string> fail)
    {
        _cpu = cpu;
        _clockHz = clockHz;
        _baud = baud;
        _bitCycles = clockHz / baud;
        _name = name;
        _print = print;
        _fail = fail;
        _decode = Decode;
    }

    /// <summary>The bytes read so far (what --usart0 writes).</summary>
    public IReadOnlyList<byte> Bytes => _bytes;

    /// <summary>The run ends: a line the program did not end is printed as it is.</summary>
    public void Finish()
    {
        if (_line.Count > 0)
        {
            _print($"CONSOLE: {Encoding.Latin1.GetString([.. _line])} (no line ending)");
        }
    }

    /// <summary>The pin's level now: high unless the chip drives it low.</summary>
    public void Level(bool high)
    {
        if (high == _high)
        {
            return;
        }

        _high = high;
        var now = _cpu.Cycles;
        if (_frameEdges is not null)
        {
            _frameEdges.Add((now, high));
        }
        else if (!high)
        {
            if (_lastStart is { } last && now - last < 9.75 * _bitCycles)
            {
                Error($"a start bit {JsText.Fixed((now - last) / _bitCycles, 2)} bits after the one before: the stop bit is too short");
            }

            _lastStart = now;
            _frameStart = now;
            _frameEdges = [];
            // the byte read once its stop bit's middle has passed; at no speed (0 baud: bits of no end) never
            var delay = Math.Ceiling(9.6 * _bitCycles);
            if (delay < long.MaxValue / 2)
            {
                _cpu.AddClockEvent(_decode, (long)delay);
            }
        }
    }

    private void Error(string text)
    {
        _print($"CONSOLE error: {text}");
        _fail($"the console's timing went wrong: {text}");
    }

    private void Decode()
    {
        var start = _frameStart;
        var edges = _frameEdges!;
        _frameEdges = null;
        // the bit width: from the edges after the start, each a whole number of bits from it, that number taken with the
        // width the edges before it gave (so a width some bits off is still counted right)
        var width = _bitCycles;
        double span = 0;
        foreach (var edge in edges)
        {
            double offset = edge.At - start;
            var n = JsText.Round(offset / width);
            if (n >= 1 && n <= 9 && n >= span)
            {
                span = n;
                width = offset / n;
            }
        }

        var error = width / _bitCycles - 1;
        double jitter = 0;
        foreach (var edge in edges)
        {
            double offset = edge.At - start;
            jitter = Math.Max(jitter, Math.Abs(offset - JsText.Round(offset / width) * width) / width);
        }

        if (!_measured && span >= 5)
        {
            _measured = true;
            var baud = _clockHz / width;
            _print($"CONSOLE {JsText.Number(JsText.Round(baud))} baud, 8N1 on {_name} (bit {JsText.Fixed(width * 1e6 / _clockHz, 3)} us = " +
                $"{JsText.Fixed(width, 2)} cycles, {JsText.Fixed(Math.Abs(baud / _baud * 100 - 100), 1)}% " +
                $"{(baud >= _baud ? "fast" : "slow")})");
        }

        if (span > 0 && Math.Abs(error) > 0.02)
        {
            Error($"the bits of a byte are {JsText.Fixed(Math.Abs(error) * 100, 1)}% {(error < 0 ? "short of" : "long for")} " +
                $"{JsText.Number(_baud)} baud");
            return;
        }

        if (jitter > 0.05)
        {
            Error($"an edge is {JsText.Fixed(jitter * 100, 1)}% of a bit off the byte's bit times");
            return;
        }

        // each bit's level at its middle
        var bits = new int[10];
        for (var k = 0; k < 10; k++)
        {
            var time = start + (k + 0.5) * _bitCycles;
            var level = false; // the start bit
            foreach (var edge in edges)
            {
                if (edge.At <= time)
                {
                    level = edge.High;
                }
            }

            bits[k] = level ? 1 : 0;
        }

        if (bits[0] != 0 || bits[9] != 1)
        {
            Error($"a framing error at [{JsText.Fixed(start * 1000.0 / _clockHz, 3),10} ms]: " +
                (bits[0] != 0 ? "the start bit is high" : "no stop bit"));
            return;
        }

        var value = 0;
        for (var k = 1; k <= 8; k++)
        {
            value |= bits[k] << (k - 1);
        }

        _bytes.Add((byte)value);
        if (value == 0x0a)
        {
            var line = Encoding.Latin1.GetString([.. _line]);
            _print($"CONSOLE: {(line.EndsWith('\r') ? line[..^1] : line)}");
            _line = [];
        }
        else
        {
            _line.Add((byte)value);
        }
    }
}

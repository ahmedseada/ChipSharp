// ChipSharp's own (W6e P3): tools/rp2040-sim/devices/i2s.mjs in C#, for chipsim rp2040's --i2s: the same parts, the same
// lines. Its option is parsed where run.mjs parses it (Rp2/Rp2040Run.cs, parseI2sOption).

using System.Buffers.Binary;
using System.Globalization;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// An --i2s: the part (mic, mic-right or speaker), its SCK, WS and data pins (GPIO numbers), and for a microphone the
/// sine's frequency or the file of its samples (one of them, or neither for a speaker without a file); a speaker's file is
/// the one it writes.
/// </summary>
public sealed record I2sOption(string Kind, IReadOnlyList<int> Pins, double? Hertz, string? File);

/// <summary>
/// An I2S microphone or an I2S speaker on three pins each, for the --i2s option, as tools/rp2040-sim/devices/i2s.mjs
/// models them. The chip is the bus's controller (ChipSharp.Hardware.I2s, on the RP2040's PIO): it drives SCK and WS,
/// and the parts watch their edges with the simulated times, as the parts do, in the Philips format (the I2S bus
/// specification, Philips 1986, Figure 3: WS changes one SCK before a slot's most significant bit; data changes on SCK's
/// falling edge and is read on its rising edge; a slot as long as the SCKs between two changes of WS).
/// <code>
/// --i2s mic@&lt;sck&gt;,&lt;ws&gt;,&lt;sd&gt;[=&lt;hertz&gt;|=&lt;file&gt;]   an INMP441 (TDK InvenSense's datasheet DS-INMP441-00, "I2S Data
///                                       Interface", Figure 7): its L/R pin low, so it sends in the left slot (WS low),
///                                       24 bits from the most significant, then zeros to the slot's end, and nothing
///                                       (its SD at rest, low) in the right; a sine of the frequency (1000 Hz unless
///                                       given) at half its full scale, or a file's samples one a frame (16-bit
///                                       little-endian, mono, raw: the file's samples in the top 16 of the 24 bits, then
///                                       from the start again)
/// --i2s mic-right@&lt;sck&gt;,&lt;ws&gt;,&lt;sd&gt;[=...]         the same with L/R high: the right slot
/// --i2s speaker@&lt;sck&gt;,&lt;ws&gt;,&lt;din&gt;[=&lt;file&gt;]       a MAX98357A (Analog Devices' datasheet 19-7258, "I2S/Left-Justified
///                                       Mode", Figure 4) that keeps both slots: every 10 ms of what it heard a line,
///                                       and the samples into the file at the end (16-bit little-endian, stereo, raw:
///                                       each slot's top 16 bits)
/// </code>
/// What it prints:
/// <code>
/// I2S microphone GPIO14/15/16: a 1000 Hz sine, left slot          once, when the run starts
/// I2S microphone GPIO14/15/16: 512 slots sent (16000 Hz, 32-bit slots)   at the end
/// I2S speaker GPIO26/27/15: 160 frames, 16000 Hz, 32-bit slots; left peak 8000, 500 Hz; right silent
///                                       each 10 ms: the frames, the rate and the slot's width as heard, each slot's
///                                       largest sample (its top 16 bits) and its frequency by the rising zero crossings
/// </code>
/// A part is made with the chip (its time: <see cref="SimulatedChip.Nanoseconds"/>, the clock's nanos), a report, which
/// prints a line with the simulated time, and drive(pin, high), which drives an input pin from outside (the microphone's
/// SD); the runner calls <see cref="Level"/> at each change of a pin it watches, while the chip's time is the change's.
/// </summary>
public abstract class I2sDevice
{
    private protected I2sDevice(IReadOnlyList<int> pins, string what)
    {
        Sck = pins[0];
        Ws = pins[1];
        Data = pins[2];
        foreach (var pin in pins)
        {
            Levels[pin] = false;
        }

        Label = $"I2S {what} GPIO{Text(pins[0])}/{Text(pins[1])}/{Text(pins[2])}";
    }

    /// <summary>The part's SCK pin.</summary>
    public int Sck { get; }

    /// <summary>The part's WS pin.</summary>
    public int Ws { get; }

    /// <summary>The part's data pin: the microphone's SD, the speaker's DIN.</summary>
    public int Data { get; }

    // What the chip drives, as a part reads it: SCK's and WS's levels (and the data pin's, for the speaker)
    private protected Dictionary<int, bool> Levels { get; } = [];

    private protected string Label { get; }

    /// <summary>The part an option names, its three pins watched (i2s.mjs's createI2sDevice).</summary>
    public static I2sDevice Create(I2sOption option, SimulatedChip chip, Action<string> report, Action<int, bool> drive)
    {
        ArgumentNullException.ThrowIfNull(option);
        return option.Kind == "speaker"
            ? new I2sSpeaker(option, chip, report)
            : new I2sMicrophone(option, chip, report, drive);
    }

    /// <summary>A pin the part watches is now driven high or low by the chip.</summary>
    public abstract void Level(int pin, bool high);

    /// <summary>The run has stopped: what the part has not printed yet, and its file.</summary>
    public abstract void Finish();

    private protected static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>An INMP441 on SCK, WS and SD (mic, or mic-right with its L/R pin high): see <see cref="I2sDevice"/>.</summary>
public sealed class I2sMicrophone : I2sDevice
{
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly Action<int, bool> _drive;
    private readonly int _slot;
    private readonly double? _hertz;
    private readonly byte[]? _samples;
    private int _word;          // the 32 bits of the slot being sent, most significant first
    private int _bit = 32;      // the next bit of it to send (32: none)
    private int? _wsAtRise;     // WS as the last rising edge of SCK saw it
    private long _sent;
    private long _frame;
    private long _edges;        // rising edges of SCK in the slot so far, for the slot's width
    private long _width;
    private double? _lastSlotAt;
    private double _rate;

    public I2sMicrophone(I2sOption option, SimulatedChip chip, Action<string> report, Action<int, bool> drive)
        : base((option ?? throw new ArgumentNullException(nameof(option))).Pins, "microphone")
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(drive);
        _chip = chip;
        _report = report;
        _drive = drive;
        _slot = option.Kind == "mic-right" ? 1 : 0;
        _hertz = option.Hertz;
        _samples = option.File is null ? null : File.ReadAllBytes(option.File);
        report($"{Label}: {(_hertz is { } hertz ? $"a {JsText.Number(hertz)} Hz sine" : $"the samples of {option.File}")}, " +
            $"{(_slot == 0 ? "left" : "right")} slot");
        drive(Data, false);
    }

    // The 24-bit sample of the frame now: the sine at the simulated time, or the file's next sample (a file of fewer than
    // two bytes gives the sine of no frequency, 0, as i2s.mjs's null hertz does)
    private double Sample()
    {
        if (_samples is not null && _samples.Length >= 2)
        {
            var at = (_frame * 2) % (_samples.Length - (_samples.Length % 2));
            return BinaryPrimitives.ReadInt16LittleEndian(_samples.AsSpan((int)at)) * 256;
        }

        return JsText.Round(Math.Sin((2 * Math.PI * (_hertz ?? 0) * _chip.Nanoseconds) / 1e9) * 0x3fffff);
    }

    public override void Level(int pin, bool high)
    {
        Levels[pin] = high;
        if (pin != Sck)
        {
            return;
        }

        var ws = Levels.GetValueOrDefault(Ws) ? 1 : 0;
        if (high)
        {
            // a rising edge: WS changed since the last one, so the next falling edge starts a slot (one SCK later, Philips)
            _edges++;
            if (_wsAtRise is { } before && ws != before)
            {
                _width = _edges;
                _edges = 0;
                if (ws == _slot)
                {
                    var now = _chip.Nanoseconds;
                    if (_lastSlotAt is { } last)
                    {
                        _rate = JsText.Round(1e9 / (now - last));
                    }

                    _lastSlotAt = now;
                    _word = (Rp2.Js.ToInt32(Sample()) & 0xffffff) << 8;
                    _bit = 0;
                    _frame++;
                    _sent++;
                }
                else
                {
                    _bit = 32; // the other slot: SD at rest
                }
            }

            _wsAtRise = ws;
        }
        else
        {
            // a falling edge: the next bit out, the most significant first; low past the 24th and in the other slot
            var output = _bit < 32 && ((unchecked((uint)_word) >> (31 - _bit)) & 1) == 1;
            if (_bit < 32)
            {
                _bit++;
            }

            _drive(Data, output);
        }
    }

    public override void Finish() =>
        _report($"{Label}: {Text(_sent)} slots sent ({JsText.Number(_rate)} Hz, {Text(_width)}-bit slots)");
}

/// <summary>A MAX98357A on SCK, WS and DIN that keeps both slots: see <see cref="I2sDevice"/>.</summary>
public sealed class I2sSpeaker : I2sDevice
{
    private readonly SimulatedChip _chip;
    private readonly Action<string> _report;
    private readonly string? _file;
    private readonly List<int> _kept = [];
    private uint _word;
    private int _bits;
    private int? _wsAtRise;
    private int _width;
    private Window _window = new();
    private double? _windowStart;

    public I2sSpeaker(I2sOption option, SimulatedChip chip, Action<string> report)
        : base((option ?? throw new ArgumentNullException(nameof(option))).Pins, "speaker")
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(report);
        _chip = chip;
        _report = report;
        _file = option.File;
    }

    public override void Level(int pin, bool high)
    {
        Levels[pin] = high;
        if (pin != Sck || !high)
        {
            return;
        }

        // a rising edge: the data bit read; at a change of WS it is the last bit of the slot that ends (Philips)
        var ws = Levels.GetValueOrDefault(Ws) ? 1 : 0;
        var bit = Levels.GetValueOrDefault(Data) ? 1u : 0u;
        _word = (_word << 1) | bit;
        _bits++;
        if (_wsAtRise is { } before && ws != before)
        {
            SlotEnded(before);
        }

        _wsAtRise = ws;
    }

    private void SlotEnded(int slot)
    {
        var width = _bits;
        // (a shift by the low 5 bits of its count, as JavaScript's >>> and << shift)
        var top = width >= 16 ? (int)((_word >> (width - 16)) & 0xffff) : (int)((_word << (16 - width)) & 0xffff);
        var sample = top >= 0x8000 ? top - 0x10000 : top;
        _word = 0;
        _bits = 0;
        if (width != 16 && width != 32)
        {
            return; // the first, cut short by the run's start
        }

        _width = width;
        var now = _chip.Nanoseconds;
        _windowStart ??= now;
        var w = _window;
        w.Peak[slot] = Math.Max(w.Peak[slot], Math.Abs(sample));
        w.Heard[slot] = w.Heard[slot] || sample != 0;
        if (w.Last[slot] < 0 && sample >= 0)
        {
            w.Crossings[slot]++;
        }

        w.Last[slot] = sample;
        if (slot == 1)
        {
            w.Frames++;
        }

        if (_file is not null)
        {
            _kept.Add(sample);
        }

        if (now - _windowStart.Value >= 10e6)
        {
            Print(now - _windowStart.Value);
            _windowStart = now;
            _window = new Window();
        }
    }

    private void Print(double nanos)
    {
        var w = _window;
        var seconds = nanos / 1e9;
        string Slot(int index, string name) => w.Heard[index]
            ? $"{name} peak {Text(w.Peak[index])}, {JsText.Number(JsText.Round(w.Crossings[index] / seconds))} Hz"
            : $"{name} silent";
        _report($"{Label}: {Text(w.Frames)} frames, {JsText.Number(JsText.Round(w.Frames / seconds))} Hz, {Text(_width)}-bit slots; " +
            $"{Slot(0, "left")}; {Slot(1, "right")}");
    }

    public override void Finish()
    {
        if (_window.Frames > 0 && _windowStart is { } start)
        {
            Print(_chip.Nanoseconds - start);
        }

        if (_file is not null)
        {
            var bytes = new byte[_kept.Count * 2];
            for (var i = 0; i < _kept.Count; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)_kept[i]);
            }

            File.WriteAllBytes(_file, bytes);
            _report($"{Label}: {Text(_kept.Count)} samples written to {_file}");
        }
    }

    // What the speaker heard in a window of 10 ms: the frames, and for each slot (left, right) its largest sample, its
    // rising zero crossings, its last sample, and whether any sample was not 0
    private sealed class Window
    {
        public long Frames { get; set; }

        public int[] Peak { get; } = [0, 0];

        public long[] Crossings { get; } = [0, 0];

        public int[] Last { get; } = [0, 0];

        public bool[] Heard { get; } = [false, false];
    }
}

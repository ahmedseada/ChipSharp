namespace ChipSharp.Simulators.Devices;

/// <summary>What a MAX6675 measures: quarters of a degree, and whether the thermocouple is open.</summary>
public sealed record Max6675Value(int Quarters, bool Open);

/// <summary>What a MAX31855 measures: the thermocouple's quarters, its fault bits (1 open, 2 GND, 4 VCC), the chip's sixteenths.</summary>
public sealed record Max31855Value(int Quarters, int Sixteenths, int Fault, string Couple);

/// <summary>
/// What Maxim's thermocouple converters share, on an SPI bus each with its chip select on a pin of the program's (--spi
/// 0=max6675@PB2=25.75 and --spi 0=max31855@PB2=-0.25/25.0625; <see cref="SpiParts"/> has the options), as their
/// datasheets describe them and tools/rp2040-sim/devices/thermocouples.mjs models them: the bytes sent while chip select
/// is low, the mode and the clock they take. Each read is a line; what a program does wrong is said, the mode and the
/// clock once:
/// <code>
/// SPI0 MAX6675 read 0339: 25.75 C
/// SPI0 MAX6675 read 0001: 0 C, 12.3 ms into a measurement, which starts over
/// SPI0 MAX31855 read fffc1900: -0.25 C, the chip 25 C
/// SPI0 MAX31855 read 7ffd1901: open, the chip 25 C
/// </code>
/// </summary>
public abstract class ThermocoupleConverter : ISpiDevice
{
    private readonly int _length;
    private readonly double _fastest;
    private readonly HashSet<string> _said = [];
    private byte[]? _answer; // the bytes of this select, once its first is asked for
    private int _sent;

    protected ThermocoupleConverter(string name, int bytes, double fastest, SimulatedChip chip, Action<string> report)
    {
        Name = name;
        _length = bytes;
        _fastest = fastest;
        Chip = chip;
        Report = report;
    }

    public string Name { get; }

    protected SimulatedChip Chip { get; }

    protected Action<string> Report { get; }

    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode != 0)
        {
            Once($"SPI mode {mode}: its first bit is out when chip select falls, and it is read in mode 0");
        }

        if (hertz > _fastest)
        {
            Once($"clock {hertz} Hz, above its {JsText.Number(_fastest / 1e6)} MHz");
        }

        if (_answer is null)
        {
            _answer = Select();
            _sent = 0;
        }

        var at = _sent++;
        return at < _answer.Length ? _answer[at] : (byte)0;
    }

    public virtual void Deselect()
    {
        if (_answer is not null && _sent != _length)
        {
            Report($"{Name} a select of {_sent} bytes, not {_length}");
        }

        _answer = null;
    }

    /// <summary>A line said once.</summary>
    protected void Once(string text)
    {
        if (_said.Add(text))
        {
            Report($"{Name} {text}");
        }
    }

    /// <summary>The bytes this select reads, worked out when its first byte is asked for.</summary>
    protected abstract byte[] Select();
}

/// <summary>
/// The MAX6675 (19-2235, Rev 1, 3/02): a measurement starts when chip select goes high (and at power-up) and takes at most
/// 0.22 s, which is what it takes here; chip select going low before its end stops it, and what is read is the
/// measurement before. 16 bits, most significant first, in SPI mode 0, up to 4.3 MHz: bit 15 always 0, bits 14-3 the
/// temperature in quarters of a degree from 0 to 1023.75 C, bit 2 1 for an open thermocouple, bit 1 always 0, bit 0
/// three-state (read as 1 here, so that a driver that used it would show). The sheet does not say what bits 14-3 are with
/// the thermocouple open: all 1 here.
/// </summary>
public sealed class Max6675 : ThermocoupleConverter
{
    private const double MeasurementNanoseconds = 220e6;

    private readonly IReadOnlyList<(double At, Max6675Value Value)> _changes;
    private double _started; // when the measurement under way started
    private Max6675Value _result = new(0, false);

    public Max6675(IReadOnlyList<(double At, Max6675Value Value)> changes, SimulatedChip chip, Action<string> report)
        : base("MAX6675", 2, 4.3e6, chip, report) => _changes = changes;

    /// <summary>"25.75" or "open": quarters of a degree and whether it is open; null when it is neither.</summary>
    public static Max6675Value? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text == "open")
        {
            return new Max6675Value(4095, true);
        }

        var quarters = JsText.Round(Timeline.ParseNumber(text) * 4);
        return quarters is >= 0 and <= 4095 ? new Max6675Value((int)quarters, false) : null;
    }

    public override void Deselect()
    {
        base.Deselect();
        _started = Chip.Nanoseconds;
    }

    protected override byte[] Select()
    {
        var now = Chip.Nanoseconds;
        var gone = now - _started;
        if (gone >= MeasurementNanoseconds)
        {
            _result = Timeline.ValueAt(_changes, _started + MeasurementNanoseconds);
        }

        var (quarters, open) = _result;
        var word = (quarters << 3) | (open ? 4 : 0) | 1;
        Report($"MAX6675 read {JsText.Hex(word, 4)}: {(open ? "open" : $"{JsText.Number(quarters / 4.0)} C")}" +
            (gone < MeasurementNanoseconds ? $", {JsText.Fixed(gone / 1e6, 1)} ms into a measurement, which starts over" : ""));
        return [(byte)(word >> 8), (byte)word];
    }
}

/// <summary>
/// The MAX31855 (19-5793, Rev 2, 2/12): it measures all the time, 70 ms each, and takes a result over only while chip
/// select is high; the first good one is 200 ms after power-up. 32 bits, most significant first, in SPI mode 0, up to
/// 5 MHz (tables 2 and 3): bits 31-18 the thermocouple in quarters of a degree, signed, bit 17 always 0, bit 16 any fault,
/// bits 15-4 the chip in sixteenths of a degree, signed, bit 3 always 0, bits 2, 1 and 0 the thermocouple shorted to VCC,
/// to GND, open. An open one reads 0 and thirteen 1s in bits 31-18 (Serial Interface).
/// </summary>
public sealed class Max31855 : ThermocoupleConverter
{
    private const double MeasurementNanoseconds = 70e6, FirstNanoseconds = 200e6;

    private readonly IReadOnlyList<(double At, Max31855Value Value)> _changes;

    public Max31855(IReadOnlyList<(double At, Max31855Value Value)> changes, SimulatedChip chip, Action<string> report)
        : base("MAX31855", 4, 5e6, chip, report) => _changes = changes;

    /// <summary>"100.75/25.0625", "-0.25" or "open/20": the thermocouple's quarters and fault bits, and the chip's sixteenths.</summary>
    public static Max31855Value? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = text.Split('/');
        var couple = parts[0];
        var sixteenths = JsText.Round(Timeline.ParseNumber(parts.Length > 1 ? parts[1] : "25") * 16);
        var fault = couple switch
        {
            "open" => 1,
            "gnd" => 2,
            "vcc" => 4,
            _ => 0,
        };
        // the sheet gives bits 31-18 for an open thermocouple only; the same here for the two shorts
        var quarters = fault == 0 ? JsText.Round(Timeline.ParseNumber(couple) * 4) : 0x1FFF;
        return parts.Length <= 2 && quarters is >= -8192 and <= 8191 && sixteenths is >= -2048 and <= 2047
            ? new Max31855Value((int)quarters, (int)sixteenths, fault, couple)
            : null;
    }

    protected override byte[] Select()
    {
        var now = Chip.Nanoseconds;
        if (now < FirstNanoseconds)
        {
            Once("read before its first good measurement, 200 ms after power-up");
        }

        // the last measurement that ended before chip select went low
        var ended = Math.Floor(now / MeasurementNanoseconds) * MeasurementNanoseconds;
        var (quarters, sixteenths, fault, couple) = Timeline.ValueAt(_changes, ended);
        var word = (uint)(((quarters & 0x3FFF) << 18) | (fault == 0 ? 0 : 0x10000) | ((sixteenths & 0xFFF) << 4) | fault);
        Report($"MAX31855 read {word:x8}: {(fault == 0 ? $"{JsText.Number(quarters / 4.0)} C" : couple)}, " +
            $"the chip {JsText.Number(sixteenths / 16.0)} C");
        return [(byte)(word >> 24), (byte)(word >> 16), (byte)(word >> 8), (byte)word];
    }
}

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// A chain of WS2812B LEDs (or SK6812RGBW ones) on an SPI bus: TX to the first LED's DIN, SCK to nothing, as
/// tools/rp2040-sim/devices/ws2812.mjs models it. The program draws the LEDs' bits with the bus (ChipSharp.Components'
/// Ws2812): 4 bits of the bus for each bit of an LED, 1000 for a 0, 1100 or 1110 for a 1 (any other nibble is no bit an
/// LED takes, and is reported). The first LED keeps the first 24 bits (32 for an SK6812RGBW) and passes the rest on, the
/// next LED the next 24, and so on; a low longer than the reset time (280 us, the WS2812B-V5's RES) ends the frame, and
/// every LED shows what it took (Worldsemi's WS2812B-V5/W datasheet, "Data transmission method"). What it prints:
/// <code>
/// WS2812 ff0000 000000 0000ff        a frame, when the line has been low for 280 us: each LED's colour, the first LED
///                                    first, as red, green and blue in hex (the LED takes green, red, blue)
/// SK6812RGBW 0a141e28 ...            the same for an RGBW chain: red, green, blue, white (it takes them in that order:
///                                    Opsco's SK6812RGBW datasheet, section 13)
/// WS2812 at 2000000 Hz a 0 is high 500 ns, low 1500 ns: a WS2812B-V5 wants high 220 to 380 ns, low 580 to 1000 ns
///                                    the bus's clock makes pulses outside the datasheet's table (once a clock): the
///                                    LEDs would not read these bits right, though the colours above are what was sent
/// WS2812 byte 0x5a is not two bits of an LED (1000 a 0, 1100 or 1110 a 1)
/// </code>
/// The times are each datasheet's table: for 1100, the WS2812B-V5's (T0H 220 to 380 ns, T0L, T1H and T1L 580 ns to
/// 1 us), or the SK6812RGBW's (0.3, 0.9, 0.6 and 0.6 us, each 0.15 us either way); for 1110, the earlier WS2812B's (0.4,
/// 0.85, 0.8 and 0.45 us, each 150 ns either way). A pause between bytes is not modelled: the simulators send each byte
/// when the program does, and every byte's last bit is a low.
/// </summary>
public sealed class Ws2812 : ISpiDevice
{
    private const double ResetNanoseconds = 280_000;

    /// <summary>A table: its name, and the lowest and highest nanoseconds of a 0's high and low and a 1's high and low.</summary>
    private sealed record Table(string Name, (int Min, int Max) ZeroHigh, (int Min, int Max) ZeroLow, (int Min, int Max) OneHigh,
        (int Min, int Max) OneLow);

    private static readonly Table V5 = new("WS2812B-V5", (220, 380), (580, 1000), (580, 1000), (580, 1000));
    private static readonly Table Earlier = new("WS2812B before V5", (250, 550), (700, 1000), (650, 950), (300, 600));
    private static readonly Table Sk6812 = new("SK6812RGBW", (150, 450), (750, 1050), (450, 750), (450, 750));

    private readonly bool _rgbw;
    private readonly Action<string> _report;
    private readonly List<int> _bits = []; // the frame's bits so far
    private readonly HashSet<string> _checked = []; // the clocks and codes whose times have been checked
    private readonly DeviceAlarm _latch;
    private int _one = 0b1100; // the code of a 1 the program sends (the last one seen), which says whose table it follows

    /// <summary><paramref name="rgbw"/>: an SK6812RGBW chain (32 bits an LED: red, green, blue, white); else WS2812B (24: green, red, blue).</summary>
    public Ws2812(bool rgbw, SimulatedChip chip, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(chip);
        _rgbw = rgbw;
        _report = report;
        Name = rgbw ? "SK6812RGBW" : "WS2812";
        _latch = chip.CreateAlarm(Show);
    }

    public string Name { get; }

    /// <summary>One byte from the bus, its two nibbles two bits of an LED; nothing comes back (DOUT is not RX).</summary>
    public byte? Transfer(byte value, int mode, int hertz)
    {
        foreach (var nibble in new[] { value >> 4, value & 0x0F })
        {
            if (nibble == 0b1000)
            {
                _bits.Add(0);
            }
            else if (nibble is 0b1100 or 0b1110)
            {
                _bits.Add(1);
                _one = nibble;
                Check(nibble, hertz);
            }
            else
            {
                _report($"{Name} byte 0x{JsText.Hex(value)} is not two bits of an LED (1000 a 0, 1100 or 1110 a 1)");
                break;
            }
        }

        Check(0b1000, hertz);
        _latch.Schedule(ResetNanoseconds);
        return null;
    }

    /// <summary>The run ends with a frame not yet shown (the line not low for the reset time): shows what it has.</summary>
    public void Finish()
    {
        _latch.Cancel();
        Show();
    }

    // The times of a code at the bus's clock against the table the program's 1 code is for (an SK6812RGBW's own):
    // reported once a clock and code.
    private void Check(int nibble, int hertz)
    {
        if (hertz <= 0)
        {
            return;
        }

        var table = _rgbw ? Sk6812 : _one == 0b1110 ? Earlier : V5;
        if (!_checked.Add($"{hertz} {nibble} {table.Name}"))
        {
            return;
        }

        var bit = 1e9 / hertz;
        var highBits = nibble == 0b1000 ? 1 : nibble == 0b1100 ? 2 : 3;
        var high = highBits * bit;
        var low = (4 - highBits) * bit;
        var ((highMin, highMax), (lowMin, lowMax)) = nibble == 0b1000 ? (table.ZeroHigh, table.ZeroLow) : (table.OneHigh, table.OneLow);
        if (high < highMin || high > highMax || low < lowMin || low > lowMax)
        {
            _report($"{Name} at {hertz} Hz a {(nibble == 0b1000 ? 0 : 1)} is high {JsText.Number(JsText.Round(high))} ns, " +
                $"low {JsText.Number(JsText.Round(low))} ns: a {table.Name} wants high {highMin} to {highMax} ns, low {lowMin} to " +
                $"{lowMax} ns");
        }
    }

    // The line has been low for the reset time: every LED shows the bits it took (no line when no bit came).
    private void Show()
    {
        if (_bits.Count == 0)
        {
            return;
        }

        var size = _rgbw ? 32 : 24;
        var colours = new List<string>();
        for (var at = 0; at + size <= _bits.Count; at += size)
        {
            var bytes = new int[size / 8];
            for (var channel = 0; channel < bytes.Length; channel++)
            {
                for (var i = 0; i < 8; i++)
                {
                    bytes[channel] = (bytes[channel] << 1) | _bits[at + (8 * channel) + i];
                }
            }

            // a WS2812B takes green, red, blue: shown as red, green, blue
            colours.Add(_rgbw
                ? JsText.Hex(bytes[0]) + JsText.Hex(bytes[1]) + JsText.Hex(bytes[2]) + JsText.Hex(bytes[3])
                : JsText.Hex(bytes[1]) + JsText.Hex(bytes[0]) + JsText.Hex(bytes[2]));
        }

        var left = _bits.Count % size;
        _report($"{Name} {string.Join(' ', colours)}{(left == 0 ? "" : $" (and {left} bits more)")}".TrimEnd());
        _bits.Clear();
    }
}

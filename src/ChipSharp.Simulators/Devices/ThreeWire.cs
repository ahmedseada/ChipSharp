namespace ChipSharp.Simulators.Devices;

/// <summary>
/// The 3-wire (3-line, 9-bit) serial interface of a display, over a model of the same display with a D/C pin: --spi
/// 0=ili9341-3wire@PB2,PB0=screen.png (<see cref="SpiParts"/>), as tools/rp2040-sim/devices/three-wire.mjs has it. While
/// its chip select is low every nine clocks are a frame, a bit that says command (0) or data (1) and then a byte, the most
/// significant bit first, as the datasheets of the ILI9341 (V1.11, 7.1.9), the ST7789VW (V1.0, 8.4) and the ST7735S (V1.1,
/// 9.4) have it. The bus hands over its bytes as ever; how they were made into clocks does not show on the wire, so this
/// cuts their bits into frames and gives the model each frame's byte, with the first bit in place of the D/C pin's level.
/// <para>
/// A frame that is not finished when the chip select goes high is dropped, and the next one begins with the next select
/// ("Data Transfer Break and Recovery": ILI9341 7.1.11, ST7789VW 8.5, ST7735S 9.5). What was dropped is counted, at the
/// end:
/// </para>
/// <code>
/// SPI0 ILI9341 3-wire: 22857 frames, 167 bits of unfinished frames dropped
/// </code>
/// </summary>
public sealed class ThreeWire : ISpiDevice
{
    private readonly ISpiDevice _display;
    private readonly Action<string> _report;
    private bool _data; // the first bit of the last frame: D/C as the model reads it
    private int _held; // the bits of a frame that is not finished
    private int _bits;
    private long _frames;
    private long _dropped;

    /// <summary>
    /// The display <paramref name="make"/> makes, given what it reads as its D/C pin's level (any model that reads a D/C
    /// pin), on three wires; <paramref name="report"/> prints a line of the bus's.
    /// </summary>
    public ThreeWire(Func<Func<bool>, ISpiDevice> make, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(make);
        _display = make(() => _data);
        _report = report;
    }

    public string Name => _display.Name;

    public byte? Transfer(byte value, int mode, int hertz)
    {
        _held = (_held << 8) | value;
        _bits += 8;
        if (_bits >= 9)
        {
            _bits -= 9;
            var frame = _held >> _bits;
            _held &= (1 << _bits) - 1;
            _frames++;
            _data = (frame & 0x100) != 0;
            _display.Transfer((byte)(frame & 0xFF), mode, hertz);
        }

        return null;
    }

    public void Deselect()
    {
        _dropped += _bits;
        _held = 0;
        _bits = 0;
        _display.Deselect();
    }

    public void Finish()
    {
        _report($"{_display.Name} 3-wire: {_frames} frames, {_dropped} bits of unfinished frames dropped");
        _display.Finish();
    }
}

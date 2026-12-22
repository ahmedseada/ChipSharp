namespace ChipSharp.Simulators.Devices;

/// <summary>
/// The Microchip MCP4822 two-channel 12-bit DAC on an SPI bus, with its chip select on a pin of the program's
/// (--spi 0=mcp4822@PB2), as its datasheet (DS20002249B, MCP4802/4812/4822) describes it and
/// tools/rp2040-sim/devices/mcp4822.mjs models it:
/// <list type="bullet">
/// <item>a write is 16 bits while chip select is low, most significant first, in SPI mode 0 or 3 (5.1: modes 0,0 and
/// 1,1), up to 20 MHz: bit 15 the channel (0 A, 1 B), bit 14 ignored, bit 13 GA (1: gain 1x, 0: 2x), bit 12 SHDN (1: on,
/// 0: that channel shut down, its output 500 kohm to ground), bits 11-0 the code (register 5-1); clocks after the 16th
/// are ignored, and chip select going high before the 16th aborts the write (5.2)</item>
/// <item>the output, VOUT = 2.048 V x code / 4096 x gain (equation 4-1, register 5-1), changes when chip select goes
/// high (/LDAC tied low, as 3.5 allows and a board that does not use it wires it; a pin on /LDAC is not modelled)</item>
/// <item>both channels start shut down (4.1.3, the power-on reset)</item>
/// </list>
/// Each write is a line, with the bus's name before it; a select of fewer than 16 bits changes nothing, and one of more
/// takes the first 16, each saying so; a mode or clock it does not take is said once:
/// <code>
/// SPI0 MCP4822 A: code 2048, gain 2x, on: 2.048 V
/// SPI0 MCP4822 B: code 0, gain 1x, shut down
/// SPI0 MCP4822 a select of 1 byte: not 16 bits, ignored
/// SPI0 MCP4822 a select of 3 bytes: the first 16 bits taken, the rest ignored
/// SPI0 MCP4822 SPI mode 1: the chip takes mode 0 or 3
/// </code>
/// </summary>
public sealed class Mcp4822(Action<string> report) : ISpiDevice
{
    private readonly List<byte> _bytes = [];
    private readonly double?[] _outputs = new double?[2]; // each channel's volts; null while shut down
    private readonly HashSet<string> _said = [];

    public string Name => "MCP4822";

    /// <summary>A byte from the bus while chip select is low: it sends nothing back (its SDO is not wired).</summary>
    public byte? Transfer(byte value, int mode, int hertz)
    {
        if (mode is 1 or 2)
        {
            Once($"SPI mode {mode}: the chip takes mode 0 or 3");
        }

        if (hertz > 20e6)
        {
            Once($"clock {hertz} Hz, above its 20 MHz");
        }

        _bytes.Add(value);
        return null;
    }

    /// <summary>Chip select goes high: a write of 16 bits (the first 16) is carried out.</summary>
    public void Deselect()
    {
        var bytes = _bytes.ToArray();
        _bytes.Clear();
        if (bytes.Length == 0)
        {
            return;
        }

        if (bytes.Length < 2)
        {
            report("MCP4822 a select of 1 byte: not 16 bits, ignored");
            return;
        }

        if (bytes.Length > 2)
        {
            report($"MCP4822 a select of {bytes.Length} bytes: the first 16 bits taken, the rest ignored");
        }

        var word = (bytes[0] << 8) | bytes[1];
        var channel = word >> 15;
        var gain = (word & 0x2000) != 0 ? 1 : 2;
        var on = (word & 0x1000) != 0;
        var code = word & 0xFFF;
        _outputs[channel] = on ? 2.048 * code * gain / 4096 : null;
        report($"MCP4822 {(channel == 0 ? 'A' : 'B')}: code {code}, gain {gain}x, " +
            (on ? $"on: {JsText.Fixed(_outputs[channel]!.Value, 3)} V" : "shut down"));
    }

    /// <summary>A channel's output in volts (0 shut down), for a device beside it.</summary>
    public double Volts(int channel) => _outputs[channel] ?? 0;

    private void Once(string text)
    {
        if (_said.Add(text))
        {
            report($"MCP4822 {text}");
        }
    }
}

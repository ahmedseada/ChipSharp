using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Microchip MCP4822 digital-to-analog converter on an SPI bus: two analog outputs (VOUTA and VOUTB), 12 bits each,
/// against a 2.048 V reference inside the chip, so it needs none wired; or its siblings, the MCP4812 (10 bits) and the
/// MCP4802 (8 bits). For a board without analog outputs (most of them: see ChipSharp.Hardware's Dac). <see cref="Spi.Open"/>
/// the bus, then make one:
/// <code>
/// Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 8_000_000, mode: 0);   // the DAC only listens: no RX
/// var dac = new Mcp4822(bus: 0, cs: 17);              // LDAC tied to GND: each output changes as it is written
/// dac.Write(0, 2048);                                 // VOUTA: step 2048 of 4096 of 2.048 V, 1.024 V
/// dac.Write(1, 3000, doubleGain: true);               // VOUTB: step 3000 of 4096 of 4.096 V, 3.000 V
/// dac.Millivolts(0, 1500);                            // VOUTA: 1.500 V (the step and the gain worked out)
/// dac.Shutdown(1);                                    // VOUTB off: 500 kOhm to GND
/// var pair = new Mcp4822(bus: 0, cs: 20, ldac: 21);   // LDAC on a pin: writes wait for Latch
/// pair.Write(0, 1000); pair.Write(1, 3000); pair.Latch();   // both outputs change together
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it is written, as Microchip's datasheet has it (MCP4802/4812/4822, DS20002249B): one 16-bit word a write, most
/// significant bit first, CS low around it (5.1 and 5.2: SPI mode 0,0 or 1,1, the data taken at SCK's rising edge, up to
/// 20 MHz; a write of fewer than 16 clocks is dropped). Register 5-1 (5-2 and 5-3 for the MCP4812 and MCP4802): bit 15
/// A/B (0 VOUTA, 1 VOUTB), bit 14 not used, bit 13 GA (1 a gain of 1x, 0 of 2x), bit 12 SHDN (1 the output on, 0 off), bits
/// 11 to 0 the step, D11 to D0 (the MCP4812's 10 bits in 11 to 2, the MCP4802's 8 in 11 to 4, the bits below ignored).
/// The output is 2.048 V × step / 4096 × gain on the MCP4822 (/ 1024 on the MCP4812, / 256 on the MCP4802: Equation
/// 4-1): 0 to 2.0475 V in 0.5 mV steps at 1x, 0 to 4.095 V in 1 mV steps at 2x (Table 4-1); never above the chip's supply, VDD (3.6), and within 1 step only
/// from 10 mV to VDD - 40 mV (section 1.0, Output Swing).
/// </para>
/// <para>
/// LDAC (3.5 and 5.2): each write goes into the output's input register, and LDAC low moves both input registers to the
/// outputs together. Tied to GND (<c>ldac</c> -1, the default), it keeps them moving: each output changes as CS rises at
/// the end of its write. Given a pin, <c>new</c> holds it high, so writes wait in the input registers, and
/// <see cref="Latch"/> takes it low for 1 us (the datasheet's least is 100 ns, tLD) and high again: both outputs change at
/// once. Shutdown (4.1.4): <see cref="Shutdown"/> writes SHDN 0, and the output, off, sits on 500 kOhm to GND; the next
/// write of the output turns it on again (in under 10 us). At power-on both outputs are off that way (4.1.3) until each
/// is written (and LDAC is low): <c>new</c> sends nothing.
/// </para>
/// <para>
/// <see cref="Millivolts"/> takes the gain that gives the finer step: 1x while the step fits (up to 2.047 V on the
/// MCP4822), 2x above it, to 4.095 V; the step nearest, a half step up (<see cref="Step"/>); below 0 is 0 V, above the top the highest
/// step. Power the chip from the board's own logic supply: its digital inputs take 0.7 × VDD as high (section 1.0, VIH),
/// which a 3.3 V board does not reach on a chip at 5 V. So 3.3 V on the Pico and the ESP32s (its outputs then reach about
/// 3.26 V; 2x steps above that stay at the top), 5 V on the Uno (4.095 V at 2x).
/// </para>
/// <para>
/// A struct of 4 bytes, no heap: several converters at once, on a chip without a heap too. A write takes 16 clocks of the
/// bus (2 us at 8 MHz) and does not wait, so an interrupt handler can write; <see cref="Latch"/> waits 1 us, so an
/// interrupt handler cannot latch. Nothing allocates; nothing stops the program: a channel outside 0 and 1 writes
/// nothing, a step outside 0 to the highest (4095, 1023 or 255) is the nearest end, and one made with <c>default</c> has
/// no chip select and sends nothing. Its own chip select keeps it off the bus between writes, as other devices on the bus
/// need.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="Mcp4822Core{TDevice}"/> over a model of the chip that reads each frame
/// as Register 5-1 to 5-3 has it, keeps the input and output registers and LDAC as 3.5 and 5.2 have them, and gives each
/// output's volts by Equation 4-1; <see cref="Command"/> and <see cref="Step"/> against the register and the equation for
/// all three chips; and <c>chipsharp check</c> passes it, with no heap, in a program for the Uno and the Pico (on the PC
/// too). Builds, sizes and runs on each chip, in the simulators and on boards, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="SpiDevice"/> (<see cref="Spi.Transfer"/>, <see cref="Pin.Write"/> and
/// <see cref="Timing.DelayMicroseconds"/>): ChipSharp compiles what a program calls of it with the program, and nothing of
/// it into one that does not. <see cref="Command"/> and <see cref="Step"/> run on .NET too; making one reaches
/// ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Mcp4822
{
    private Mcp4822Core<SpiDevice> _core;

    /// <summary>
    /// An MCP4822 (an MCP4812 with <paramref name="bits"/> 10, an MCP4802 with 8) on the SPI <paramref name="bus"/>,
    /// which <see cref="Spi.Open"/> has set up, its chip select on <paramref name="cs"/> (made an output, high) and its
    /// LDAC on <paramref name="ldac"/> (made an output, high: writes wait for <see cref="Latch"/>; -1 for LDAC tied to
    /// GND, each output changing as it is written). Nothing is sent.
    /// </summary>
    public Mcp4822(int bus, int cs, int ldac = -1, int bits = 12) =>
        _core = new Mcp4822Core<SpiDevice>(new SpiDevice(bus, cs, ldac), bits);

    /// <summary>The highest step: 4095 (12 bits), 1023 (an MCP4812) or 255 (an MCP4802).</summary>
    public readonly int Highest => _core.Highest;

    /// <summary>
    /// Sets the output <paramref name="channel"/> (0 VOUTA, 1 VOUTB) to the step <paramref name="value"/> (0 to
    /// <see cref="Highest"/>, any other as the nearest end) of 2.048 V, or of 4.096 V with <paramref name="doubleGain"/>,
    /// and turns it on; nothing for any other channel.
    /// </summary>
    public void Write(int channel, int value, bool doubleGain = false) => _core.Write(channel, value, doubleGain);

    /// <summary>
    /// Sets the output <paramref name="channel"/> (0 or 1) to the step nearest <paramref name="millivolts"/> (0 to 4095;
    /// any other as the nearest end), at a gain of 1x up to about 2.047 V and 2x above, and turns it on; nothing for any other
    /// channel.
    /// </summary>
    public void Millivolts(int channel, int millivolts) => _core.Millivolts(channel, millivolts);

    /// <summary>
    /// Turns the output <paramref name="channel"/> (0 or 1) off: it sits on 500 kOhm to GND until the next
    /// <see cref="Write"/> or <see cref="Millivolts"/> of it; nothing for any other channel.
    /// </summary>
    public void Shutdown(int channel) => _core.Shutdown(channel);

    /// <summary>
    /// With an LDAC pin, moves what was written to both outputs at once: LDAC low for 1 us, then high. Nothing with LDAC
    /// tied to GND (each write has changed its output already).
    /// </summary>
    public void Latch() => _core.Latch();

    /// <summary>
    /// The 16-bit word that writes <paramref name="value"/> (taken as 0 to the highest step of <paramref name="bits"/>
    /// bits: 12, 10 or 8, any other as 12) to the output <paramref name="channel"/> (bit 0: 0 VOUTA, 1 VOUTB), at a gain of
    /// 2x (<paramref name="doubleGain"/>) or 1x, on (<paramref name="active"/>) or shut down: (channel &amp; 1) &lt;&lt; 15
    /// | (1x ? 0x2000 : 0) | (active ? 0x1000 : 0) | value &lt;&lt; (12 - bits), as Register 5-1 to 5-3 have it.
    /// </summary>
    public static int Command(int channel, int value, bool doubleGain, bool active, int bits)
    {
        var shift = Shift(bits);
        var highest = 0xFFF >> shift;
        value = value < 0 ? 0 : value > highest ? highest : value;
        return ((channel & 1) << 15) | (doubleGain ? 0 : 0x2000) | (active ? 0x1000 : 0) | (value << shift);
    }

    /// <summary>
    /// The step nearest <paramref name="millivolts"/> (any below 0 as 0 V, any above the top as the highest step) for a
    /// converter of <paramref name="bits"/> bits (12, 10 or 8, any other as 12), and whether it takes the gain of 2x
    /// (<paramref name="doubleGain"/>): at 1x while the step fits, millivolts × 4096 / 2048 for 12 bits (× 1024, × 256 for
    /// 10 and 8: Equation 4-1 turned round) rounded a half step up; above that at 2x, millivolts × 4096 / 4096.
    /// </summary>
    public static int Step(int millivolts, int bits, out bool doubleGain)
    {
        var shift = Shift(bits);
        var highest = 0xFFF >> shift;
        millivolts = millivolts < 0 ? 0 : millivolts > 4096 ? 4096 : millivolts;
        var n = 12 - shift;

        // 1x: millivolts × 2 to the n / 2048, a half step up; whole numbers only, 4096 × 4096 is far inside an int
        var step = ((millivolts << n) + 1024) >> 11;
        doubleGain = step > highest;
        if (doubleGain)
        {
            step = ((millivolts << n) + 2048) >> 12;
            step = step > highest ? highest : step;
        }

        return step;
    }

    /// <summary>The bits below the step in the word: 0 for 12 bits (and any other), 2 for 10, 4 for 8.</summary>
    internal static int Shift(int bits) => bits == 10 ? 2 : bits == 8 ? 4 : 0;
}

/// <summary>
/// The logic of <see cref="Mcp4822"/> over any <see cref="ISpiDevice"/>: the words, the gain and LDAC (the device's own
/// pin). <see cref="Mcp4822"/> runs it over a <see cref="SpiDevice"/>; a test on .NET runs it over a fake chip. Its members
/// do what <see cref="Mcp4822"/>'s say.
/// </summary>
/// <remarks>
/// A struct of the device and the converter's bits; ChipSharp compiles it for each device type as a template, with no heap
/// and no boxing (<c>where TDevice : struct</c>).
/// </remarks>
public struct Mcp4822Core<TDevice> where TDevice : struct, ISpiDevice
{
    private TDevice _device;
    private readonly byte _shift;                  // the bits below the step: 0 (12 bits; default too), 2 or 4

    /// <summary>
    /// The logic over <paramref name="device"/>, for a converter of <paramref name="bits"/> bits (12, 10 or 8, any other as
    /// 12): sets the device's own pin, LDAC, high (writes wait for <see cref="Latch"/>; nothing when it has none) and sends
    /// nothing.
    /// </summary>
    public Mcp4822Core(TDevice device, int bits)
    {
        _device = device;
        _shift = (byte)Mcp4822.Shift(bits);
        _device.Enable(true);
    }

    /// <inheritdoc cref="Mcp4822.Highest"/>
    public readonly int Highest => 0xFFF >> _shift;

    /// <inheritdoc cref="Mcp4822.Write"/>
    public void Write(int channel, int value, bool doubleGain = false)
    {
        if ((uint)channel <= 1)
        {
            Send(Mcp4822.Command(channel, value, doubleGain, true, 12 - _shift));
        }
    }

    /// <inheritdoc cref="Mcp4822.Millivolts"/>
    public void Millivolts(int channel, int millivolts)
    {
        var step = Mcp4822.Step(millivolts, 12 - _shift, out var doubleGain);
        Write(channel, step, doubleGain);
    }

    /// <inheritdoc cref="Mcp4822.Shutdown"/>
    public void Shutdown(int channel)
    {
        if ((uint)channel <= 1)
        {
            Send(Mcp4822.Command(channel, 0, false, false, 12 - _shift));
        }
    }

    /// <inheritdoc cref="Mcp4822.Latch"/>
    public void Latch()
    {
        _device.Enable(false);
        _device.Wait(1);
        _device.Enable(true);
    }

    /// <summary>One write: the word's two bytes, high byte first, CS low around them.</summary>
    private void Send(int word)
    {
        Span<byte> frame = stackalloc byte[2];
        frame[0] = (byte)(word >> 8);
        frame[1] = (byte)word;
        _device.Transfer(frame);
    }
}

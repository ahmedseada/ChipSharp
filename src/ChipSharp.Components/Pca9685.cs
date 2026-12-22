using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A PCA9685 on an I2C bus: sixteen PWM outputs (LED0 to LED15) of 12 bits at one frequency, 24 to 1526 Hz, at 0x40
/// (0x40 to 0x7F as its A0 to A5 pins choose); the chip of the 16-channel servo boards. Make one,
/// <see cref="I2c.Open"/> the bus, then <see cref="Open"/> it at a frequency:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var servos = new Pca9685(bus: 0);           // A0 to A5 to GND
/// servos.Open(50);                            // 50 Hz, for servos
/// servos.Pulse(0, 1500);                      // channel 0: a 1.5 ms pulse, a servo's middle
/// servos.Duty(15, 1024);                      // channel 15: high a quarter of the time (of 4096)
/// servos.Off(0);                              // channel 0 low: the servo lets go
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it drives it, as NXP's datasheet (PCA9685, rev. 4, sections 7.3 and 7.3.1.1) has it: MODE1 (0x00: RESTART bit
/// 7, AI bit 5, the pointer going up after each byte, SLEEP bit 4, ALLCALL bit 0) and MODE2 (0x01: OUTDRV bit 2,
/// totem-pole outputs); each channel's four registers from 0x06 + 4 × channel, ON_L, ON_H, OFF_L, OFF_H: the counts
/// (of 4096 a period) at which the output goes high and low, bit 4 of ON_H for "always on" and of OFF_H for "always
/// off", which wins; PRE_SCALE (0xFE), the frequency's divider, which it takes only while it sleeps. A period is 4096
/// ticks of its 25 MHz oscillator divided by PRE_SCALE + 1, PRE_SCALE = round(25 MHz / (4096 × frequency)) - 1
/// (equation 1), from 3 (1526 Hz) to 255 (24 Hz): 121 for 50 Hz (a period of 19.99 ms), when a tick is 4.88 us
/// (<see cref="Prescale"/>, <see cref="Ticks"/>). <see cref="Open"/> puts it to sleep with AI on and ALLCALL off
/// (MODE1 0x30), sets MODE2 0x04 and PRE_SCALE, wakes it (MODE1 0x20), waits the 500 us its oscillator takes, and
/// restarts the outputs (MODE1 0xA0). A channel takes its four registers in one transfer, ON 0 and OFF the counts.
/// </para>
/// <para>
/// Its oscillator is 25 MHz give or take some percent (boards measure 23 to 27 MHz): for a servo's exact pulse, give
/// <see cref="Open"/> the one measured (a 1500 us pulse measured as 1550 us: 25_000_000 × 1550 / 1500). OE low (the
/// boards pull it down) turns the outputs on. Its outputs keep what they had when the program starts again: a board
/// reset leaves the PCA9685 running. The bus: up to 1 MHz. 0x40 is the INA219's address too; and it also answers
/// 0x70 (All Call) until <see cref="Open"/> turns that off, which an HT16K33 display uses too.
/// </para>
/// <para>
/// A struct of 6 bytes, no heap: several boards at once, on a chip without a heap too. It keeps the PRE_SCALE and the
/// oscillator <see cref="Open"/> set, for <see cref="Pulse"/>: keep it in one place (a local, or a static field that is
/// not readonly). <see cref="Open"/> waits 500 us, so an interrupt handler cannot call it; the others do not wait.
/// Nothing allocates and nothing stops the program: a transfer says false when nothing answers or the channel is not
/// 0 to 15, counts are kept within 0 to 4096, and a board made with <c>default</c> (no address) answers nothing.
/// </para>
/// <para>
/// How it is proven, for now: on .NET, <see cref="Prescale"/>, <see cref="Ticks"/> and <see cref="Counts"/> (121 for 50
/// Hz, 5 for 1000 Hz, 3 and 255 at the ends, equation 1 for every frequency; 307 ticks for 1500 us; the always-on and
/// always-off bits) against the datasheet; and <c>chipsharp check</c> passes it, with no heap, in a program for the Uno
/// (on the PC too). Builds, sizes and runs on each chip, in the simulators and on boards, come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="Timing.DelayMicroseconds"/>: ChipSharp compiles what a program
/// calls of it with the program. <see cref="Prescale"/>, <see cref="Ticks"/> and <see cref="Counts"/> run on .NET too;
/// the rest reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Pca9685
{
    /// <summary>The PCA9685's oscillator as its datasheet gives it, 25 MHz.</summary>
    public const int Oscillator = 25_000_000;

    private const int Mode1 = 0x00;
    private const int Mode2 = 0x01;
    private const int Channel0 = 0x06;         // LED0_ON_L; each channel 4 registers further on
    private const int PreScale = 0xFE;

    private const int Restart = 0x80;          // MODE1: the outputs start again where they were
    private const int AutoIncrement = 0x20;    // MODE1: the pointer goes up after each byte
    private const int Sleep = 0x10;            // MODE1: the oscillator off
    private const int TotemPole = 0x04;        // MODE2: OUTDRV
    private const int Always = 0x10;           // in ON_H: always on; in OFF_H: always off

    private const int Full = 4096;             // the counts of a period

    private const int FirstAddress = 0x40;     // A5 to A0 low (datasheet section 7.1)

    private readonly byte _bus;
    private readonly byte _address;            // 0 (made with default): no board
    private byte _prescale;                    // as Open set it
    private ushort _kilohertz;                 // the oscillator, in kHz

    /// <summary>
    /// A PCA9685 at <paramref name="address"/> (0x40 to 0x7F) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// has set up. It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Pca9685(int bus, int address = 0x40)
    {
        _bus = (byte)bus;
        _address = (uint)address < 128 ? (byte)address : (byte)0;
        _prescale = 0x1E;                      // the power-on PRE_SCALE: 200 Hz
        _kilohertz = Oscillator / 1000;
    }

    /// <summary>
    /// The PCA9685 on <paramref name="bus"/> whose address pins <paramref name="pins"/> names as high, the others low:
    /// <c>new Pca9685(bus: 0, AddressPins.A0)</c> for A0 high (NXP's datasheet, rev. 4, section 7.1: 1 A5 A4 A3 A2 A1 A0;
    /// the pads A0 to A5 of a servo board). It only keeps them: <see cref="Open"/> sets the chip up.
    /// </summary>
    public Pca9685(int bus, AddressPins pins)
        : this(bus, FirstAddress | ((int)pins & 63))
    {
    }

    /// <summary>
    /// Sets the chip up at <paramref name="frequency"/> hertz (24 to 1526; 50 for servos), for an oscillator of
    /// <paramref name="oscillator"/> hertz (25 MHz unless measured): totem-pole outputs, the pointer going up after
    /// each byte, no All Call, the PRE_SCALE for the frequency; it waits 500 us for the oscillator. True when the chip
    /// took it all; false when nothing answers.
    /// </summary>
    public bool Open(int frequency = 50, int oscillator = Oscillator)
    {
        _kilohertz = (ushort)(oscillator / 1000);
        _prescale = (byte)Prescale(frequency, oscillator);
        if (!Write(Mode1, Sleep | AutoIncrement) || !Write(Mode2, TotemPole) || !Write(PreScale, _prescale)
            || !Write(Mode1, AutoIncrement))
        {
            return false;
        }

        Timing.DelayMicroseconds(500);
        return Write(Mode1, Restart | AutoIncrement);
    }

    /// <summary>
    /// Drives <paramref name="channel"/> (0 to 15) high <paramref name="counts"/> of each period's 4096: 0 always low,
    /// 4096 (or more) always high. True when the chip took it; false for a channel outside 0 to 15 or when nothing
    /// answers.
    /// </summary>
    public readonly bool Duty(int channel, int counts)
    {
        if ((uint)channel > 15 || _address == 0)
        {
            return false;
        }

        Span<byte> registers = stackalloc byte[5];
        registers[0] = (byte)(Channel0 + 4 * channel);
        Counts(counts, registers[1..]);
        return I2c.Write(_bus, _address, registers);
    }

    /// <summary>
    /// Drives <paramref name="channel"/> (0 to 15) high <paramref name="microseconds"/> at the start of each period (a
    /// servo's 1000 to 2000 us at 50 Hz), to the nearest tick (4.88 us at 50 Hz). True when the chip took it.
    /// </summary>
    public readonly bool Pulse(int channel, int microseconds) =>
        Duty(channel, Ticks(microseconds, _prescale, _kilohertz * 1000));

    /// <summary>Drives <paramref name="channel"/> (0 to 15) always low. True when the chip took it.</summary>
    public readonly bool Off(int channel) => Duty(channel, 0);

    /// <summary>
    /// The PRE_SCALE for <paramref name="frequency"/> hertz with an oscillator of <paramref name="oscillatorHz"/>:
    /// round(oscillator / (4096 × frequency)) - 1, kept within 3 (1526 Hz at 25 MHz) to 255 (24 Hz): 121 for 50 Hz, 5
    /// for 1000 Hz.
    /// </summary>
    public static int Prescale(int frequency, int oscillatorHz = Oscillator)
    {
        if (frequency < 1)
        {
            return 255;
        }

        var period = 4096 * frequency;
        var prescale = (oscillatorHz + period / 2) / period - 1;
        return prescale < 3 ? 3 : prescale > 255 ? 255 : prescale;
    }

    /// <summary>
    /// The ticks of <paramref name="microseconds"/> at <paramref name="prescale"/> with an oscillator of
    /// <paramref name="oscillatorHz"/>, to the nearest: microseconds × oscillator / (1000000 × (prescale + 1)), kept
    /// within 0 to 4096; 307 for 1500 us at 121 and 25 MHz.
    /// </summary>
    public static int Ticks(int microseconds, int prescale, int oscillatorHz)
    {
        // no period is longer than 42 ms (24 Hz): a longer pulse is always on. In kHz, so that the product stays
        // within 32 bits (64-bit arithmetic is costly on the small chips)
        if (microseconds <= 0)
        {
            return 0;
        }

        if (microseconds > 50_000)
        {
            return Full;
        }

        var divisor = (prescale + 1) * 1000;
        var ticks = (microseconds * (oscillatorHz / 1000) + divisor / 2) / divisor;
        return ticks > Full ? Full : ticks;
    }

    /// <summary>
    /// A channel's four registers (ON_L, ON_H, OFF_L, OFF_H) for <paramref name="counts"/> of 4096, into
    /// <paramref name="registers"/>[0] to [3]: on at 0 and off at the counts; 0 or less always off (OFF_H bit 4),
    /// 4096 or more always on (ON_H bit 4).
    /// </summary>
    public static void Counts(int counts, Span<byte> registers)
    {
        registers[0] = 0;
        registers[1] = 0;
        registers[2] = 0;
        registers[3] = 0;
        if (counts <= 0)
        {
            registers[3] = Always;
        }
        else if (counts >= Full)
        {
            registers[1] = Always;
        }
        else
        {
            registers[2] = (byte)counts;
            registers[3] = (byte)(counts >> 8);
        }
    }

    /// <summary>Writes <paramref name="value"/> to the register <paramref name="register"/>; false when nothing answers.</summary>
    private readonly bool Write(int register, int value)
    {
        if (_address == 0)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[2];
        bytes[0] = (byte)register;
        bytes[1] = (byte)value;
        return I2c.Write(_bus, _address, bytes);
    }
}

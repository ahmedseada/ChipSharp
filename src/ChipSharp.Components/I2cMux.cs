using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// The I2C multiplexers <see cref="I2cMux"/> drives, by their control register: the switches take a bit for each bus,
/// several at once; the multiplexers take a bus's number and an enable bit, one bus at a time.
/// </summary>
public enum I2cMuxChip : byte
{
    /// <summary>
    /// TI's TCA9548A and NXP's PCA9548A: a switch of 8 buses, any set at once, with RESET; at 0x70 to 0x77 (SCPS207H
    /// 7.5.4; PCA9548A rev. 5.1, 6.2). The default.
    /// </summary>
    Tca9548a,

    /// <summary>NXP's PCA9546A: a switch of 4 buses, any set at once, with RESET; at 0x70 to 0x77 (rev. 6, 6.2).</summary>
    Pca9546a,

    /// <summary>
    /// NXP's PCA9545A: a switch of 4 buses, any set at once, with RESET and an interrupt input for each bus; at 0x70 to
    /// 0x73, as it has only A1 and A0 (rev. 10, 6.1 and 6.2).
    /// </summary>
    Pca9545a,

    /// <summary>
    /// NXP's PCA9544A: a multiplexer of 4 buses, one at a time, with an interrupt input for each bus and no RESET; at 0x70
    /// to 0x77 (rev. 5, 6.2 and 6.3).
    /// </summary>
    Pca9544a,

    /// <summary>
    /// NXP's PCA9542A: a multiplexer of 2 buses, one at a time, with an interrupt input for each and no RESET; at 0x70 to
    /// 0x77 (rev. 5.1, 6.2 and 6.3).
    /// </summary>
    Pca9542a,

    /// <summary>
    /// NXP's PCA9547: a multiplexer of 8 buses, one at a time, with RESET; at 0x70 to 0x77. It starts with bus 0
    /// connected, after power-up and after a reset (rev. 4, 6.2 to 6.4).
    /// </summary>
    Pca9547,
}

/// <summary>
/// An I2C multiplexer: one I2C bus of the board fanned out to 2, 4 or 8 downstream buses, connected and disconnected by
/// the program, so that chips with the same address (two BME280s at 0x76, eight identical sensors) each sit on a bus of
/// their own. One driver for the family: TI's TCA9548A and NXP's PCA9548A (8 buses), PCA9546A and PCA9545A (4), and the
/// one-at-a-time PCA9544A (4), PCA9542A (2) and PCA9547 (8), chosen with <see cref="I2cMuxChip"/>:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
/// var mux = new I2cMux(bus: 0);                    // a TCA9548A, A0 to A2 to GND
/// var inside = new Bme280(bus: 0);                 // both at Bme280Address.SdoLow, on the same ChipSharp bus 0
/// var outside = new Bme280(bus: 0);
/// mux.Select(0); inside.Open();                    // the one on the mux's SD0/SC0
/// mux.Select(1); outside.Open();                   // the one on SD1/SC1
/// mux.Select(0); inside.Read();
/// mux.Select(1); outside.Read();
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// How it works, as the datasheets have it: the chip is one register, written as the one byte after its address, with
/// no register number (the last byte of a write is kept), and read back the same way (TCA9548A, SCPS207H, 7.5.3 and
/// 7.5.4; NXP's, 6.2). A bus selected is connected once the write's STOP is on the bus, so the lines are high when it
/// connects (7.5.4): <see cref="I2c.Write"/> ends with that STOP. Then the board's SDA and SCL are wired straight through
/// to that bus, and every I2C driver works on it as it is, on the same ChipSharp bus number, as if its chip were on the
/// board's own bus: <see cref="Bme280"/>, <see cref="Ssd1306"/>, <see cref="Lcd"/>, anything over
/// <see cref="I2c"/>. Only the chips on the buses connected see the transfers; the others keep what they had, and answer
/// again when their bus is selected again.
/// </para>
/// <para>
/// The switches (TCA9548A, PCA9548A, PCA9546A, PCA9545A) take a bit for each bus, bit n for bus n, and any set at once
/// (<see cref="Connect(int)"/>): chips with different addresses on several buses then answer together, and the board's lines
/// carry all their pull-ups and capacitance (keep under the bus's 400 pF). The multiplexers (PCA9544A, PCA9542A,
/// PCA9547) take the bus's number and an enable bit: 0x04 + n on the PCA9544A and PCA9542A, 0x08 + n on the PCA9547
/// (each one's Table 4); one bus at a time, so <see cref="Connect(int)"/> refuses two. <see cref="Disconnect"/> writes 0 on
/// every chip: no bus, as at power-up (the PCA9547 starts with bus 0 instead).
/// </para>
/// <para>
/// The address: 1110 A2 A1 A0, 0x70 to 0x77 as the A pins are tied (TCA9548A Table 7-1; NXP's Figure 5), and 0x70 to
/// 0x73 on the PCA9545A, which has no A2. Any other makes one that answers nothing. No downstream chip may have the
/// mux's address: on a bus that is connected it would answer the mux's own bytes too. RESET (not on the PCA9544A and the
/// PCA9542A) is active low: <see cref="Reset"/> holds it low for 1 us (at least 6 ns on the TCA9548A, 4 ns on NXP's;
/// the reset done within 500 ns, TCA9548A 5.7 and 5.8) and releases it: every bus is off and the chip's I2C state is
/// cleared, the way out when a downstream chip holds SDA low. The pin is made an output, high, when the mux is made;
/// without one, tie RESET to VCC through a resistor (many breakouts have one). The interrupt inputs of the PCA9544A,
/// PCA9545A and PCA9542A: <see cref="Interrupts()"/> gives which are low (bit n for bus n), whatever bus is connected.
/// </para>
/// <para>
/// 3.3 V and 5 V: the chips run from 1.65 V (TCA9548A) or 2.3 V (NXP's) to 5.5 V, and their pins take 5 V. Each bus has
/// pull-ups of its own, to its own chips' voltage, and the chip's supply sets the highest voltage its switches pass
/// (Vpass, below VCC), so with the chip at 3.3 V a 3.3 V board and 5 V sensors can share it (TCA9548A 8.2.1; NXP's
/// 6.5). 400 kHz at most.
/// </para>
/// <para>
/// A readonly struct of a few bytes, no heap: copies are the same mux. Every transfer says whether the chip answered, as
/// I2C transfers do; nothing allocates and nothing stops the program: a bus the chip does not have says false and sends
/// nothing; one made with <c>default</c> or a wrong address answers nothing. <see cref="Reset"/> waits 1 us.
/// </para>
/// <para>
/// How it is proven, so far: the logic is <see cref="I2cMuxCore{TDevice}"/>, and PC unit tests drive it against a model
/// of each chip (a fake <see cref="II2cDevice"/> that keeps the register as each datasheet's Table 4 has it): every
/// bus's byte on every chip, several at once on the switches, one at a time on the multiplexers, the byte read back
/// with its X and interrupt bits masked, the interrupt bits, RESET, the addresses, a chip that does not answer; and
/// <c>chipsharp check</c> passes a program with two BME280s behind it for the Uno, with no heap. Builds for each chip,
/// their sizes, and runs in the simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2cDevice"/> (<see cref="I2c.Write"/>, <see cref="I2c.Read"/>, <see cref="Pin.Write"/>):
/// ChipSharp compiles what a program calls of it with the program. On .NET itself a transfer reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there; <see cref="Command"/>, <see cref="Buses"/> and
/// <see cref="Interrupts(I2cMuxChip, int)"/> run.
/// </para>
/// </remarks>
public readonly struct I2cMux
{
    private const int FirstAddress = 0x70;     // A2, A1 and A0 low (1110 A2 A1 A0)

    private readonly I2cMuxCore<I2cDevice> _core;
    private readonly byte _address;            // 0x70 to 0x77; 0: none

    /// <summary>
    /// The <paramref name="chip"/> at <paramref name="address"/> (0x70 to 0x77; 0x70 to 0x73 for a PCA9545A) on the I2C
    /// <paramref name="bus"/>, which <see cref="I2c.Open"/> has set up, with its RESET on
    /// <paramref name="reset"/> (made an output, high; -1 when it is tied high, and for the chips without one). It writes
    /// nothing to the chip.
    /// </summary>
    public I2cMux(int bus, int address = 0x70, I2cMuxChip chip = I2cMuxChip.Tca9548a, int reset = -1)
    {
        _address = Fits(chip, address) ? (byte)address : (byte)0;
        var pin = _address != 0 && HasReset(chip) && (uint)reset < 255 ? reset : -1;
        _core = new I2cMuxCore<I2cDevice>(new I2cDevice(bus, _address, pin), chip, pin >= 0);
    }

    /// <summary>
    /// The <paramref name="chip"/> on the I2C <paramref name="bus"/> whose address pins <paramref name="pins"/> names as
    /// high, the others low (TI's TCA9548A datasheet, section 8.5.1, and NXP's PCA9548A and PCA9545A: 1110 A2 A1 A0; the
    /// PCA9545A has A0 and A1 only), with its RESET on <paramref name="reset"/>, as
    /// <see cref="I2cMux(int, int, I2cMuxChip, int)"/> makes it: <c>new I2cMux(bus: 0, AddressPins.A0)</c>.
    /// </summary>
    public I2cMux(int bus, AddressPins pins, I2cMuxChip chip = I2cMuxChip.Tca9548a, int reset = -1)
        : this(bus, FirstAddress | ((int)pins & 7), chip, reset)
    {
    }

    /// <summary>The chip's address, 0x70 to 0x77; 0 for one made with an address the chip cannot have (or with default).</summary>
    public int Address => _address;

    /// <summary>The chip, as made.</summary>
    public I2cMuxChip Chip => _core.Chip;

    /// <summary>The downstream buses: 8, 4 or 2.</summary>
    public int Channels => _core.Channels;

    /// <summary>
    /// Connects bus <paramref name="channel"/> (0 to <see cref="Channels"/> - 1) alone, the others off: true when the chip
    /// took it. False for a bus it does not have (nothing sent) or when the chip does not answer.
    /// </summary>
    public bool Select(int channel) => _core.Select(channel);

    /// <summary>
    /// Connects the buses whose bits are set in <paramref name="mask"/> (bit n for bus n), the others off; 0 connects none.
    /// A multiplexer (PCA9544A, PCA9542A, PCA9547) takes one bus at most. True when the chip took it; false for a set the
    /// chip cannot connect (nothing sent) or when it does not answer.
    /// </summary>
    public bool Connect(int mask) => _core.Connect(mask);

    /// <summary>
    /// Connects the buses named in <paramref name="channels"/>, the others off, as <see cref="Connect(int)"/> does:
    /// <c>mux.Connect(I2cMuxChannels.Channel0 | I2cMuxChannels.Channel3)</c>.
    /// </summary>
    public bool Connect(I2cMuxChannels channels) => _core.Connect((int)channels);

    /// <summary>Disconnects every bus (writes 0). True when the chip took it.</summary>
    public bool Disconnect() => _core.Disconnect();

    /// <summary>The buses connected, read back from the chip: bit n for bus n; -1 when it does not answer.</summary>
    public int Connected() => _core.Connected();

    /// <summary>
    /// The interrupt inputs that are low on a PCA9544A, PCA9545A or PCA9542A, read from the chip: bit n for bus n (a
    /// device there asks for attention, whether its bus is connected or not); -1 when it does not answer. 0, with no
    /// transfer, on the chips without interrupt inputs.
    /// </summary>
    public int Interrupts() => _core.Interrupts();

    /// <summary>
    /// Holds RESET low for 1 us and releases it: every bus off (bus 0 on on a PCA9547), the chip's I2C state cleared.
    /// False when no RESET pin was given, and on the PCA9544A and the PCA9542A, which have none.
    /// </summary>
    public bool Reset() => _core.Reset();

    /// <summary>
    /// The control byte that connects the buses in <paramref name="mask"/> on <paramref name="chip"/>: the mask itself on
    /// the switches; on the multiplexers 0 for none, else the enable bit (0x04, 0x08 on the PCA9547) and the bus's number.
    /// -1 for a set the chip cannot connect: a bus it does not have, or two on a multiplexer.
    /// </summary>
    public static int Command(I2cMuxChip chip, int mask)
    {
        var channels = ChannelsOf(chip);
        if (channels == 0 || (uint)mask >= 1u << channels)
        {
            return -1;
        }

        var enable = EnableBit(chip);
        if (enable == 0 || mask == 0)
        {
            return mask;
        }

        if ((mask & (mask - 1)) != 0)
        {
            return -1;
        }

        var channel = 0;
        while (mask >> channel != 1)
        {
            channel++;
        }

        return enable | channel;
    }

    /// <summary>
    /// The buses connected (bit n for bus n) that the control byte <paramref name="control"/> read from
    /// <paramref name="chip"/> says: its channel bits on the switches; on the multiplexers the bus its number gives when
    /// the enable bit is set (none on a PCA9542A whose B1 is set, Table 4). The bits marked X and the interrupt bits are left out.
    /// </summary>
    public static int Buses(I2cMuxChip chip, int control)
    {
        var channels = ChannelsOf(chip);
        var enable = EnableBit(chip);
        if (channels == 0)
        {
            return 0;
        }

        if (enable == 0)
        {
            return control & ((1 << channels) - 1);
        }

        if ((control & enable) == 0)
        {
            return 0;
        }

        var channel = control & (enable - 1);
        return channel < channels ? 1 << channel : 0;
    }

    /// <summary>
    /// The interrupt bits of the control byte <paramref name="control"/> read from <paramref name="chip"/>, bit n for bus
    /// n: bits 7 to 4 on the PCA9544A and the PCA9545A, 5 and 4 on the PCA9542A (each one's Table 5); 0 on the others.
    /// </summary>
    public static int Interrupts(I2cMuxChip chip, int control) => chip switch
    {
        I2cMuxChip.Pca9544a or I2cMuxChip.Pca9545a => (control >> 4) & 0x0F,
        I2cMuxChip.Pca9542a => (control >> 4) & 0x03,
        _ => 0,
    };

    /// <summary>The downstream buses of <paramref name="chip"/>; 0 for a value that is no chip.</summary>
    internal static int ChannelsOf(I2cMuxChip chip) => chip switch
    {
        I2cMuxChip.Tca9548a or I2cMuxChip.Pca9547 => 8,
        I2cMuxChip.Pca9546a or I2cMuxChip.Pca9545a or I2cMuxChip.Pca9544a => 4,
        I2cMuxChip.Pca9542a => 2,
        _ => 0,
    };

    /// <summary>Whether <paramref name="chip"/> has a RESET pin: all but the PCA9544A and the PCA9542A (their 5.2).</summary>
    internal static bool HasReset(I2cMuxChip chip) =>
        chip is I2cMuxChip.Tca9548a or I2cMuxChip.Pca9546a or I2cMuxChip.Pca9545a or I2cMuxChip.Pca9547;

    /// <summary>Whether <paramref name="chip"/> has interrupt inputs: the PCA9544A, the PCA9545A and the PCA9542A.</summary>
    internal static bool HasInterrupts(I2cMuxChip chip) =>
        chip is I2cMuxChip.Pca9544a or I2cMuxChip.Pca9545a or I2cMuxChip.Pca9542a;

    /// <summary>The enable bit of a multiplexer's control byte (0x04; 0x08 on the PCA9547); 0 for the switches.</summary>
    private static int EnableBit(I2cMuxChip chip) => chip switch
    {
        I2cMuxChip.Pca9544a or I2cMuxChip.Pca9542a => 0x04,
        I2cMuxChip.Pca9547 => 0x08,
        _ => 0,
    };

    /// <summary>Whether <paramref name="address"/> is one <paramref name="chip"/>'s A pins can give.</summary>
    private static bool Fits(I2cMuxChip chip, int address) =>
        ChannelsOf(chip) != 0 && address >= 0x70 && address <= (chip == I2cMuxChip.Pca9545a ? 0x73 : 0x77);
}

/// <summary>
/// The logic of <see cref="I2cMux"/> over the chip as an <see cref="II2cDevice"/>: the board's I2C bus
/// (<see cref="I2cDevice"/>) in a program, a model of the chip in a test. Its members are <see cref="I2cMux"/>'s.
/// </summary>
/// <typeparam name="TDevice">The chip: <see cref="I2cDevice"/> on a board, a fake in tests.</typeparam>
public readonly struct I2cMuxCore<TDevice> where TDevice : struct, II2cDevice
{
    private readonly TDevice _device;
    private readonly I2cMuxChip _chip;
    private readonly bool _reset;              // a RESET pin is wired, and the chip has one

    /// <summary>
    /// The <paramref name="chip"/> reached through <paramref name="device"/>, whose own pin is its RESET when
    /// <paramref name="reset"/> says one is wired (ignored for the chips without one).
    /// </summary>
    public I2cMuxCore(TDevice device, I2cMuxChip chip, bool reset = false)
    {
        _device = device;
        _chip = chip;
        _reset = reset && I2cMux.HasReset(chip);
    }

    /// <summary>The chip.</summary>
    public I2cMuxChip Chip => _chip;

    /// <summary>The downstream buses: 8, 4 or 2; 0 for a value that is no chip.</summary>
    public int Channels => I2cMux.ChannelsOf(_chip);

    /// <summary>Connects bus <paramref name="channel"/> alone; false for a bus it does not have, or no answer.</summary>
    public bool Select(int channel) => (uint)channel < (uint)Channels && Connect(1 << channel);

    /// <summary>Connects the buses in <paramref name="mask"/>, in one byte with no register number; false for a set the chip cannot connect, or no answer.</summary>
    public bool Connect(int mask)
    {
        var command = I2cMux.Command(_chip, mask);
        if (command < 0)
        {
            return false;
        }

        Span<byte> control = stackalloc byte[1];
        control[0] = (byte)command;
        return _device.Write(control);
    }

    /// <summary>Disconnects every bus (0); false when the chip does not answer.</summary>
    public bool Disconnect() => Connect(0);

    /// <summary>The buses connected, read back in one byte; -1 when the chip does not answer.</summary>
    public int Connected()
    {
        var control = ReadControl();
        return control < 0 ? -1 : I2cMux.Buses(_chip, control);
    }

    /// <summary>The interrupt inputs that are low; -1 when the chip does not answer; 0, with no transfer, on a chip without them.</summary>
    public int Interrupts()
    {
        if (!I2cMux.HasInterrupts(_chip))
        {
            return 0;
        }

        var control = ReadControl();
        return control < 0 ? -1 : I2cMux.Interrupts(_chip, control);
    }

    /// <summary>RESET low for 1 us, then high; false with no RESET.</summary>
    public bool Reset()
    {
        if (!_reset)
        {
            return false;
        }

        _device.Enable(false);
        _device.Wait(1);                        // at least tW(L) (6 ns) and trst (500 ns)
        _device.Enable(true);                   // a START may follow at once: tREC(STA) is 0
        return true;
    }

    /// <summary>The control register, one byte read with no register number; -1 when the chip does not answer.</summary>
    private int ReadControl()
    {
        Span<byte> control = stackalloc byte[1];
        return _device.Read(control) ? control[0] : -1;
    }
}

/// <summary>
/// The downstream buses of an <see cref="I2cMux"/> by name, combined with |: bus n is bit n, as the chip's control
/// register has them (<see cref="I2cMux.Connect(I2cMuxChannels)"/>). A 4-bus chip has Channel0 to Channel3, a 2-bus one
/// Channel0 and Channel1.
/// </summary>
[Flags]
public enum I2cMuxChannels
{
    /// <summary>No bus: every one disconnected.</summary>
    None = 0,

    /// <summary>Bus 0 (SD0, SC0).</summary>
    Channel0 = 1,

    /// <summary>Bus 1 (SD1, SC1).</summary>
    Channel1 = 2,

    /// <summary>Bus 2 (SD2, SC2).</summary>
    Channel2 = 4,

    /// <summary>Bus 3 (SD3, SC3).</summary>
    Channel3 = 8,

    /// <summary>Bus 4 (SD4, SC4).</summary>
    Channel4 = 16,

    /// <summary>Bus 5 (SD5, SC5).</summary>
    Channel5 = 32,

    /// <summary>Bus 6 (SD6, SC6).</summary>
    Channel6 = 64,

    /// <summary>Bus 7 (SD7, SC7).</summary>
    Channel7 = 128,
}

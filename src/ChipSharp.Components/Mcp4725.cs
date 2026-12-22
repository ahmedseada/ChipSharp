using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Microchip MCP4725 12-bit digital-to-analog converter on an I2C bus: one output from 0 V to its supply in 4096
/// steps, with an EEPROM that keeps a value for power-on (half
/// the supply from the factory). At 0x60 (the MCP4725A0, A0 low: SparkFun's and most modules)
/// or 0x61; the MCP4725A1 (Adafruit's) at 0x62 or 0x63, A2 at 0x64 or 0x65, A3 at 0x66 or 0x67. Make one,
/// <see cref="Open"/> it, then <see cref="Write"/> a step or <see cref="Millivolts"/>:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var dac = new Mcp4725(bus: 0);                  // or new Mcp4725(bus: 0, AddressPins.None, Mcp4725Chip.Mcp4725A1)
/// dac.Open();
/// dac.Write(2048);                                // half the supply: 1.65 V on 3.3 V
/// dac.Millivolts(1000, supplyMillivolts: 3300);   // 1.000 V
/// dac.Store(0);                                   // 0 V from the next power-on, and now
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it takes, as Microchip's datasheet ("MCP4725, 12-Bit Digital-to-Analog Converter with EEPROM Memory in
/// SOT-23-6", DS22039D) has it, section 6 ("Serial Communications"): the address 1100 A2 A1 A0, A2 and A1 set when the
/// chip is made (its A0 to A3 order codes) and A0 its pin; the fast-mode write, two bytes: 0 0 PD1 PD0 and
/// the step's bits 11 to 8, then its bits 7 to 0 ("Fast Mode"); the write of the DAC register and the EEPROM, three bytes:
/// 011 0 0 PD1 PD0 0, the step's bits 11 to 4, its bits 3 to 0 in the upper half ("Write DAC Register and EEPROM"); and
/// the read, five bytes: the status (RDY/BSY, bit 7: the EEPROM's write has finished; POR, bit 6; PD1 PD0, bits 2:1),
/// the DAC register's step (bits 11 to 4, then 3 to 0 in the upper half), and the EEPROM's (PD1 PD0 and bits 11 to 8,
/// then 7 to 0) ("Read Command"). PD 00 is the output on; 01, 10 and 11 turn it off with 1 kΩ, 100 kΩ or 500 kΩ to GND
/// (the power-down bits).
/// </para>
/// <para>
/// The output is the supply × step / 4096 (the datasheet's output voltage equation): 0 to 4095/4096 of VDD, so a 3.3 V
/// board's steps are 0.8 mV.
/// <see cref="Millivolts"/> works the step out from the supply the program gives, rounded, at most 4095.
/// <see cref="Write"/> does not wait (one transfer of 2 bytes, 0.1 ms at 400 kHz), so an interrupt handler can call it;
/// <see cref="Store"/> waits for the EEPROM (25 ms, 50 ms at most), polling RDY/BSY.
/// </para>
/// <para>
/// A struct of 3 bytes and no heap: up to eight on a bus. Nothing allocates and nothing stops the program: before
/// <see cref="Open"/> (or after one that said false) the writes say false and the reads -1. The output's step is not kept
/// in the struct (<see cref="Read"/> asks the chip).
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.Read"/>. <see cref="Step"/> runs on .NET too.
/// </para>
/// </remarks>
public struct Mcp4725
{
    /// <summary>The address of an MCP4725A0 with its A0 pin low (SparkFun's module and most others); 0x61 with A0 high.</summary>
    public const int Address = 0x60;

    private const int WriteWithEeprom = 0x60;  // the write of the DAC register and the EEPROM (C2 C1 C0 011)
    private const int Ready = 0x80;            // the status's RDY/BSY

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;

    /// <summary>
    /// The MCP4725 at <paramref name="address"/> (0x60 to 0x67) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Mcp4725(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The MCP4725 (of the order code <paramref name="chip"/>, the MCP4725A0 unless said) on <paramref name="bus"/> whose
    /// A0 pin <paramref name="pins"/> names as high or not: <c>new Mcp4725(bus: 0, AddressPins.A0)</c> for an MCP4725A0
    /// with A0 high, <c>new Mcp4725(bus: 0, AddressPins.None, Mcp4725Chip.Mcp4725A1)</c> for Adafruit's. Nothing is sent
    /// until <see cref="Open"/>.
    /// </summary>
    public Mcp4725(int bus, AddressPins pins, Mcp4725Chip chip = Mcp4725Chip.Mcp4725A0)
        : this(bus, (int)chip | ((int)pins & 1))
    {
    }

    /// <summary>
    /// Asks the chip for its state, changing nothing (the output keeps the EEPROM's value from power-on until a write).
    /// True when it answered; false when nothing answers, and then the other members say false or -1.
    /// </summary>
    public bool Open()
    {
        Span<byte> state = stackalloc byte[5];
        _open = I2c.Read(_bus, _address, state);
        return _open;
    }

    /// <summary>
    /// Sets the output to <paramref name="step"/> of 4096 of the supply (0 to 4095; outside, the nearest end), on. True
    /// when the chip took it.
    /// </summary>
    public readonly bool Write(int step)
    {
        step = Math.Clamp(step, 0, 4095);
        return _open && I2c.Write(_bus, _address, stackalloc byte[] { (byte)(step >> 8), (byte)step });
    }

    /// <summary>
    /// Sets the output to <paramref name="millivolts"/> on a chip powered from <paramref name="supplyMillivolts"/> (3300
    /// on a 3.3 V board, 5000 on an Uno): the nearest step, at most 4095. True when the chip took it.
    /// </summary>
    public readonly bool Millivolts(int millivolts, int supplyMillivolts) => Write(Step(millivolts, supplyMillivolts));

    /// <summary>
    /// Sets the output to <paramref name="step"/> and stores it in the EEPROM, the output's value from the next power-on,
    /// then waits up to 50 ms for the write to finish. True when the chip took it and finished.
    /// </summary>
    public readonly bool Store(int step)
    {
        step = Math.Clamp(step, 0, 4095);
        if (!_open || !I2c.Write(_bus, _address, stackalloc byte[] { WriteWithEeprom, (byte)(step >> 4), (byte)(step << 4) }))
        {
            return false;
        }

        Span<byte> status = stackalloc byte[1];
        for (var wait = 0; wait < 60; wait++)
        {
            Timing.DelayMilliseconds(1);
            if (!I2c.Read(_bus, _address, status))
            {
                return false;
            }

            if ((status[0] & Ready) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Turns the output off, with <paramref name="mode"/>'s resistor to GND, until the next write. True when the chip took
    /// it.
    /// </summary>
    public readonly bool PowerDown(Mcp4725PowerDown mode = Mcp4725PowerDown.Kilohms500) =>
        _open && I2c.Write(_bus, _address, stackalloc byte[] { (byte)(((int)mode & 3) << 4), 0 });

    /// <summary>The step the output is at (the DAC register), 0 to 4095; -1 before <see cref="Open"/> or when the chip does not answer.</summary>
    public readonly int Read()
    {
        Span<byte> state = stackalloc byte[5];
        return _open && I2c.Read(_bus, _address, state) ? state[1] << 4 | state[2] >> 4 : -1;
    }

    /// <summary>The step the EEPROM keeps for power-on, 0 to 4095; -1 before <see cref="Open"/> or when the chip does not answer.</summary>
    public readonly int ReadStored()
    {
        Span<byte> state = stackalloc byte[5];
        return _open && I2c.Read(_bus, _address, state) ? (state[3] & 0x0F) << 8 | state[4] : -1;
    }

    /// <summary>
    /// The step for <paramref name="millivolts"/> on a supply of <paramref name="supplyMillivolts"/>: millivolts × 4096 /
    /// supply, rounded, 0 to 4095. 1000 on 3300 is 1241; 3300 on 3300 is 4095; 2500 on 5000 is 2048.
    /// </summary>
    public static int Step(int millivolts, int supplyMillivolts)
    {
        var supply = Math.Clamp(supplyMillivolts, 1, 6000);
        return Math.Clamp((Math.Clamp(millivolts, 0, 6000) * 4096 + supply / 2) / supply, 0, 4095);
    }
}

/// <summary>
/// Which MCP4725 the order code makes it (Microchip's datasheet, DS22039D, its product identification and address bits):
/// the chips differ only in their addresses. Each value is the chip's first address, with A0 low.
/// </summary>
public enum Mcp4725Chip
{
    /// <summary>The MCP4725A0: addresses 96 and 97, which modules write 0x60 and 0x61 (SparkFun's).</summary>
    Mcp4725A0 = 0x60,

    /// <summary>The MCP4725A1: 98 and 99 (0x62, 0x63: Adafruit's).</summary>
    Mcp4725A1 = 0x62,

    /// <summary>The MCP4725A2: 100 and 101 (0x64, 0x65).</summary>
    Mcp4725A2 = 0x64,

    /// <summary>The MCP4725A3: 102 and 103 (0x66, 0x67).</summary>
    Mcp4725A3 = 0x66,
}

/// <summary>How an MCP4725's output is off (the datasheet's power-down bits, PD1 and PD0): its resistor to GND.</summary>
public enum Mcp4725PowerDown
{
    /// <summary>1 kΩ to GND.</summary>
    Kilohms1 = 1,

    /// <summary>100 kΩ to GND.</summary>
    Kilohms100 = 2,

    /// <summary>500 kΩ to GND.</summary>
    Kilohms500 = 3,
}

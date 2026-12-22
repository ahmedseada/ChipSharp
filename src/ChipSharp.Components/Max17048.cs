using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Maxim (Analog Devices) MAX17048 fuel gauge for one lithium cell (a LiPo or Li-ion) on an I2C bus, at address 0x36,
/// its only one: the cell's voltage and how full it is, by Maxim's ModelGauge, with no sense resistor. Make one,
/// <see cref="Open"/> it, then each <see cref="Read"/> takes the latest:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var battery = new Max17048(bus: 0);
/// if (battery.Open() &amp;&amp; battery.Read())
/// {
///     Console.WriteLine($"{battery.Millivolts} mV {battery.Percent} %");   // 3850 mV 87 %
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Maxim's datasheet ("MAX17048/MAX17049 Micropower 1-Cell/2-Cell Li+ ModelGauge ICs", 19-6171) has it,
/// its register summary (table 2) and register descriptions: 16-bit registers, the most significant byte first. VCELL at
/// 0x02 (78.125 µV a count), SOC at 0x04 (1/256 % a count: the upper byte is whole percent), MODE at 0x06 (Quick-Start,
/// bit 14; EnSleep, bit 13: SLEEP works), VERSION at 0x08 (0x001_), CONFIG at 0x0C (SLEEP, bit 7), CRATE at 0x16
/// (signed, 0.208 % an hour a count), STATUS at 0x1A (RI, bit 8: reset, not yet configured). <see cref="Open"/> reads
/// VERSION (another: false), wakes the gauge if a program before it put it to sleep, and clears RI. Each
/// <see cref="Read"/> reads VCELL, SOC and CRATE.
/// </para>
/// <para>
/// <see cref="Millivolts"/> is VCELL × 5 / 64 (78.125 µV is 5/64 mV), <see cref="Percent"/> SOC's upper byte and
/// <see cref="PercentTenths"/> SOC × 10 / 256, both cut off (the gauge can say a little over 100 % on a full cell);
/// <see cref="ChargeRateTenths"/> is CRATE × 208 / 100, tenths of a percent an hour, below 0 while the cell discharges.
/// The gauge learns the cell as it goes: its first numbers, about 1 s after it gets power (from the cell, as a rule, so
/// long before the program starts), are its guess from the voltage, and <see cref="QuickStart"/> makes it guess again (at
/// a moment when the cell is at rest; the datasheet says that most systems should not need it). A MAX17049 (two cells
/// in series) answers the same, but its VCELL counts 156.25 µV: double <see cref="Millivolts"/> for it.
/// </para>
/// <para>
/// A struct of 10 bytes and no heap. Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates,
/// nothing waits and nothing stops the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/>
/// says false, and a <see cref="Read"/> that fails leaves the values as they were. 0x36 is the AS5600's address too: two
/// of them need two buses.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. The conversions run on .NET too.
/// </para>
/// </remarks>
public struct Max17048
{
    /// <summary>The MAX17048's address, which it cannot change.</summary>
    public const int Address = 0x36;

    // the registers (datasheet table 2)
    private const int Vcell = 0x02;
    private const int Soc = 0x04;
    private const int Mode = 0x06;
    private const int Version = 0x08;
    private const int Config = 0x0C;
    private const int Crate = 0x16;
    private const int Status = 0x1A;

    private const int QuickStartBit = 0x4000;  // MODE's Quick-Start
    private const int EnableSleep = 0x2000;    // MODE's EnSleep
    private const int SleepBit = 0x0080;       // CONFIG's SLEEP
    private const int ResetIndicator = 0x0100; // STATUS's RI

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private ushort _vcell;
    private ushort _soc;
    private short _crate;

    /// <summary>
    /// The MAX17048 on <paramref name="bus"/>, which <see cref="I2c.Open"/> sets up: nothing is sent until
    /// <see cref="Open"/>.
    /// </summary>
    public Max17048(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// Checks VERSION, wakes the gauge and clears the reset indicator. True when a MAX17048 (or MAX17049) answered;
    /// false when nothing answers or another chip does, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = I2cRegisters.ReadWord(_bus, _address, Version, out var version) && (version & 0xFFF0) == 0x0010
            && WriteSleep(asleep: false)
            && I2cRegisters.ReadWord(_bus, _address, Status, out var status)
            && I2cRegisters.WriteWord(_bus, _address, Status, status & ~ResetIndicator);
        return _open;
    }

    /// <summary>
    /// Reads the cell's voltage, its charge and its rate. True when it did; false before <see cref="Open"/> or when the
    /// gauge does not answer, and then the values stay as they were.
    /// </summary>
    public bool Read()
    {
        if (!_open
            || !I2cRegisters.ReadWord(_bus, _address, Vcell, out var vcell)
            || !I2cRegisters.ReadWord(_bus, _address, Soc, out var soc)
            || !I2cRegisters.ReadWord(_bus, _address, Crate, out var crate))
        {
            return false;
        }

        _vcell = (ushort)vcell;
        _soc = (ushort)soc;
        _crate = (short)crate;
        return true;
    }

    /// <summary>
    /// Makes the gauge start its estimate again from the cell's voltage now (MODE's Quick-Start), as at power-on: for a
    /// moment the cell is at rest, after a reset that came with a load on. True when it took it.
    /// </summary>
    public readonly bool QuickStart() => _open && I2cRegisters.WriteWord(_bus, _address, Mode, QuickStartBit);

    /// <summary>
    /// Puts the gauge to sleep (MODE's EnSleep, then CONFIG's SLEEP: it stops measuring, about 0.5 µA, and does not see
    /// the cell change) or wakes it, as it should be before the cell is charged or used. True when it took it.
    /// </summary>
    public readonly bool Sleep(bool asleep) => _open && WriteSleep(asleep);

    /// <summary>SLEEP forces the gauge in or out of sleep only while EnSleep is 1 (the datasheet, CONFIG's SLEEP).</summary>
    private readonly bool WriteSleep(bool asleep) =>
        I2cRegisters.WriteWord(_bus, _address, Mode, EnableSleep)
        && I2cRegisters.ReadWord(_bus, _address, Config, out var config)
        && I2cRegisters.WriteWord(_bus, _address, Config, asleep ? config | SleepBit : config & ~SleepBit)
        && (asleep || I2cRegisters.WriteWord(_bus, _address, Mode, 0));

    /// <summary>The cell's voltage the last <see cref="Read"/> read, in millivolts, cut off: 3850 is 3.85 V.</summary>
    public readonly int Millivolts => ToMillivolts(_vcell);

    /// <summary>How full the cell is, in whole percent, cut off: 0 to 100 (a little over on a full cell).</summary>
    public readonly int Percent => _soc >> 8;

    /// <summary>How full the cell is, in tenths of a percent, cut off: 875 is 87.5 %.</summary>
    public readonly int PercentTenths => ToPercentTenths(_soc);

    /// <summary>How fast the charge changes, in tenths of a percent an hour, cut toward 0: -21 is -2.1 % an hour (discharging).</summary>
    public readonly int ChargeRateTenths => ToChargeRateTenths(_crate);

    /// <summary>VCELL in millivolts, 78.125 µV (5/64 mV) a count, cut off: 49280 is 3850.</summary>
    public static int ToMillivolts(int register) => (register & 0xFFFF) * 5 / 64;

    /// <summary>SOC in tenths of a percent, 1/256 % a count, cut off: 22400 (87.5 %) is 875.</summary>
    public static int ToPercentTenths(int register) => (register & 0xFFFF) * 10 / 256;

    /// <summary>
    /// CRATE (16 bits, signed) in tenths of a percent an hour, 0.208 % an hour a count, cut toward 0: -10 (-2.08 % an hour)
    /// is -20, 100 is 208.
    /// </summary>
    public static int ToChargeRateTenths(int register) => (short)register * 208 / 100;
}

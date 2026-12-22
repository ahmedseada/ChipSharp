using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Texas Instruments INA226 current and power monitor on an I2C bus, at address 0x40 (A0 and A1 to GND, the modules'
/// usual one) to 0x4F: the INA219's successor, with a bus of up to 36 V, finer steps and averaging, and registers of its
/// own. It measures the voltage across a shunt resistor in the load's supply (0.1 Ω, "R100", on the common modules) and
/// the bus voltage. Make one with the shunt and the largest current expected, <see cref="Open"/> it, then each
/// <see cref="Read"/> takes the latest measurement:
/// <code>
/// I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
/// var power = new Ina226(bus: 0);                 // 100 mΩ, up to 800 mA
/// if (power.Open() &amp;&amp; power.Read())
/// {
///     Console.WriteLine($"{power.BusMillivolts} mV {power.Milliamps} mA {power.Milliwatts} mW"); // 11980 mV 200 mA
///     2395 mW
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as TI's datasheet (SBOS547C) has it, its register maps (section 7): 16-bit registers, most significant
/// byte first, as the INA219's. The configuration at 0x00 (AVG bits 11:9, the samples averaged, 1 to 1024; VBUSCT bits
/// 8:6 and VSHCT bits 5:3, each conversion's time, 100 for 1.1 ms; MODE bits 2:0, 111 both continuously; bits 14:12 read
/// 100); the shunt voltage at 0x01 (signed, 2.5 µV a count); the bus voltage at 0x02 (1.25 mV a count, up to 36 V); the
/// power at 0x03 (25 current steps a count); the current at 0x04 (signed, a step a count); the calibration at 0x05; the
/// Mask/Enable register at 0x06 (OVF, bit 2: the power or the current overflowed; CVRF, bit 3: a measurement is ready);
/// the manufacturer's id at 0xFE (0x5449, "TI"). <see cref="Open"/> reads the manufacturer's id (anything else: false),
/// then writes the calibration (section 6.5, equation 1: 0.00512 / (the step in A × the shunt in Ω): 1024 for 50 µA and
/// 100 mΩ) and the configuration (the averaging asked for, 1.1 ms conversions, both continuously: 0x4127 with no
/// averaging, the chip's reset value), which starts a measurement, and waits for it: CVRF, about 2.2 ms × the samples
/// averaged. The calibration goes first because the chip works the current out with it as it measures. Each
/// <see cref="Read"/> reads the bus and shunt voltages, the current, the power and Mask/Enable.
/// </para>
/// <para>
/// The current's step (<see cref="CurrentLsbMicroamps"/>) is the largest current / 2^15, made the next of 1, 2 and 5 µA
/// × 10^n up, as for the INA219: 800 mA (24.4 µA) is 50 µA. The shunt's range is ±81.92 mV: 819 mA through 100 mΩ.
/// <see cref="BusMillivolts"/> is the count × 5 / 4, <see cref="ShuntMicrovolts"/> × 5 / 2, <see cref="Milliamps"/> × the
/// step / 1000 and <see cref="Milliwatts"/> × 25 steps / 1000, all in whole numbers, cut toward 0.
/// </para>
/// <para>
/// A struct of 18 bytes and no heap: several at once (0x40 to 0x4F; 0x40 is a PCA9685's address too, and 0x48 to 0x4B
/// the ADS1115's). Keep it in a local or a static field that is not <c>readonly</c>. Nothing allocates and nothing stops
/// the program: before <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and a
/// <see cref="Read"/> that fails (no answer, or OVF) says false and leaves the values as they were. <see cref="Open"/>
/// waits for the first measurement (3 ms with no averaging, some 2.5 s with 1024 samples); <see cref="Read"/> does not
/// wait.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>. <see cref="CurrentLsbMicroamps"/>,
/// <see cref="Calibration"/>, <see cref="Configuration"/> and the conversions run on .NET too.
/// </para>
/// </remarks>
public struct Ina226
{
    /// <summary>The address of an INA226 whose A0 and A1 are on GND; up to 0x4F with them on VS, SDA or SCL.</summary>
    public const int Address = 0x40;

    // the registers (datasheet section 7, "Register Set Summary")
    private const int ConfigurationRegister = 0x00;
    private const int ShuntRegister = 0x01;
    private const int BusRegister = 0x02;
    private const int PowerRegister = 0x03;
    private const int CurrentRegister = 0x04;
    private const int CalibrationRegister = 0x05;
    private const int MaskEnableRegister = 0x06;
    private const int ManufacturerRegister = 0xFE;

    private const int TexasInstruments = 0x5449;   // the manufacturer's id: "TI"
    private const int Overflow = 0x04;             // Mask/Enable's OVF
    private const int ConversionReady = 0x08;      // Mask/Enable's CVRF, which writing the configuration clears
    private const int LongestWait = 3000;          // ms: 1024 samples of 2 x 1.21 ms at most, and some more

    // the configuration: bits 14:12 100, VBUSCT and VSHCT 100 (1.1 ms), MODE 111 (both, continuously); AVG apart
    private const int Fixed = 0x4000 | 0x0100 | 0x0020 | 0x0007;

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private readonly ushort _configuration;
    private readonly ushort _calibration;
    private readonly ushort _currentLsb;       // µA
    private ushort _busVoltage;                // the registers, as the last Read read them
    private short _shuntVoltage;
    private short _current;
    private ushort _power;

    /// <summary>
    /// The INA226 at <paramref name="address"/> (0x40 to 0x4F) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up, with a shunt of <paramref name="shuntMilliohms"/> mΩ (100 on the common modules; 1 to 10000), a current of
    /// at most <paramref name="maxMilliamps"/> mA (800: what 100 mΩ takes within ±81.92 mV) and each reading the average
    /// of <paramref name="averaging"/> samples: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ina226(int bus, int address = Address, int shuntMilliohms = 100, int maxMilliamps = 800,
        Ina226Averaging averaging = Ina226Averaging.One)
    {
        _bus = (byte)bus;
        _address = (byte)address;
        _currentLsb = (ushort)CurrentLsbMicroamps(maxMilliamps);
        _calibration = (ushort)Calibration(_currentLsb, shuntMilliohms);
        _configuration = (ushort)Configuration(averaging);
    }

    /// <summary>
    /// The INA226 on <paramref name="bus"/> whose address pins A0 and A1 are wired to <paramref name="a0"/> and
    /// <paramref name="a1"/> (TI's datasheet, SBOS547C, its table of address pins and addresses: the same 16 addresses
    /// as the INA219's, so the same <see cref="Ina219Pin"/>), with the shunt, the largest current and the
    /// averaging of <see cref="Ina226(int, int, int, int, Ina226Averaging)"/>: <c>new Ina226(bus: 0, a0: Ina219Pin.Vs,
    /// a1: Ina219Pin.Gnd)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ina226(int bus, Ina219Pin a0, Ina219Pin a1, int shuntMilliohms = 100, int maxMilliamps = 800,
        Ina226Averaging averaging = Ina226Averaging.One)
        : this(bus, Address | ((int)a1 & 3) << 2 | ((int)a0 & 3), shuntMilliohms, maxMilliamps, averaging)
    {
    }

    /// <summary>
    /// Checks the manufacturer's id, writes the calibration and the configuration, and waits for the first measurement:
    /// 3 ms with no averaging, some 2.5 s with 1024 samples. True when an INA226 took them and measured; false when
    /// nothing answers or another chip does, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        if (!I2cRegisters.ReadWord(_bus, _address, ManufacturerRegister, out var id) || id != TexasInstruments
            || !I2cRegisters.WriteWord(_bus, _address, CalibrationRegister, _calibration)
            || !I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, _configuration))
        {
            return false;
        }

        for (var wait = 0; wait < LongestWait; wait++)
        {
            Timing.DelayMilliseconds(1);
            if (!I2cRegisters.ReadWord(_bus, _address, MaskEnableRegister, out var flags))
            {
                return false;
            }

            if ((flags & ConversionReady) != 0)
            {
                _open = true;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Takes the latest measurement: the bus and shunt voltages, the current and the power. True when it did; false
    /// before <see cref="Open"/>, when the INA226 does not answer or says the current or the power overflowed, and then
    /// the values stay as they were.
    /// </summary>
    public bool Read()
    {
        if (!_open
            || !I2cRegisters.ReadWord(_bus, _address, BusRegister, out var bus)
            || !I2cRegisters.ReadWord(_bus, _address, ShuntRegister, out var shunt)
            || !I2cRegisters.ReadWord(_bus, _address, CurrentRegister, out var current)
            || !I2cRegisters.ReadWord(_bus, _address, PowerRegister, out var power)
            || !I2cRegisters.ReadWord(_bus, _address, MaskEnableRegister, out var flags)
            || (flags & Overflow) != 0)
        {
            return false;
        }

        _busVoltage = (ushort)bus;
        _shuntVoltage = (short)shunt;
        _current = (short)current;
        _power = (ushort)power;
        return true;
    }

    /// <summary>The current's step, in microamps (50 for 800 mA).</summary>
    public readonly int StepMicroamps => _currentLsb;

    /// <summary>The bus voltage (from VBUS to GND) the last <see cref="Read"/> read, in millivolts, cut off (1.25 mV steps).</summary>
    public readonly int BusMillivolts => ToBusMillivolts(_busVoltage);

    /// <summary>The voltage across the shunt the last <see cref="Read"/> read, in microvolts, cut toward 0 (2.5 µV steps); below 0 for a current backwards.</summary>
    public readonly int ShuntMicrovolts => ToShuntMicrovolts(_shuntVoltage);

    /// <summary>The current the last <see cref="Read"/> read, in milliamps, cut toward 0; below 0 for a current backwards.</summary>
    public readonly int Milliamps => ToMilliamps(_current, _currentLsb);

    /// <summary>The power the last <see cref="Read"/> read, in milliwatts, cut off.</summary>
    public readonly int Milliwatts => ToMilliwatts(_power, _currentLsb);

    /// <summary>
    /// The current's step for a current of at most <paramref name="maxMilliamps"/> mA (1 to 1000000), in microamps: the
    /// largest current / 2^15, made the next of 1, 2, 5, 10, 20, 50 ... µA up. 800 mA (24.4 µA) is 50 µA; 10000 mA
    /// (305 µA) is 500 µA.
    /// </summary>
    public static int CurrentLsbMicroamps(int maxMilliamps) => Ina219.CurrentLsbMicroamps(maxMilliamps);

    /// <summary>
    /// The calibration register's value for a current's step of <paramref name="currentLsbMicroamps"/> µA (1 to 50000)
    /// and a shunt of <paramref name="shuntMilliohms"/> mΩ (1 to 10000): 0.00512 / (step × shunt) in A and Ω (datasheet
    /// section 6.5, equation 1), cut off, at most 32767 (bit 15 is not used): 1024 for 50 µA and 100 mΩ, 2560 for 1000 µA
    /// and 2 mΩ (the datasheet's example).
    /// </summary>
    public static int Calibration(int currentLsbMicroamps, int shuntMilliohms)
    {
        var product = Math.Clamp(currentLsbMicroamps, 1, 50_000) * Math.Clamp(shuntMilliohms, 1, 10_000);
        return Math.Min(5_120_000 / product, 0x7FFF);
    }

    /// <summary>
    /// The configuration register's value for <paramref name="averaging"/>: 1.1 ms conversions of both voltages, both
    /// measured continuously. 0x4127 for <see cref="Ina226Averaging.One"/> (the chip's reset value), 0x4527 for 16.
    /// </summary>
    public static int Configuration(Ina226Averaging averaging) => Fixed | ((int)averaging & 7) << 9;

    /// <summary>The bus voltage register's value in millivolts, 1.25 mV each, cut off: 9584 is 11980 (the datasheet's example).</summary>
    public static int ToBusMillivolts(int register) => (register & 0x7FFF) * 5 / 4;

    /// <summary>The shunt voltage register's value (16 bits, signed) in microvolts, 2.5 µV each, cut toward 0: 10000 is 25000, -10000 is -25000.</summary>
    public static int ToShuntMicrovolts(int register) => (short)register * 5 / 2;

    /// <summary>
    /// The current register's value (16 bits, signed) in milliamps, for a step of <paramref name="currentLsbMicroamps"/>
    /// µA, cut toward 0: 5000 at 50 µA is 250.
    /// </summary>
    public static int ToMilliamps(int register, int currentLsbMicroamps) => (short)register * currentLsbMicroamps / 1000;

    /// <summary>
    /// The power register's value (16 bits) in milliwatts, for a current's step of <paramref name="currentLsbMicroamps"/>
    /// µA (the power's is 25 of them), cut off: 2400 at 50 µA is 3000; 4792 at 1000 µA is 119800 (the datasheet's example).
    /// </summary>
    public static int ToMilliwatts(int register, int currentLsbMicroamps) =>
        (int)((uint)(register & 0xFFFF) * (uint)currentLsbMicroamps / 40);
}

/// <summary>How many samples each INA226 reading averages (TI's datasheet, SBOS547C, the configuration register's AVG bits).</summary>
public enum Ina226Averaging
{
    /// <summary>No averaging: the chip's default.</summary>
    One = 0,

    /// <summary>4 samples.</summary>
    Four = 1,

    /// <summary>16 samples.</summary>
    Sixteen = 2,

    /// <summary>64 samples.</summary>
    SixtyFour = 3,

    /// <summary>128 samples.</summary>
    OneHundredTwentyEight = 4,

    /// <summary>256 samples.</summary>
    TwoHundredFiftySix = 5,

    /// <summary>512 samples.</summary>
    FiveHundredTwelve = 6,

    /// <summary>1024 samples.</summary>
    OneThousandTwentyFour = 7,
}

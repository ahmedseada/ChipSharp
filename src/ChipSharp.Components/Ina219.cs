using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Texas Instruments INA219 current and power monitor on an I2C bus, at address 64 (A0 and A1 to GND, the modules'
/// usual one) to 79: it measures the voltage across a shunt resistor in the load's supply (0.1 Ω, "R100", on the
/// common modules) and the bus voltage, up to 26 V. 0x40 is the PCA9685's address too: give one of them another. Make
/// one with the shunt and the largest current expected, <see cref="Open"/> it, then each <see cref="Read"/> takes the
/// latest measurement:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
/// var power = new Ina219(bus: 1);                 // A0 and A1 to GND, 100 mΩ, up to 3.2 A
/// if (power.Open() &amp;&amp; power.Read())
/// {
///     Console.WriteLine($"{power.BusMillivolts} mV {power.Milliamps} mA {power.Milliwatts} mW");   // 5000 mV 250 mA 1250 mW
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as TI's datasheet (SBOS448) has it: 16-bit registers, written as their number and two bytes, most
/// significant first, read as their number, a repeated start and two bytes (section 8.5.3). <see cref="Open"/> writes
/// the calibration (register 0x05, section 8.5.1): the current's step <see cref="CurrentLsbMicroamps"/> is the largest
/// current / 2^15, made the next of 1, 2 and 5 µA × 10^n up, and the calibration is 0.04096 / (step × shunt), the step
/// in A and the shunt in Ω: 4096 for 100 µA and 100 mΩ, as Adafruit's INA219 library's 32 V / 2 A setting. Then the
/// configuration (register 0x00, section 8.6.2.1): a bus of up to 32 V, the shunt's range the smallest of ±40, 80, 160
/// and 320 mV that holds the largest current across the shunt, 12-bit conversions of both (532 µs each), measuring both
/// continuously: 0x399F for 100 mΩ and 3200 mA. Writing it starts a measurement and clears CNVR (the bus voltage's bit
/// 1, section 8.6.3.2), which the chip sets once the voltages, the current and the power are worked out; Open waits for
/// it, about 1.1 ms. The calibration goes first because the chip works the current and the power out with it as it
/// measures: with the chip's 0 from power-up, a first <see cref="Read"/> gave 0 mA and 0 mW and said true. Each
/// <see cref="Read"/> writes the calibration again (a sharp load
/// can reset the chip, which then reads 0 A, as Adafruit's library says) and reads the bus voltage (0x02: bits 15 to
/// 3, 4 mV each; bit 0 says the current or the power overflowed), the shunt voltage (0x01: signed, 10 µV each), the
/// current (0x04: signed, a step each) and the power (0x03: 20 × the step in watts each, 2 mW for a step of 100 µA).
/// </para>
/// <para>
/// The integers are worked out from those registers when read (<see cref="ToBusMillivolts"/>,
/// <see cref="ToShuntMicrovolts"/>, <see cref="ToMilliamps"/>, <see cref="ToMilliwatts"/>, and
/// <see cref="Configuration"/>, <see cref="CurrentLsbMicroamps"/> and <see cref="Calibration"/> for the setup; all run
/// on .NET too); <see cref="Volts"/>, <see cref="Amps"/> and <see cref="Watts"/> are <c>double</c>s, worked out when
/// read, so a program that reads only the integers has no floating point of them.
/// </para>
/// <para>
/// A struct of 18 bytes and no heap: several at once (0x40 to 0x4F), on a chip without a heap too. Keep it in a local
/// or a static field that is not <c>readonly</c>: <see cref="Open"/> and <see cref="Read"/> change it, and a copy of a
/// <c>readonly</c> field would forget what they read. Nothing allocates and nothing stops the program: before
/// <see cref="Open"/> (or after one that said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails
/// (no answer, or an overflow: more current than the shunt's range) says false and leaves the values as they were.
/// <see cref="Open"/> waits for the first measurement (about 1.1 ms, 10 ms at most); <see cref="Read"/> does not wait. A
/// read is five transfers, about 2 ms at 100 kHz.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, its setup (the configuration, the step, the calibration) and its
/// conversions, against the datasheet's equations and Adafruit's 32 V / 2 A setting. Builds for each chip, runs in the
/// simulators and on a board come later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.Write"/> and <see cref="I2c.WriteRead"/>: ChipSharp compiles what a program calls of it
/// with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/> reaches ChipSharp.Hardware,
/// which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Ina219
{
    /// <summary>The address of an INA219 whose A0 and A1 are on GND; up to 0x4F with them on VS+, SDA or SCL.</summary>
    public const int Address = 0x40;

    // the registers
    private const int ConfigurationRegister = 0x00;
    private const int ShuntRegister = 0x01;
    private const int BusRegister = 0x02;
    private const int PowerRegister = 0x03;
    private const int CurrentRegister = 0x04;
    private const int CalibrationRegister = 0x05;

    private const int Overflow = 0x01;         // the bus voltage's bit 0, OVF: the current or the power overflowed
    private const int ConversionReady = 0x02;  // the bus voltage's bit 1, CNVR, which writing the configuration clears
    private const int LongestWait = 10;        // ms: 2 x 586 us, the 12-bit conversion's most (section 7.5), and more

    // the configuration: BRNG 1 (32 V), BADC and SADC 0011 (12 bits, 532 us), MODE 111 (both, continuously); PG apart
    private const int Fixed = 0x2000 | 0x0180 | 0x0018 | 0x0007;

    private readonly byte _bus;
    private readonly byte _address;
    private bool _open;
    private readonly ushort _configuration;
    private readonly ushort _calibration;
    private readonly ushort _currentLsb;      // µA
    private ushort _busVoltage;                // the registers, as the last Read read them
    private short _shuntVoltage;
    private short _current;
    private ushort _power;

    /// <summary>
    /// The INA219 at <paramref name="address"/> (0x40 to 0x4F) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up, with a shunt of <paramref name="shuntMilliohms"/> mΩ (100 on the common modules; 1 to 10000) and a current of at
    /// most <paramref name="maxMilliamps"/> mA (3200: what 100 mΩ takes at ±320 mV): nothing is sent until
    /// <see cref="Open"/>. A smaller largest current gives finer steps.
    /// </summary>
    public Ina219(int bus, int address = Address, int shuntMilliohms = 100, int maxMilliamps = 3200)
    {
        _bus = (byte)bus;
        _address = (byte)address;
        _currentLsb = (ushort)CurrentLsbMicroamps(maxMilliamps);
        _calibration = (ushort)Calibration(_currentLsb, shuntMilliohms);
        _configuration = (ushort)Configuration(shuntMilliohms, maxMilliamps);
    }

    /// <summary>
    /// The INA219 on <paramref name="bus"/> whose address pins A0 and A1 are wired to <paramref name="a0"/> and
    /// <paramref name="a1"/> (TI's datasheet, SBOS448G, table 1: 16 addresses from those two pins), with the shunt and
    /// largest current of <see cref="Ina219(int, int, int, int)"/>: <c>new Ina219(bus: 0, a0: Ina219Pin.Vs, a1:
    /// Ina219Pin.Gnd)</c>. Nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Ina219(int bus, Ina219Pin a0, Ina219Pin a1, int shuntMilliohms = 100, int maxMilliamps = 3200)
        : this(bus, Address | ((int)a1 & 3) << 2 | ((int)a0 & 3), shuntMilliohms, maxMilliamps)
    {
    }

    /// <summary>
    /// Writes the calibration and the configuration, and waits for the first measurement, about 1.1 ms. True when the
    /// INA219 took them and measured; false when nothing answers or no measurement comes within 10 ms, and then
    /// <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _open = false;
        if (!I2cRegisters.WriteWord(_bus, _address, CalibrationRegister, _calibration)
            || !I2cRegisters.WriteWord(_bus, _address, ConfigurationRegister, _configuration))
        {
            return false;
        }

        for (var wait = 0; wait < LongestWait; wait++)
        {
            Timing.DelayMilliseconds(1);
            if (!I2cRegisters.ReadWord(_bus, _address, BusRegister, out var bus))
            {
                return false;
            }

            if ((bus & ConversionReady) != 0)
            {
                _open = true;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Takes the latest measurement: the bus and shunt voltages, the current and the power. True when it did; false
    /// before <see cref="Open"/>, when the INA219 does not answer or says the current or the power overflowed, and then
    /// the values stay as they were.
    /// </summary>
    public bool Read()
    {
        if (!_open || !I2cRegisters.WriteWord(_bus, _address, CalibrationRegister, _calibration)
            || !I2cRegisters.ReadWord(_bus, _address, BusRegister, out var bus)
            || !I2cRegisters.ReadWord(_bus, _address, ShuntRegister, out var shunt)
            || !I2cRegisters.ReadWord(_bus, _address, CurrentRegister, out var current)
            || !I2cRegisters.ReadWord(_bus, _address, PowerRegister, out var power)
            || (bus & Overflow) != 0)
        {
            return false;
        }

        _busVoltage = (ushort)bus;
        _shuntVoltage = (short)shunt;
        _current = (short)current;
        _power = (ushort)power;
        return true;
    }

    /// <summary>The bus voltage (from IN- to GND) the last <see cref="Read"/> read, in millivolts, in steps of 4 mV.</summary>
    public readonly int BusMillivolts => ToBusMillivolts(_busVoltage);

    /// <summary>The voltage across the shunt the last <see cref="Read"/> read, in microvolts, in steps of 10 µV; below 0 for a current backwards.</summary>
    public readonly int ShuntMicrovolts => ToShuntMicrovolts(_shuntVoltage);

    /// <summary>The current the last <see cref="Read"/> read, in milliamps, cut toward 0; below 0 for a current backwards.</summary>
    public readonly int Milliamps => ToMilliamps(_current, _currentLsb);

    /// <summary>The power the last <see cref="Read"/> read, in milliwatts, cut off.</summary>
    public readonly int Milliwatts => ToMilliwatts(_power, _currentLsb);

    /// <summary>The bus voltage, in volts.</summary>
    public readonly double Volts => ToBusMillivolts(_busVoltage) / 1000.0;

    /// <summary>The current, in amps.</summary>
    public readonly double Amps => _current * (double)_currentLsb / 1_000_000;

    /// <summary>The power, in watts.</summary>
    public readonly double Watts => _power * 20.0 * _currentLsb / 1_000_000;

    /// <summary>
    /// The current's step for a current of at most <paramref name="maxMilliamps"/> mA (1 to 1000000), in microamps: the
    /// largest current / 2^15, made the next of 1, 2, 5, 10, 20, 50, 100 ... µA up. 3200 mA (97.7 µA) is 100 µA; 400 mA
    /// (12.2 µA) is 20 µA.
    /// </summary>
    public static int CurrentLsbMicroamps(int maxMilliamps)
    {
        var smallest = (Math.Clamp(maxMilliamps, 1, 1_000_000) * 1000 + 32767) >> 15;
        var step = 1;
        var decade = 1;
        while (step < smallest)
        {
            if (step == decade)
            {
                step = 2 * decade;
            }
            else if (step == 2 * decade)
            {
                step = 5 * decade;
            }
            else
            {
                decade *= 10;
                step = decade;
            }
        }

        return step;
    }

    /// <summary>
    /// The calibration register's value for a current's step of <paramref name="currentLsbMicroamps"/> µA (1 to 50000)
    /// and a shunt of <paramref name="shuntMilliohms"/> mΩ (1 to 10000): 0.04096 / (step × shunt) in A and Ω (datasheet
    /// 8.5.1, equation 1), cut off, at most 0xFFFE (its bit 0 is not used): 4096 for 100 µA and 100 mΩ.
    /// </summary>
    public static int Calibration(int currentLsbMicroamps, int shuntMilliohms)
    {
        var product = Math.Clamp(currentLsbMicroamps, 1, 50_000) * Math.Clamp(shuntMilliohms, 1, 10_000);
        return Math.Min(40_960_000 / product, 0xFFFE) & 0xFFFE;
    }

    /// <summary>
    /// The configuration register's value for a shunt of <paramref name="shuntMilliohms"/> mΩ and a current of at most
    /// <paramref name="maxMilliamps"/> mA: a bus of up to 32 V, the shunt's range (PG) the smallest of ±40, 80, 160 and
    /// 320 mV that holds the largest current's voltage, 12-bit conversions, both measured continuously. 0x399F for 100 mΩ
    /// and 3200 mA (320 mV); 0x219F for 100 mΩ and 400 mA (40 mV).
    /// </summary>
    public static int Configuration(int shuntMilliohms, int maxMilliamps)
    {
        // mA × mΩ is µV
        var microvolts = Math.Clamp(maxMilliamps, 0, 100_000) * Math.Clamp(shuntMilliohms, 0, 10_000);
        var gain = 0;
        while (gain < 3 && 40_000 << gain < microvolts)
        {
            gain++;
        }

        return Fixed | gain << 11;
    }

    /// <summary>The bus voltage register's value in millivolts: bits 15 to 3, 4 mV each. 0x2712 is 5000.</summary>
    public static int ToBusMillivolts(int register) => (register >> 3 & 0x1FFF) * 4;

    /// <summary>The shunt voltage register's value (16 bits, signed) in microvolts, 10 µV each: 2500 is 25000, 0xF63C (-2500) is -25000.</summary>
    public static int ToShuntMicrovolts(int register) => (short)register * 10;

    /// <summary>
    /// The current register's value (16 bits, signed) in milliamps, for a step of <paramref name="currentLsbMicroamps"/>
    /// µA, cut toward 0: 2500 at 100 µA is 250, 0xF63C (-2500) is -250.
    /// </summary>
    public static int ToMilliamps(int register, int currentLsbMicroamps) => (short)register * currentLsbMicroamps / 1000;

    /// <summary>
    /// The power register's value (16 bits) in milliwatts, for a current's step of <paramref name="currentLsbMicroamps"/>
    /// µA (the power's is 20 of them), cut off: 625 at 100 µA is 1250.
    /// </summary>
    public static int ToMilliwatts(int register, int currentLsbMicroamps) => (register & 0xFFFF) * currentLsbMicroamps / 50;
}

/// <summary>
/// What an INA219's address pin, A0 or A1, is wired to (<see cref="Ina219(int, Ina219Pin, Ina219Pin, int, int)"/>):
/// each of the four gives the address two bits of its own (TI's datasheet, SBOS448G, table 1).
/// </summary>
public enum Ina219Pin
{
    /// <summary>To GND: the modules' usual wiring, both pins there being <see cref="Ina219.Address"/>.</summary>
    Gnd = 0,

    /// <summary>To VS+, the supply.</summary>
    Vs = 1,

    /// <summary>To SDA, the bus's data line.</summary>
    Sda = 2,

    /// <summary>To SCL, the bus's clock line.</summary>
    Scl = 3,
}

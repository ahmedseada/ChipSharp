using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <summary>
/// A Bosch BMP280 (temperature and air pressure) or BME280 (and humidity) on an I2C bus, at address 0x76 (SDO to GND,
/// the purple GY-BMP280 modules) or 0x77 (SDO to VDDIO, Adafruit's boards). Make one, <see cref="Open"/> it, then each
/// <see cref="Read"/> measures once:
/// <code>
/// I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
/// var sensor = new Bme280(bus: 1);                // or new Bme280(1, Bme280Address.SdoHigh)
/// if (sensor.Open() &amp;&amp; sensor.Read())
/// {
///     Console.WriteLine($"{sensor.CelsiusHundredths} {sensor.Pascals} {sensor.HumidityHundredths}");   // 2508 100656 5499
/// }
/// </code>
/// </summary>
/// <remarks>
/// <para>
/// What it does, as Bosch's datasheets (BMP280: BST-BMP280-DS001; BME280: BST-BME280-DS002) have it. <see cref="Open"/>
/// reads the chip id (register 0xD0: 0x58 for a BMP280, 0x56 and 0x57 for its samples, 0x60 for a BME280: many boards
/// sold as a "BME280" carry a BMP280, and <see cref="HasHumidity"/> tells them apart), resets the chip (0xB6 to 0xE0),
/// waits its 2 ms of start-up and for it to copy its trimming from its NVM (status 0xF3, bit 0), and reads the
/// trimming: dig_T1 to dig_P9, 24 bytes from 0x88 (BMP280-DS table 17), and on a BME280 dig_H1 at 0xA1 and dig_H2 to
/// dig_H6 at 0xE1 to 0xE7 (BME280-DS table 16). It sets the humidity's oversampling (ctrl_hum, 0xF2) to x1; the reset
/// leaves the filter off. Each <see cref="Read"/> starts one measurement in forced mode (ctrl_meas, 0xF4, = 0x25:
/// temperature and pressure x1, then the chip goes back to sleep), waits the longest it takes (6.4 ms on a BMP280,
/// BMP280-DS table 13; 9.3 ms on a BME280, BME280-DS 9.1), then while status bit 3 (measuring) says so, and reads the
/// results in one transfer from 0xF7 (6 bytes; 8 with the humidity), which the chip keeps from changing in between
/// (BMP280-DS 3.9).
/// </para>
/// <para>
/// The results are the datasheets' own integer code, in 32 bits on every chip (no 64-bit arithmetic, so the same
/// numbers on an Uno as on a Pico): the temperature in hundredths of a degree Celsius (BMP280-DS 3.11.3), the pressure
/// in whole pascals by the 32-bit formula (BMP280-DS 8.2), the humidity in 1/1024 % (BME280-DS 4.2.3), of which
/// <see cref="HumidityHundredths"/> gives hundredths. <see cref="CompensateTemperature"/>,
/// <see cref="CompensatePressure"/> and <see cref="CompensateHumidity"/> are that code, and <see cref="Decode"/> the
/// raw values of the bytes, so they run on .NET too. The <c>double</c> properties work theirs out of the integers
/// when read; a program that reads only the integers has no floating point of them.
/// </para>
/// <para>
/// A struct of about 50 bytes (the trimming, the results, the bus and the address) and no heap: several sensors at once
/// (one at 0x76, one at 0x77), on a chip without a heap too. Keep it in a local or a static field that is not
/// <c>readonly</c>: <see cref="Open"/> and <see cref="Read"/> change it, and a copy of a <c>readonly</c> field would
/// forget what they read. Nothing allocates and nothing stops the program: before <see cref="Open"/> (or after one that
/// said false) <see cref="Read"/> says false, and a <see cref="Read"/> that fails (no answer, a measurement the chip
/// skipped) says false and leaves the results as they were. <see cref="Open"/> takes about 6 ms and <see cref="Read"/>
/// about 9 ms (12 ms on a BME280) at 100 kHz, so an interrupt handler cannot call them.
/// </para>
/// <para>
/// How it is tested so far: its logic on .NET, the formulas against the BMP280 datasheet's worked example (section
/// 3.12: 25.08 °C and 100656 Pa) and against the datasheets' floating-point formulas from -40 to 85 °C, the trimming's
/// unpacking (a negative dig_H4 and dig_H5 too), the humidity against values worked out with the BME280 datasheet's
/// formulas, and the raws of a skipped measurement. Builds for each chip, runs in the simulators and on a board come
/// later.
/// </para>
/// <para>
/// Plain C# over <see cref="I2c.WriteRead"/>, <see cref="I2c.Write"/> and <see cref="Timing"/>: ChipSharp compiles
/// what a program calls of it with the program, for a chip whose target has I2C. On .NET itself <see cref="Open"/>
/// reaches ChipSharp.Hardware, which throws <see cref="PlatformNotSupportedException"/> there.
/// </para>
/// </remarks>
public struct Bme280
{
    /// <summary>The address of a BMP280 or BME280 whose SDO is low (to GND); 0x77 with SDO high.</summary>
    public const int Address = 0x76;

    // the registers
    private const int TrimmingRegister = 0x88; // dig_T1 to dig_P9, 24 bytes
    private const int H1Register = 0xA1;       // dig_H1
    private const int H2Register = 0xE1;       // dig_H2 to dig_H6, 7 bytes
    private const int IdRegister = 0xD0;
    private const int ResetRegister = 0xE0;
    private const int CtrlHum = 0xF2;
    private const int Status = 0xF3;
    private const int CtrlMeas = 0xF4;
    private const int DataRegister = 0xF7;     // pressure, temperature (and humidity) from here on

    private const int Bmp280Sample = 0x56;     // the ids: a BMP280's samples, 0x56 and 0x57; a BMP280; a BME280
    private const int Bmp280Id = 0x58;
    private const int Bme280Id = 0x60;
    private const int ResetWord = 0xB6;
    private const int Copying = 0x01;          // status bit 0, im_update: the trimming is being copied
    private const int Measuring = 0x08;        // status bit 3
    private const int Once = 0x01;             // ctrl_hum: humidity oversampling x1
    private const int Forced = 0x25;           // ctrl_meas: temperature x1, pressure x1, forced mode

    private const int Skipped = 0x80000;       // the raw temperature or pressure of a measurement not made
    private const int SkippedHumidity = 0x8000;

    private readonly byte _bus;
    private readonly byte _address;
    private byte _id;                          // the chip's id; 0 until Open
    private Trimming _trimming;
    private int _celsius;                      // hundredths of a degree
    private int _pascals;
    private int _humidity;                     // 1/1024 %

    /// <summary>
    /// The sensor at <paramref name="address"/> (0x76, or 0x77) on <paramref name="bus"/>, which <see cref="I2c.Open"/>
    /// sets up: nothing is sent until <see cref="Open"/>.
    /// </summary>
    public Bme280(int bus, int address = Address)
    {
        _bus = (byte)bus;
        _address = (byte)address;
    }

    /// <summary>
    /// The sensor on <paramref name="bus"/> whose SDO pin is wired as <paramref name="address"/> says:
    /// <c>new Bme280(bus: 0, Bme280Address.SdoHigh)</c> for most of Adafruit's and SparkFun's boards. Nothing is sent
    /// until <see cref="Open"/>.
    /// </summary>
    public Bme280(int bus, Bme280Address address)
        : this(bus, (int)address)
    {
    }

    /// <summary>
    /// Finds the sensor, resets it and reads its trimming. True when a BMP280 or a BME280 answered; false when nothing
    /// answers or the chip's id is another's, and then <see cref="Read"/> says false.
    /// </summary>
    public bool Open()
    {
        _id = 0;
        Span<byte> bytes = stackalloc byte[32];
        if (!I2cRegisters.Read(_bus, _address, IdRegister, bytes.Slice(0, 1)))
        {
            return false;
        }

        var id = bytes[0];
        if (id != Bme280Id && (id < Bmp280Sample || id > Bmp280Id))
        {
            return false;
        }

        // reset; 2 ms of start-up, then the trimming copied from the NVM
        if (!I2cRegisters.Write(_bus, _address, ResetRegister, ResetWord))
        {
            return false;
        }

        Timing.DelayMilliseconds(2);
        if (!Idle(Copying) || !I2cRegisters.Read(_bus, _address, TrimmingRegister, bytes.Slice(0, 24)))
        {
            return false;
        }

        var length = 24;
        if (id == Bme280Id)
        {
            // humidity x1: it takes effect at the next write of ctrl_meas, which each Read makes
            if (!I2cRegisters.Read(_bus, _address, H1Register, bytes.Slice(24, 1))
                || !I2cRegisters.Read(_bus, _address, H2Register, bytes.Slice(25, 7))
                || !I2cRegisters.Write(_bus, _address, CtrlHum, Once))
            {
                return false;
            }

            length = 32;
        }

        _trimming = new Trimming(bytes.Slice(0, length));
        _id = id;
        return true;
    }

    /// <summary>True when the sensor is a BME280, which measures the humidity too; false for a BMP280 (or before <see cref="Open"/>).</summary>
    public readonly bool HasHumidity => _id == Bme280Id;

    /// <summary>
    /// Measures once: the temperature, the pressure and (on a BME280) the humidity, in about 9 ms (12 ms on a BME280).
    /// True when it did; false before <see cref="Open"/>, when the sensor does not answer or skipped a measurement, and
    /// then the results stay as they were.
    /// </summary>
    public bool Read()
    {
        if (_id == 0 || !I2cRegisters.Write(_bus, _address, CtrlMeas, Forced))
        {
            return false;
        }

        // the longest a measurement of x1 takes, then while the chip says it measures
        Timing.DelayMilliseconds(_id == Bme280Id ? 10 : 7);
        Span<byte> data = stackalloc byte[8];
        var length = _id == Bme280Id ? 8 : 6;
        if (!Idle(Measuring) || !I2cRegisters.Read(_bus, _address, DataRegister, data.Slice(0, length))
            || !Decode(data.Slice(0, length), out var adcT, out var adcP, out var adcH))
        {
            return false;
        }

        _celsius = CompensateTemperature(adcT, _trimming, out var fine);
        _pascals = CompensatePressure(adcP, fine, _trimming);
        _humidity = length == 8 ? CompensateHumidity(adcH, fine, _trimming) : 0;
        return true;
    }

    /// <summary>The temperature the last <see cref="Read"/> measured, in hundredths of a degree Celsius: 2508 is 25.08 °C.</summary>
    public readonly int CelsiusHundredths => _celsius;

    /// <summary>The air pressure the last <see cref="Read"/> measured, in pascals: 100656 is 1006.56 hPa.</summary>
    public readonly int Pascals => _pascals;

    /// <summary>
    /// The relative humidity the last <see cref="Read"/> measured, in hundredths of a percent (5499 is 54.99 %), cut
    /// off, not rounded; 0 on a BMP280.
    /// </summary>
    public readonly int HumidityHundredths => (_humidity * 100) >> 10;

    /// <summary>The temperature, in degrees Celsius: <see cref="CelsiusHundredths"/> / 100.</summary>
    public readonly double Celsius => _celsius / 100.0;

    /// <summary>The air pressure, in hectopascals (millibars): <see cref="Pascals"/> / 100.</summary>
    public readonly double Hectopascals => _pascals / 100.0;

    /// <summary>The relative humidity, in percent, to 1/1024 %; NaN on a BMP280, which has none.</summary>
    public readonly double Humidity => _id == Bme280Id ? _humidity / 1024.0 : double.NaN;

    /// <summary>
    /// The raw values of the bytes a sensor sends from register 0xF7 on: 6 of a BMP280 (pressure, temperature), 8 of a
    /// BME280 (and humidity). <paramref name="adcP"/> and <paramref name="adcT"/> are 20 bits (the register's 8 bits,
    /// the next one's 8, the third's upper 4), <paramref name="adcH"/> 16 (0x8000 when there are only 6 bytes). False
    /// when a measurement was skipped (0x80000, or 0x8000 for the humidity) or there are fewer than 6 bytes.
    /// </summary>
    public static bool Decode(ReadOnlySpan<byte> data, out int adcT, out int adcP, out int adcH)
    {
        if (data.Length < 6)
        {
            adcT = Skipped;
            adcP = Skipped;
            adcH = SkippedHumidity;
            return false;
        }

        adcP = data[0] << 12 | data[1] << 4 | data[2] >> 4;
        adcT = data[3] << 12 | data[4] << 4 | data[5] >> 4;
        adcH = data.Length >= 8 ? data[6] << 8 | data[7] : SkippedHumidity;
        return adcT != Skipped && adcP != Skipped && (data.Length < 8 || adcH != SkippedHumidity);
    }

    /// <summary>
    /// The temperature of the raw <paramref name="adcT"/>, in hundredths of a degree Celsius, by the datasheet's 32-bit
    /// code (BMP280-DS 3.11.3, bmp280_compensate_T_int32), and <paramref name="tFine"/>, the value of it the pressure's
    /// and the humidity's formulas take: 519888 with the datasheet's trimming is 2508 (25.08 °C), t_fine 128422.
    /// </summary>
    public static int CompensateTemperature(int adcT, in Trimming trimming, out int tFine)
    {
        var var1 = (((adcT >> 3) - (trimming.T1 << 1)) * trimming.T2) >> 11;
        var difference = (adcT >> 4) - trimming.T1;
        var var2 = (((difference * difference) >> 12) * trimming.T3) >> 14;
        tFine = var1 + var2;
        return (tFine * 5 + 128) >> 8;
    }

    /// <summary>
    /// The pressure of the raw <paramref name="adcP"/> at the temperature <paramref name="tFine"/>, in pascals, by the
    /// datasheet's 32-bit code (BMP280-DS 8.2, bmp280_compensate_P_int32): 415148 at t_fine 128422 with the
    /// datasheet's trimming is 100656 Pa. 0 for trimming that would divide by 0.
    /// </summary>
    public static int CompensatePressure(int adcP, int tFine, in Trimming trimming)
    {
        var var1 = (tFine >> 1) - 64000;
        var var2 = (((var1 >> 2) * (var1 >> 2)) >> 11) * trimming.P6;
        var2 += (var1 * trimming.P5) << 1;
        var2 = (var2 >> 2) + (trimming.P4 << 16);
        var1 = (((trimming.P3 * (((var1 >> 2) * (var1 >> 2)) >> 13)) >> 3) + ((trimming.P2 * var1) >> 1)) >> 18;
        var1 = ((32768 + var1) * trimming.P1) >> 15;
        if (var1 == 0)
        {
            return 0;
        }

        var p = (uint)(1048576 - adcP - (var2 >> 12)) * 3125u;
        p = p < 0x80000000u ? (p << 1) / (uint)var1 : p / (uint)var1 * 2;
        var1 = (trimming.P9 * (int)(((p >> 3) * (p >> 3)) >> 13)) >> 12;
        var2 = ((int)(p >> 2) * trimming.P8) >> 13;
        return (int)p + ((var1 + var2 + trimming.P7) >> 4);
    }

    /// <summary>
    /// The relative humidity of the raw <paramref name="adcH"/> at the temperature <paramref name="tFine"/>, in 1/1024 %
    /// (0 to 102400), by the datasheet's 32-bit code (BME280-DS 4.2.3, bme280_compensate_H_int32): 30000 at t_fine
    /// 128422 with dig_H1 to dig_H6 75, 362, 0, 313, 50 and 30 is 56317 (54.997 %).
    /// </summary>
    public static int CompensateHumidity(int adcH, int tFine, in Trimming trimming)
    {
        var x = tFine - 76800;
        x = (((adcH << 14) - (trimming.H4 << 20) - (trimming.H5 * x) + 16384) >> 15)
            * (((((((x * trimming.H6) >> 10) * (((x * trimming.H3) >> 11) + 32768)) >> 10) + 2097152) * trimming.H2
                + 8192) >> 14);
        x -= ((((x >> 15) * (x >> 15)) >> 7) * trimming.H1) >> 4;
        x = x < 0 ? 0 : x > 419430400 ? 419430400 : x;
        return x >> 12;
    }

    /// <summary>
    /// The trimming a BMP280 or BME280 keeps, the numbers its factory measured it with, which the formulas take: dig_T1
    /// to dig_P9 (BMP280-DS table 17) and dig_H1 to dig_H6 (BME280-DS table 16).
    /// </summary>
    public readonly struct Trimming
    {
        /// <summary>dig_T1 to dig_T3, of the temperature.</summary>
        public readonly ushort T1;

        /// <inheritdoc cref="T1"/>
        public readonly short T2, T3;

        /// <summary>dig_P1 to dig_P9, of the pressure.</summary>
        public readonly ushort P1;

        /// <inheritdoc cref="P1"/>
        public readonly short P2, P3, P4, P5, P6, P7, P8, P9;

        /// <summary>dig_H2, dig_H4 and dig_H5, of the humidity (0 on a BMP280).</summary>
        public readonly short H2, H4, H5;

        /// <summary>dig_H1 and dig_H3, of the humidity (0 on a BMP280).</summary>
        public readonly byte H1, H3;

        /// <summary>dig_H6, of the humidity (0 on a BMP280).</summary>
        public readonly sbyte H6;

        /// <summary>
        /// The trimming in <paramref name="registers"/>: the 24 bytes from register 0x88 on (dig_T1 to dig_P9, each 16
        /// bits, least significant byte first), then on a BME280 the byte of 0xA1 (dig_H1) and the 7 bytes from 0xE1
        /// on (dig_H2 to dig_H6), 32 bytes in all. With fewer than 32 the humidity's are 0; with fewer than 24, all.
        /// </summary>
        public Trimming(ReadOnlySpan<byte> registers)
        {
            if (registers.Length >= 24)
            {
                T1 = (ushort)(registers[0] | registers[1] << 8);
                T2 = (short)(registers[2] | registers[3] << 8);
                T3 = (short)(registers[4] | registers[5] << 8);
                P1 = (ushort)(registers[6] | registers[7] << 8);
                P2 = (short)(registers[8] | registers[9] << 8);
                P3 = (short)(registers[10] | registers[11] << 8);
                P4 = (short)(registers[12] | registers[13] << 8);
                P5 = (short)(registers[14] | registers[15] << 8);
                P6 = (short)(registers[16] | registers[17] << 8);
                P7 = (short)(registers[18] | registers[19] << 8);
                P8 = (short)(registers[20] | registers[21] << 8);
                P9 = (short)(registers[22] | registers[23] << 8);
            }

            if (registers.Length >= 32)
            {
                // 0xE4 and 0xE6 are dig_H4's and dig_H5's upper 8 bits, signed; 0xE5 holds their lower 4 bits each
                H1 = registers[24];
                H2 = (short)(registers[25] | registers[26] << 8);
                H3 = registers[27];
                H4 = (short)((sbyte)registers[28] << 4 | (registers[29] & 0x0F));
                H5 = (short)((sbyte)registers[30] << 4 | (registers[29] >> 4));
                H6 = (sbyte)registers[31];
            }
        }
    }

    /// <summary>Waits while the status register's <paramref name="bit"/> is 1, at most 10 ms; false when it stays 1 or the chip does not answer.</summary>
    private readonly bool Idle(int bit)
    {
        Span<byte> status = stackalloc byte[1];
        for (var wait = 0; wait < 10; wait++)
        {
            if (!I2cRegisters.Read(_bus, _address, Status, status))
            {
                return false;
            }

            if ((status[0] & bit) == 0)
            {
                return true;
            }

            Timing.DelayMilliseconds(1);
        }

        return false;
    }
}

/// <summary>
/// Where a BME280 (or BMP280) answers, by the level of its SDO pin (Bosch's BME280 datasheet, BST-BME280-DS002, section
/// 6.2: 111011 and SDO).
/// </summary>
public enum Bme280Address
{
    /// <summary>SDO low (to GND): address 118, which modules write 0x76 (<see cref="Bme280.Address"/>, the purple GY-BME280's).</summary>
    SdoLow = 0x76,

    /// <summary>SDO high (to VDDIO): address 119 (0x77), Adafruit's and SparkFun's boards.</summary>
    SdoHigh = 0x77,
}

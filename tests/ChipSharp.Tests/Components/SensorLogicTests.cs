using System.Reflection;
using System.Runtime.CompilerServices;
using ChipSharp.Components;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' I2C sensors on .NET, the proof of their logic: each driver's commands, decoding, CRC, formulas
/// and setup arithmetic are public static methods that never reach ChipSharp.Hardware, checked here against the
/// datasheets' own worked examples (the BMP280's section 3.12, the SHT3x's CRC, the BH1750's measurement example) and
/// values worked out with the datasheets' formulas, with the edges (raw 0 and the largest raw, negative temperatures,
/// the raws of a skipped measurement). And their shape: structs of the sizes their docs give, Open and Read saying
/// bool, Read false before Open with no transfer; compiled for the Uno (no heap) with no problem, no heap, and only what
/// a program calls of them. (The builds and sizes per chip: <see cref="SensorLibraryTests"/>; the runs on the
/// simulators' BMP280 and MPU-6050: <see cref="SensorSimulatorTests"/> and its Uno and ESP32-C5 kin.)
/// </summary>
public sealed class SensorLogicTests
{
    // the BMP280 datasheet's example (section 3.12), as tools/rp2040-sim/devices/bmp280.mjs has it: dig_T1 ... dig_P9
    private static readonly int[] DatasheetTrimming = [27504, 26435, -1000, 36477, -10685, 3024, 2855, 140, -7, 15500, -14600, 6000];

    // dig_H1 at 0xA1, and 0xE1 to 0xE7: dig_H2 362, H3 0, H4 313, H5 50, H6 30 (worked out while preparing the batch)
    private static readonly byte[] HumidityTrimming = [0x4B, 0x6A, 0x01, 0x00, 0x13, 0x29, 0x03, 0x1E];

    [Fact]
    public void Crc8_is_the_SHT3x_CRC_its_check_value_and_a_bit_by_bit_reference()
    {
        Assert.Equal(0x92, Crc8.Sensirion([0xBE, 0xEF]));     // SHT3x-DIS 4.12, table 20
        Assert.Equal(0x93, Crc8.Sensirion([0x66, 0x66]));
        Assert.Equal(0x01, Crc8.Sensirion([0x73, 0x33]));
        Assert.Equal(0xFF, Crc8.Sensirion([]));
        Assert.Equal(0x00, Crc8.Sensirion([0xBE, 0xEF, 0x92]));

        var random = new Random(1750);
        for (var sample = 0; sample < 2000; sample++)
        {
            var bytes = new byte[random.Next(0, 9)];
            random.NextBytes(bytes);
            Assert.Equal(ReferenceCrc(bytes), Crc8.Sensirion(bytes));
        }
    }

    [Fact]
    public void Bme280_takes_its_trimming_apart_little_endian_with_H4_and_H5_signed()
    {
        var trimming = new Bme280.Trimming([.. TrimmingBytes(DatasheetTrimming), .. HumidityTrimming]);

        Assert.Equal(DatasheetTrimming,
            new int[] { trimming.T1, trimming.T2, trimming.T3, trimming.P1, trimming.P2, trimming.P3, trimming.P4, trimming.P5,
                trimming.P6, trimming.P7, trimming.P8, trimming.P9 });
        Assert.Equal([75, 362, 0, 313, 50, 30],
            new int[] { trimming.H1, trimming.H2, trimming.H3, trimming.H4, trimming.H5, trimming.H6 });

        // 0xE4 = 0xFF and 0xE6 = 0xF0: negative, the sign from the upper byte (reading them unsigned is the classic bug)
        var negative = new Bme280.Trimming([.. TrimmingBytes(DatasheetTrimming), 0x4B, 0x6A, 0x01, 0x00, 0xFF, 0x2A, 0xF0, 0xE2]);
        Assert.Equal(-6, negative.H4);
        Assert.Equal(-254, negative.H5);
        Assert.Equal(-30, negative.H6);

        // a BMP280's 24 bytes: no humidity trimming; too few: none at all
        var bmp280 = new Bme280.Trimming(TrimmingBytes(DatasheetTrimming));
        Assert.Equal(27504, bmp280.T1);
        Assert.Equal([0, 0, 0, 0, 0, 0], new int[] { bmp280.H1, bmp280.H2, bmp280.H3, bmp280.H4, bmp280.H5, bmp280.H6 });
        Assert.Equal(0, new Bme280.Trimming(new byte[23]).T1);
    }

    [Fact]
    public void Bme280_gives_the_BMP280_datasheets_example_25_08_C_and_100656_Pa_and_the_BME280s_humidity()
    {
        var trimming = new Bme280.Trimming([.. TrimmingBytes(DatasheetTrimming), .. HumidityTrimming]);

        // the bytes from 0xF7 the simulators' BMP280 sends: adc_P 415148, adc_T 519888 (20 bits, upper bits first)
        Assert.True(Bme280.Decode([0x65, 0x5A, 0xC0, 0x7E, 0xED, 0x00], out var adcT, out var adcP, out var adcH));
        Assert.Equal((519888, 415148, 0x8000), (adcT, adcP, adcH));

        Assert.Equal(2508, Bme280.CompensateTemperature(adcT, trimming, out var fine));
        Assert.Equal(128422, fine);
        Assert.Equal(100656, Bme280.CompensatePressure(adcP, fine, trimming));     // the 32-bit formula (8.2)

        // adc_H 30000 at t_fine 128422: 56317 / 1024 = 54.997 %
        Assert.True(Bme280.Decode([0x65, 0x5A, 0xC0, 0x7E, 0xED, 0x00, 0x75, 0x30], out _, out _, out adcH));
        Assert.Equal(30000, adcH);
        Assert.Equal(56317, Bme280.CompensateHumidity(adcH, fine, trimming));
        Assert.Equal(5499, 56317 * 100 >> 10);
    }

    [Fact]
    public void Bme280_refuses_a_skipped_measurement_clamps_the_humidity_and_never_divides_by_0()
    {
        Assert.False(Bme280.Decode([0x80, 0x00, 0x00, 0x7E, 0xED, 0x00], out _, out _, out _));     // pressure skipped
        Assert.False(Bme280.Decode([0x65, 0x5A, 0xC0, 0x80, 0x00, 0x00], out _, out _, out _));     // temperature skipped
        Assert.False(Bme280.Decode([0x65, 0x5A, 0xC0, 0x7E, 0xED, 0x00, 0x80, 0x00], out _, out _, out _));
        Assert.False(Bme280.Decode([0x65, 0x5A, 0xC0, 0x7E, 0xED], out _, out _, out _));

        // the humidity's ends: 0 % and 100 % (102400 / 1024), whatever the raw
        var trimming = new Bme280.Trimming([.. TrimmingBytes(DatasheetTrimming), .. HumidityTrimming]);
        Assert.Equal(0, Bme280.CompensateHumidity(0, 128422, trimming));
        Assert.Equal(102400, Bme280.CompensateHumidity(0xFFFF, 128422, trimming));

        // dig_P1 0 would divide by 0: 0
        int[] noP1 = [.. DatasheetTrimming];
        noP1[3] = 0;
        Assert.Equal(0, Bme280.CompensatePressure(415148, 128422, new Bme280.Trimming(TrimmingBytes(noP1))));
    }

    [Fact]
    public void Bme280s_integer_formulas_keep_to_the_datasheets_floating_point_ones_from_minus_40_to_85_C()
    {
        var trimming = new Bme280.Trimming([.. TrimmingBytes(DatasheetTrimming), .. HumidityTrimming]);
        for (var adcT = 330_000; adcT <= 640_000; adcT += 10_000)
        {
            var celsius = Bme280.CompensateTemperature(adcT, trimming, out var fine);
            var (exactCelsius, exactFine) = ExactTemperature(adcT, trimming);
            Assert.InRange(celsius - exactCelsius * 100, -1.0, 1.0);
            Assert.InRange(fine - exactFine, -2, 2);
            for (var adcP = 250_000; adcP <= 550_000; adcP += 25_000)
            {
                Assert.InRange(Bme280.CompensatePressure(adcP, fine, trimming) - ExactPressure(adcP, fine, trimming), -8.0, 8.0);
            }

            for (var adcH = 20_000; adcH <= 45_000; adcH += 2_500)
            {
                Assert.InRange(Bme280.CompensateHumidity(adcH, fine, trimming) / 1024.0 - ExactHumidity(adcH, fine, trimming),
                    -0.05, 0.05);
            }
        }

        // the example: 100653.27 Pa (with t_fine 128422 as an integer, as the formulas keep it: 100653.258) and 55.0007 %
        Assert.Equal(100653.27, ExactPressure(415148, 128422, trimming), 0.02);
        Assert.Equal(55.0007, ExactHumidity(30000, 128422, trimming), 0.0001);
    }

    [Fact]
    public void Mpu6050_scales_its_raws_in_each_range_as_the_register_map_has_them()
    {
        // what the simulators' MPU-6050 sends at ±2 g and ±250 °/s: 0.5, -0.25, 1 g; 24 °C; 10, -5, 0 °/s
        Assert.Equal([500, -250, 1000], new[] { 8192, -4096, 16384 }.Select(raw => Mpu6050.ToMilliG(raw, 2)));
        Assert.Equal([10000, -5000, 0], new[] { 1310, -655, 0 }.Select(raw => Mpu6050.ToMilliDegreesPerSecond(raw, 250)));
        Assert.Equal(2400, Mpu6050.ToCelsiusHundredths(-4260));

        // the other ranges: 1 g is 8192, 4096, 2048; 10 °/s is 655 (65.5), 328 (32.8), 164 (16.4)
        Assert.Equal([1000, 1000, 1000], new[] { (8192, 4), (4096, 8), (2048, 16) }.Select(r => Mpu6050.ToMilliG(r.Item1, r.Item2)));
        Assert.Equal([10000, 10015, 10015],
            new[] { (655, 500), (328, 1000), (164, 2000) }.Select(r => Mpu6050.ToMilliDegreesPerSecond(r.Item1, r.Item2)));

        // the ends: the largest raws in the largest ranges fit an int; the temperature at 0 is 36.53 °C
        Assert.Equal(-16000, Mpu6050.ToMilliG(short.MinValue, 16));
        Assert.Equal(15999, Mpu6050.ToMilliG(short.MaxValue, 16));
        Assert.Equal(32767 * 8000 / 131, Mpu6050.ToMilliDegreesPerSecond(short.MaxValue, 2000));     // 2001 °/s
        Assert.Equal(-32768 * 8000 / 131, Mpu6050.ToMilliDegreesPerSecond(short.MinValue, 2000));
        Assert.Equal(3653, Mpu6050.ToCelsiusHundredths(0));
        Assert.Equal(-6, Mpu6050.ToCelsiusHundredths(-12440));                       // -0.06 °C: below 0 too
        Assert.Equal(Math.Round(short.MinValue / 340.0 * 100 + 3653), Mpu6050.ToCelsiusHundredths(short.MinValue));
        Assert.Equal(Math.Round(short.MaxValue / 340.0 * 100 + 3653), Mpu6050.ToCelsiusHundredths(short.MaxValue));
    }

    [Fact]
    public void Aht20_sends_its_commands_and_takes_its_seven_bytes_apart_with_their_CRC()
    {
        Assert.Equal([0xAC, 0x33, 0x00], Aht20.MeasureCommand.ToArray());
        Assert.Equal([0xBE, 0x08, 0x00], Aht20.InitializeCommand.ToArray());

        // 25.00 °C and 45.00 %: S_T 0x60000, S_RH 0x73333; calibrated, not busy (0x1C)
        var data = AhtBytes(0x1C, humidity: 0x73333, temperature: 0x60000);
        Assert.True(Aht20.Decode(data, out var humidity, out var temperature));
        Assert.Equal((0x73333, 0x60000), (humidity, temperature));
        Assert.Equal(2500, Aht20.ToCelsiusHundredths(temperature));
        Assert.Equal(4499, Aht20.ToHumidityHundredths(humidity));

        // busy, a wrong CRC, too few bytes
        Assert.False(Aht20.Decode(AhtBytes(0x9C, 0x73333, 0x60000), out _, out _));
        data[6] ^= 1;
        Assert.False(Aht20.Decode(data, out _, out _));
        Assert.False(Aht20.Decode(data.AsSpan(0, 6), out _, out _));

        // the ends: -50 °C and 0 % at 0, 150 °C and 100 % (cut off: 14999, 9999) at 0xFFFFF
        Assert.Equal(-5000, Aht20.ToCelsiusHundredths(0));
        Assert.Equal(14999, Aht20.ToCelsiusHundredths(0xFFFFF));
        Assert.Equal(0, Aht20.ToHumidityHundredths(0));
        Assert.Equal(9999, Aht20.ToHumidityHundredths(0xFFFFF));
    }

    [Fact]
    public void Sht31_sends_its_commands_and_takes_its_six_bytes_apart_with_their_CRCs()
    {
        Assert.Equal([0x24, 0x00], Sht31.MeasureCommand.ToArray());
        Assert.Equal([0x30, 0xA2], Sht31.ResetCommand.ToArray());
        Assert.Equal([0xF3, 0x2D], Sht31.StatusCommand.ToArray());
        Assert.Equal([0x30, 0x6D], Sht31.HeaterOnCommand.ToArray());
        Assert.Equal([0x30, 0x66], Sht31.HeaterOffCommand.ToArray());

        // S_T 0x6666 (CRC 0x93), S_RH 0x7333 (CRC 0x01): 24.99 °C, 44.99 %
        byte[] data = [0x66, 0x66, 0x93, 0x73, 0x33, 0x01];
        Assert.True(Sht31.Decode(data, out var temperature, out var humidity));
        Assert.Equal((0x6666, 0x7333), (temperature, humidity));
        Assert.Equal(2499, Sht31.ToCelsiusHundredths(temperature));
        Assert.Equal(4499, Sht31.ToHumidityHundredths(humidity));

        // a wrong CRC of either pair, too few bytes
        Assert.False(Sht31.Decode([0x66, 0x66, 0x92, 0x73, 0x33, 0x01], out _, out _));
        Assert.False(Sht31.Decode([0x66, 0x66, 0x93, 0x73, 0x33, 0x00], out _, out _));
        Assert.False(Sht31.Decode(data.AsSpan(0, 5), out _, out _));

        // the ends, against the datasheet's formulas (4.13): -45 °C and 0 % at 0; 130 °C and 100 % at 0xFFFF, cut off
        Assert.Equal(-4500, Sht31.ToCelsiusHundredths(0));
        Assert.Equal(12999, Sht31.ToCelsiusHundredths(0xFFFF));
        Assert.Equal(0, Sht31.ToHumidityHundredths(0));
        Assert.Equal(9999, Sht31.ToHumidityHundredths(0xFFFF));
        for (var raw = 0; raw <= 0xFFFF; raw += 97)
        {
            Assert.InRange(Sht31.ToCelsiusHundredths(raw) - (-4500 + 17500.0 * raw / 65535), -1.5, 0.01);
            Assert.InRange(Sht31.ToHumidityHundredths(raw) - 10000.0 * raw / 65535, -1.5, 0.01);
        }
    }

    [Fact]
    public void Bh1750_sends_its_opcodes_and_gives_the_datasheets_lux()
    {
        Assert.Equal([0x01], Bh1750.PowerOnCommand.ToArray());
        Assert.Equal([0x10], Bh1750.ContinuousCommand.ToArray());

        // the datasheet's example: 0x8390 is 28067 lx; 600 is 500; the ends
        Assert.Equal(28067, Bh1750.ToLux(0x8390));
        Assert.Equal(500, Bh1750.ToLux(600));
        Assert.Equal(0, Bh1750.ToLux(0));
        Assert.Equal(54613, Bh1750.ToLux(0xFFFF));
        for (var count = 0; count <= 0xFFFF; count += 13)
        {
            Assert.Equal((int)Math.Round(count * 5m / 6, MidpointRounding.AwayFromZero), Bh1750.ToLux(count));
        }
    }

    [Fact]
    public void Ina219_works_out_its_setup_as_the_datasheets_equations_and_Adafruits_32V_2A_setting()
    {
        // 3200 mA: 97.7 uA a step, made 100; 4096 for 100 uA and 100 mOhm; 0x399F (32 V, ±320 mV, 12 bits, continuous)
        Assert.Equal(100, Ina219.CurrentLsbMicroamps(3200));
        Assert.Equal(4096, Ina219.Calibration(100, 100));
        Assert.Equal(0x399F, Ina219.Configuration(100, 3200));

        // finer steps for smaller currents; the shunt's range the smallest that holds the voltage
        Assert.Equal([1, 1, 2, 5, 10, 20, 50, 100, 200],
            new[] { 1, 32, 33, 100, 300, 400, 1500, 3000, 6000 }.Select(Ina219.CurrentLsbMicroamps));
        Assert.Equal(20480, Ina219.Calibration(20, 100));
        Assert.Equal([0x219F, 0x219F, 0x299F, 0x319F, 0x399F, 0x399F],
            new[] { 100, 400, 800, 1600, 3200, 10_000 }.Select(milliamps => Ina219.Configuration(100, milliamps)));

        // the calibration's ends: bit 0 never set, never above 0xFFFE, no division by 0
        Assert.Equal(0xFFFE, Ina219.Calibration(1, 1));
        Assert.Equal(0, Ina219.Calibration(1, 1) & 1);
        Assert.Equal(0xFFFE, Ina219.Calibration(0, 0));
    }

    [Fact]
    public void Ina219_reads_its_registers_as_the_datasheet_has_them()
    {
        // 5.000 V with CNVR set; 25.00 mV across the shunt; with 4096: 250 mA, 1250 mW
        Assert.Equal(5000, Ina219.ToBusMillivolts(0x2712));
        Assert.Equal(25000, Ina219.ToShuntMicrovolts(2500));
        Assert.Equal(250, Ina219.ToMilliamps(2500, 100));
        Assert.Equal(1250, Ina219.ToMilliwatts(625, 100));

        // a current backwards: the shunt and the current signed
        Assert.Equal(-25000, Ina219.ToShuntMicrovolts(0xF63C));
        Assert.Equal(-250, Ina219.ToMilliamps(0xF63C, 100));

        // the ends: 32.76 V; ±327.67 mV; the largest power
        Assert.Equal(32764, Ina219.ToBusMillivolts(0xFFFB));
        Assert.Equal(327670, Ina219.ToShuntMicrovolts(0x7FFF));
        Assert.Equal(-327680, Ina219.ToShuntMicrovolts(0x8000));
        Assert.Equal(131070, Ina219.ToMilliwatts(0xFFFF, 100));
    }

    [Fact]
    public void Ads1115_writes_its_configuration_words_and_reads_millivolts_in_each_range()
    {
        // AIN0 against GND, ±4.096 V, single-shot, 128 SPS, no comparator
        Assert.Equal(0xC383, Ads1115.Configuration(4, 4096));
        Assert.Equal([0xC183, 0xC383, 0xC583, 0xC783, 0xC983, 0xCB83],
            new[] { 6144, 4096, 2048, 1024, 512, 256 }.Select(range => Ads1115.Configuration(4, range)));
        Assert.Equal([0x8383, 0x9383, 0xA383, 0xB383, 0xC383, 0xD383, 0xE383, 0xF383],
            Enumerable.Range(0, 8).Select(mux => Ads1115.Configuration(mux, 4096)));

        // a range between: the smallest that holds it; above 4096: 6144; below 256: 256
        Assert.Equal(0xC383, Ads1115.Configuration(4, 3300));
        Assert.Equal(0xC183, Ads1115.Configuration(4, 5000));
        Assert.Equal(0xCB83, Ads1115.Configuration(4, 1));

        // 1.000 V: 8000 at ±4.096 V, 16000 at ±2.048 V; the ends
        Assert.Equal(1000, Ads1115.ToMillivolts(8000, 4096));
        Assert.Equal(1000, Ads1115.ToMillivolts(16000, 2048));
        Assert.Equal(-4096, Ads1115.ToMillivolts(-32768, 4096));
        Assert.Equal(4095, Ads1115.ToMillivolts(32767, 4096));
        Assert.Equal(6143, Ads1115.ToMillivolts(32767, 6144));
    }

    [Fact]
    public void Each_part_is_a_struct_of_its_documented_size_that_says_bool_and_does_nothing_before_Open()
    {
        Assert.Equal(
            [("Ads1115", 4), ("Aht20", 12), ("Bh1750", 6), ("Bme280", 52), ("Ina219", 18), ("Mpu6050", 20), ("Sht31", 8)],
            new[] { typeof(Ads1115), typeof(Aht20), typeof(Bh1750), typeof(Bme280), typeof(Ina219), typeof(Mpu6050), typeof(Sht31) }
                .Select(type => (type.Name, SizeOf(type))));

        foreach (var type in new[] { typeof(Aht20), typeof(Bh1750), typeof(Bme280), typeof(Ina219), typeof(Mpu6050), typeof(Sht31) })
        {
            Assert.True(type.IsValueType);
            Assert.Equal("ChipSharp.Components", type.Namespace);
            Assert.Equal(typeof(bool), type.GetMethod("Read", Type.EmptyTypes)!.ReturnType);
            Assert.Equal(typeof(bool), type.GetMethods().Single(method => method.Name == "Open").ReturnType);
        }

        // not open: false, no transfer (on .NET a transfer throws)
        Assert.False(new Bme280(1).Read());
        Assert.False(new Mpu6050(1).Read());
        Assert.False(new Aht20(1).Read());
        Assert.False(new Sht31(1).Read());
        Assert.False(new Sht31(1).Heater(true));
        Assert.False(new Bh1750(1).Read());
        Assert.False(new Ina219(1).Read());
        Assert.Equal(int.MinValue, new Ads1115(1).Read(0));
        Assert.Equal(int.MinValue, new Ads1115(1).Millivolts(0));
        Assert.True(double.IsNaN(new Ads1115(1).Volts(0)));
        Assert.True(double.IsNaN(new Bme280(1).Humidity));
        Assert.Equal(int.MinValue, default(Ads1115).ReadDifferential(1, 0));

        // Open's first transfer is the chip's
        Assert.StartsWith("ChipSharp.Hardware.I2c.WriteRead runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Bme280(1).Open()).Message);
        Assert.StartsWith("ChipSharp.Hardware.I2c.Write runs on a chip, not on .NET",
            Assert.Throws<PlatformNotSupportedException>(() => new Bh1750(1).Open()).Message);
    }

    [Fact]
    public void For_the_Uno_every_part_compiles_with_no_heap_and_only_what_a_program_calls()
    {
        var uno = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load("uno");
        var assembly = Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static Bme280 weather;

                static void Main()
                {
                    I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
                    weather = new Bme280(0);
                    var motion = new Mpu6050(0, 0x69);
                    var air = new Aht20(0);
                    var other = new Sht31(0);
                    var light = new Bh1750(0);
                    var power = new Ina219(0);
                    var adc = new Ads1115(0);
                    var sum = 0;
                    if (weather.Open() && weather.Read()) sum += weather.CelsiusHundredths + weather.Pascals;
                    if (motion.Open() && motion.Read()) sum += motion.MilliG(motion.AccelZ) + motion.CelsiusHundredths;
                    if (air.Open() && air.Read()) sum += air.CelsiusHundredths;
                    if (other.Open() && other.Read()) sum += other.HumidityHundredths;
                    if (light.Open() && light.Read()) sum += light.Lux;
                    if (power.Open() && power.Read()) sum += power.Milliamps;
                    if (adc.Open()) sum += adc.Millivolts(0);
                    Pin.Output(13);
                    Pin.Write(13, sum > 0);
                }
            }
            """);

        Assert.Empty(WholeProgramPass.Check(assembly, uno).Problems);
        var program = WholeProgramPass.Analyze(assembly, uno);
        Assert.False(IlToTir.Lower(program).UsesHeap);

        // the integers only: none of the doubles, nor what a program did not call (Heater, Volts, ReadDifferential, G)
        var called = program.Methods.Where(method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.",
            StringComparison.Ordinal)).Select(method => method.DeclaringType.Name + "." + method.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "Bme280.Open", "Bme280.Read", "Bme280.CompensatePressure", "Trimming..ctor", "Mpu6050.MilliG", "Aht20.Decode",
            "Sht31.Decode", "Crc8.Sensirion", "Bh1750.ToLux", "Ina219.Calibration", "Ads1115.Configuration",
        }, called);
        Assert.DoesNotContain(called, name => name is "Bme280.get_Celsius" or "Bme280.get_Hectopascals" or "Bme280.get_Humidity"
            or "Mpu6050.G" or "Mpu6050.get_Celsius" or "Aht20.get_Celsius"
            or "Sht31.Heater" or "Sht31.get_Humidity" or "Ina219.get_Volts" or "Ina219.get_Amps" or "Ads1115.Volts"
            or "Ads1115.ReadDifferential");
    }

    [Fact]
    public void A_program_that_uses_one_part_has_none_of_the_others()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    I2c.Open(0, sda: 18, scl: 19, frequency: 100_000);
                    var light = new Bh1750(0);
                    Pin.Output(13);
                    Pin.Write(13, light.Open() && light.Read() && light.Lux > 100);
                }
            }
            """));

        Assert.Equal(["Bh1750"], program.Methods.Select(method => method.DeclaringType.FullName)
            .Where(name => name.StartsWith("ChipSharp.Components.", StringComparison.Ordinal))
            .Select(name => name["ChipSharp.Components.".Length..]).Distinct());
    }

    /// <summary>The CRC-8 of the SHT3x bit by bit, as its datasheet describes it.</summary>
    private static byte ReferenceCrc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFF;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 0x80) != 0 ? (crc << 1) ^ 0x31 : crc << 1;
            }
        }

        return (byte)crc;
    }

    /// <summary>The BMP280 datasheet's floating-point temperature (section 8.1): °C, and t_fine.</summary>
    private static (double Celsius, int Fine) ExactTemperature(int adcT, Bme280.Trimming t)
    {
        var var1 = (adcT / 16384.0 - t.T1 / 1024.0) * t.T2;
        var var2 = (adcT / 131072.0 - t.T1 / 8192.0) * (adcT / 131072.0 - t.T1 / 8192.0) * t.T3;
        return ((var1 + var2) / 5120.0, (int)(var1 + var2));
    }

    /// <summary>The BMP280 datasheet's floating-point pressure (section 8.1), in Pa.</summary>
    private static double ExactPressure(int adcP, int fine, Bme280.Trimming t)
    {
        var var1 = fine / 2.0 - 64000.0;
        var var2 = var1 * var1 * t.P6 / 32768.0;
        var2 += var1 * t.P5 * 2.0;
        var2 = var2 / 4.0 + t.P4 * 65536.0;
        var1 = (t.P3 * var1 * var1 / 524288.0 + t.P2 * var1) / 524288.0;
        var1 = (1.0 + var1 / 32768.0) * t.P1;
        var p = 1048576.0 - adcP;
        p = (p - var2 / 4096.0) * 6250.0 / var1;
        var1 = t.P9 * p * p / 2147483648.0;
        var2 = p * t.P8 / 32768.0;
        return p + (var1 + var2 + t.P7) / 16.0;
    }

    /// <summary>The BME280 datasheet's floating-point humidity (section 8.1), in %.</summary>
    private static double ExactHumidity(int adcH, int fine, Bme280.Trimming t)
    {
        var h = fine - 76800.0;
        h = (adcH - (t.H4 * 64.0 + t.H5 / 16384.0 * h))
            * (t.H2 / 65536.0 * (1.0 + t.H6 / 67108864.0 * h * (1.0 + t.H3 / 67108864.0 * h)));
        h *= 1.0 - t.H1 * h / 524288.0;
        return Math.Clamp(h, 0, 100);
    }

    /// <summary>dig_T1 to dig_P9 as the registers from 0x88 hold them: 16 bits each, least significant byte first.</summary>
    private static byte[] TrimmingBytes(int[] words) =>
        [.. words.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) })];

    /// <summary>The seven bytes an AHT20 sends: the status, S_RH, S_T (20 bits each) and their CRC.</summary>
    private static byte[] AhtBytes(int status, int humidity, int temperature)
    {
        byte[] data =
        [
            (byte)status, (byte)(humidity >> 12), (byte)(humidity >> 4), (byte)((humidity & 0x0F) << 4 | temperature >> 16),
            (byte)(temperature >> 8), (byte)temperature, 0,
        ];
        data[6] = Crc8.Sensirion(data.AsSpan(0, 6));
        return data;
    }

    private static int SizeOf(Type type) =>
        (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!;

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Sensors");
        return IlAssembly.Load(bytes, "Sensors.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}

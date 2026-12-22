using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Components;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' I2C sensors on the simulated Pico (rp2040js), against the models run.mjs has: Bme280 with the
/// simulated BMP280 (tools/rp2040-sim/devices/bmp280.mjs, the datasheet's worked example: 25.08 °C, 100656 Pa by the
/// 32-bit formula), Mpu6050 with the simulated MPU-6050 (mpu6050.mjs) in two ranges, each with its bus log; Ina219 and
/// Ads1115 against the BMP280 model standing in as a plain register device (it keeps what is written and reads it
/// back), so the log shows their transfers as the drivers mean them (the values read back are not a real INA219's or
/// ADS1115's); and every part on a bus with nothing on it, and on one a stuck device holds, where each Open and Read
/// says false and none waits for ever. On a Pico without a heap. (No model has an AHT20, an SHT31 or a BH1750: they
/// have run on no bus yet; <see cref="Components.SensorLogicTests"/> proves their logic.)
/// </summary>
public sealed class SensorSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    public async Task Bme280_reads_the_simulated_BMP280s_25_08_C_and_100656_Pa_in_forced_mode()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
            var weather = new Bme280(1);
            Console.WriteLine($"{weather.Read()} {weather.Open()} {weather.HasHumidity}");
            Console.WriteLine($"{weather.Read()} {weather.CelsiusHundredths} {weather.Pascals} {weather.HumidityHundredths}");
            var other = new Bme280(1, 0x77);
            Console.WriteLine($"{other.Open()} {other.Read()} {other.Pascals}");
            """, "Bme280Pico");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--i2c", "1:0x76=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("False True False\r\nTrue 2508 100656 0\r\nFalse False 0\r\n", Encoding.UTF8.GetString(run.Uart0));

        // the id, the reset, the copy of the trimming done, the trimming; one forced measurement, read in one transfer
        Assert.Equal(
            [
                "I2C1 0x76 write d0, read 58",
                "I2C1 0x76 write e0 b6",
                "I2C1 0x76 write f3, read 00",
                "I2C1 0x76 write 88, read 70 6b 43 67 18 fc 7d 8e 43 d6 d0 0b 27 0b 8c 00 f9 ff 8c 3c f8 c6 70 17",
                "I2C1 0x76 write f4 25",
                "I2C1 0x76 write f3, read 00",
                "I2C1 0x76 write f7, read 65 5a c0 7e ed 00",
            ],
            Lines(run, "I2C1 0x76"));
        Assert.Equal(["I2C1 0x77 write: no answer"], Lines(run, "I2C1 0x77"));
    }

    [SimulatorFact]
    public async Task Mpu6050_wakes_the_simulated_MPU_6050_sets_its_ranges_and_scales_what_it_reads()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var motion = new Mpu6050(1);
            Console.WriteLine($"{motion.Read()} {motion.Open()} {motion.Id:X2} {motion.AccelRange} {motion.GyroRange}");
            Console.WriteLine($"{motion.Read()} {motion.AccelX} {motion.AccelY} {motion.AccelZ} {motion.Temperature} {motion.GyroX} {motion.GyroY} {motion.GyroZ}");
            Console.WriteLine($"{motion.MilliG(motion.AccelX)} {motion.MilliG(motion.AccelY)} {motion.MilliG(motion.AccelZ)} {motion.CelsiusHundredths}");
            Console.WriteLine($"{motion.MilliDegreesPerSecond(motion.GyroX)} {motion.MilliDegreesPerSecond(motion.GyroY)} {motion.MilliDegreesPerSecond(motion.GyroZ)}");

            // ±4 g and ±500 °/s: half the counts, the same values
            Console.WriteLine($"{motion.Open(accelG: 4, gyroDegrees: 500)} {motion.AccelRange} {motion.GyroRange} {motion.Read()}");
            Console.WriteLine($"{motion.AccelX} {motion.GyroX} {motion.MilliG(motion.AccelX)} {motion.MilliDegreesPerSecond(motion.GyroX)}");
            var other = new Mpu6050(1, 0x69);
            Console.WriteLine($"{other.Open()} {other.Read()}");
            """, "Mpu6050Pico");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--i2c", "1:0x68=mpu6050");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            "False True 68 2 250\r\nTrue 8192 -4096 16384 -4260 1310 -655 0\r\n500 -250 1000 2400\r\n10000 -5000 0\r\n" +
            "True 4 500 True\r\n4096 655 500 10000\r\nFalse False\r\n",
            Encoding.UTF8.GetString(run.Uart0));

        // WHO_AM_I, awake on the X gyroscope's PLL, both ranges in one transfer, the 14 bytes of a sample in one
        Assert.Equal(
            [
                "I2C1 0x68 write 75, read 68",
                "I2C1 0x68 write 6b 01",
                "I2C1 0x68 write 1b 00 00",
                "I2C1 0x68 write 3b, read 20 00 f0 00 40 00 ef 5c 05 1e fd 71 00 00",
                "I2C1 0x68 write 75, read 68",
                "I2C1 0x68 write 6b 01",
                "I2C1 0x68 write 1b 08 08",
                "I2C1 0x68 write 3b, read 10 00 f8 00 20 00 ef 5c 02 8f fe b9 00 00",
            ],
            Lines(run, "I2C1 0x68"));
        Assert.Equal(["I2C1 0x69 write: no answer"], Lines(run, "I2C1 0x69"));
    }

    [SimulatorFact]
    public async Task Ina219_and_Ads1115_send_their_16_bit_words_as_their_datasheets_have_them()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            I2c.Write(1, 0x40, 2, 0, 2);                 // the stand-in's bus register with CNVR set, for Open's wait
            var power = new Ina219(1);                  // 100 mOhm, 3200 mA: 0x399F, 4096
            Console.WriteLine($"{power.Read()} {power.Open()} {power.Read()}");
            Console.WriteLine($"{power.BusMillivolts} {power.ShuntMicrovolts} {power.Milliamps} {power.Milliwatts}");
            var adc = new Ads1115(1);                   // ±4.096 V
            Console.WriteLine($"{adc.Read(0)} {adc.Open()} {adc.Range}");
            Console.WriteLine($"{adc.Read(0)} {adc.ReadDifferential(2, 3)} {adc.ReadDifferential(1, 0)} {adc.Read(4)}");
            var none = new Ina219(1, 0x41);
            Console.WriteLine($"{none.Open()} {none.Read()} {new Ads1115(1, 0x49).Open()}");
            """, "WordRegistersPico");

        // the BMP280's model as a plain register device, at both addresses
        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--i2c", "1:0x40=bmp280", "--i2c", "1:0x48=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());

        // what the stand-in reads back is what was written, a register on: the decoding of those, as on .NET
        var shunt = Ina219.ToShuntMicrovolts(0x9F00);
        var current = Ina219.ToMilliamps(0x0010, 100);
        var milliwatts = Ina219.ToMilliwatts(0x0200, 100);   // the power register: the bytes after the bus register's 00 02
        Assert.Equal(
            $"False True True\r\n0 {shunt} {current} {milliwatts}\r\n-2147483648 True 4096\r\n195 179 -2147483648 -2147483648\r\n" +
            "False False False\r\n",
            Encoding.UTF8.GetString(run.Uart0));

        // the calibration first, then the configuration, which starts a measurement, and the wait for CNVR (the bus
        // register's bit 1); each read writes the calibration, then reads bus, shunt, current, power
        Assert.Equal(
            [
                "I2C1 0x40 write 02 00 02",
                "I2C1 0x40 write 05 10 00",
                "I2C1 0x40 write 00 39 9f",
                "I2C1 0x40 write 02, read 00 02",
                "I2C1 0x40 write 05 10 00",
                "I2C1 0x40 write 02, read 00 02",
                "I2C1 0x40 write 01, read 9f 00",
                "I2C1 0x40 write 04, read 00 10",
                "I2C1 0x40 write 03, read 02 00",
            ],
            Lines(run, "I2C1 0x40"));

        // one conversion: the configuration with OS 1 (AIN0, ±4.096 V, single-shot, 128 SPS), OS read back, the result
        Assert.Equal(
            [
                "I2C1 0x48 write 01, read 00 00",
                "I2C1 0x48 write 01 c3 83",
                "I2C1 0x48 write 01, read c3 83",
                "I2C1 0x48 write 00, read 00 c3",
                "I2C1 0x48 write 01 b3 83",
                "I2C1 0x48 write 01, read b3 83",
                "I2C1 0x48 write 00, read 00 b3",
            ],
            Lines(run, "I2C1 0x48"));
        Assert.Equal(["I2C1 0x41 write: no answer"], Lines(run, "I2C1 0x41"));
    }

    [SimulatorFact]
    public async Task Ads1115_writes_the_data_rate_given_and_waits_that_conversion_before_it_reads_OS()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var adc = new Ads1115(1);                   // ±4.096 V
            Console.WriteLine($"{adc.Open()} {adc.Read(0, 860)} {adc.ReadDifferential(2, 3, 8)} {adc.Millivolts(1, 250)}");
            """, "Ads1115RatesPico");

        // the BMP280's model as a plain register device: it reads back what was written
        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--i2c", "1:0x48=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal($"True 195 179 {Ads1115.ToMillivolts(0xd3, 4096)}\r\n", Encoding.UTF8.GetString(run.Uart0));
        // DR 111 (860 a second), 000 (8), 101 (250): each configuration, then OS read back after its conversion's wait
        Assert.Equal(
            [
                "I2C1 0x48 write 01, read 00 00",
                "I2C1 0x48 write 01 c3 e3",
                "I2C1 0x48 write 01, read c3 e3",
                "I2C1 0x48 write 00, read 00 c3",
                "I2C1 0x48 write 01 b3 03",
                "I2C1 0x48 write 01, read b3 03",
                "I2C1 0x48 write 00, read 00 b3",
                "I2C1 0x48 write 01 d3 a3",
                "I2C1 0x48 write 01, read d3 a3",
                "I2C1 0x48 write 00, read 00 d3",
            ],
            Lines(run, "I2C1 0x48"));
        var times = run.Output.Split('\n')
            .Where(line => line.Contains("I2C1 0x48 write 01", StringComparison.Ordinal))
            .Select(line => double.Parse(line[(line.IndexOf('[') + 1)..line.IndexOf(" ms]", StringComparison.Ordinal)],
                System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        // write, then OS read: at least 1.28 ms (860 a second), 137.5 ms (8), 4.4 ms (250), and not a 128's 9 ms more
        Assert.InRange(times[2] - times[1], 1.28, 2.5);
        Assert.InRange(times[4] - times[3], 137.5, 139);
        Assert.InRange(times[6] - times[5], 4.4, 5.5);
    }

    [SimulatorFact]
    public async Task Every_part_says_false_with_nothing_on_the_bus_and_with_a_stuck_device_and_none_waits_for_ever()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
            var light = new Bh1750(1);                  // first: the stuck device is at its address
            var weather = new Bme280(1);
            var motion = new Mpu6050(1);
            var air = new Aht20(1);
            var other = new Sht31(1);
            var power = new Ina219(1);
            var adc = new Ads1115(1);
            Console.WriteLine($"{light.Open()} {light.Read()} {weather.Open()} {weather.Read()} {motion.Open()} {motion.Read()}");
            Console.WriteLine($"{air.Open()} {air.Read()} {other.Open()} {other.Read()} {other.Heater(true)}");
            Console.WriteLine($"{power.Open()} {power.Read()} {adc.Open()} {adc.Read(0)} {adc.Millivolts(1)}");
            Console.WriteLine("done");
            """, "SensorsMissing");
        const string NoneOfThem =
            "False False False False False False\r\nFalse False False False False\r\nFalse False False -2147483648 -2147483648\r\ndone\r\n";

        var empty = await Rp2040Simulator.RunAsync(program.Uf2, 1000);
        var stuck = await Rp2040Simulator.RunAsync(program.Uf2, 1000, "--i2c", "1:0x23=stuck");

        Assert.True(empty.ExitCode == 0, empty.ToString());
        Assert.Equal(NoneOfThem, Encoding.UTF8.GetString(empty.Uart0));
        Assert.Contains("I2C1 0x76 write: no answer", empty.Output);
        Assert.Contains("I2C1 0x38 read: no answer", empty.Output);
        Assert.True(stuck.ExitCode == 0, stuck.ToString());
        Assert.Equal(NoneOfThem, Encoding.UTF8.GetString(stuck.Uart0));
        Assert.Contains("I2C1 0x23 write: the stuck device holds the clock low", stuck.Output);
    }

    /// <summary>The lines of the bus log that start with <paramref name="prefix"/> (after the time, if any), in order.</summary>
    private static List<string> Lines(SimulatorRun run, string prefix) =>
    [
        .. run.Output.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Select(line => line.IndexOf(prefix, StringComparison.Ordinal) is var at and >= 0 ? line[at..] : null)
            .OfType<string>(),
    ];

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);
}

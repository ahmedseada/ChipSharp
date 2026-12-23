using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack D's sensors and NFC reader in programs on the simulated Pico (chipsim's RP2040 with its models of them, which follow
/// the datasheets' commands, waits and values): the air sensors (SCD4x, SGP30, ENS160) and each of their options; the
/// infrared thermometer and the light sensors (MLX90614, VEML7700, LTR-390) and theirs; the motion sensors (MPU-9250,
/// BNO055) and theirs; the serial dust and CO2 sensors (PMS5003, MH-Z19) and theirs; the PN532 on I2C and on SPI with each
/// card; every part missing, and a part at the other address. (<see cref="PackDPartsLogicTests"/> has their arithmetic on
/// .NET.)
/// </summary>
public sealed class PackDPartsProgramTests : IDisposable
{
    private const string Air = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
        var co2 = new Scd4x(0);
        var voc = new Sgp30(0);
        var ens = new Ens160(0, Ens160Address.AddrHigh);
        var start = Environment.TickCount;
        Console.WriteLine($"open {co2.Open()} {voc.Open()} {ens.Open()} {voc.WarmingUp}");
        var vocReads = 0;
        var ensReads = 0;
        var ensChecked = 0;
        for (var second = 1; second <= 20; second++)
        {
            var wait = 1000 * second - (Environment.TickCount - start);
            if (wait > 0)
            {
                Timing.DelayMilliseconds(wait);
            }

            if (co2.Read())
            {
                Console.WriteLine($"scd4x {second} {co2.Ppm} {co2.CelsiusHundredths} {co2.HumidityHundredths}");
            }

            if (voc.Read() && vocReads++ == 0)
            {
                Console.WriteLine($"sgp30 {second} {voc.EquivalentCo2} {voc.Tvoc} {voc.WarmingUp}");
            }

            if (ens.Read(early: true))
            {
                ensReads++;
                ensChecked += ens.Checked ? 1 : 0;
                if (second == 2)
                {
                    Console.WriteLine($"ens160 {ens.Status} {ens.AirQuality} {ens.Tvoc} {ens.EquivalentCo2} {ens.Checked}");
                }
            }
        }

        Console.WriteLine($"reads {vocReads} {ensReads} {ensChecked}");
        """;

    private const string LightHeat = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
        var heat = new Mlx90614(0);
        var light = new Veml7700(0);
        var uv = new Ltr390(0);
        Console.WriteLine($"open {heat.Open()} {light.Open(Veml7700Gain.Quarter)} {uv.Open()}");
        var heats = 0;
        for (var i = 0; i < 6; i++)
        {
            heats += heat.Read() ? 1 : 0;
        }

        Console.WriteLine($"mlx90614 {heats} {heat.ObjectHundredths} {heat.AmbientHundredths}");
        Timing.DelayMilliseconds(200);
        Console.WriteLine($"veml7700 {light.Read()} {light.Counts} {light.Lux} {light.Saturated}");
        Console.WriteLine($"ltr390 {uv.ReadLight()} {uv.Lux} {uv.ReadUv()} {uv.UvIndexHundredths} {uv.UvIndex}");
        """;

    private const string Motion = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
        var start = Environment.TickCount;
        var motion = new Mpu9250(0);
        var fusion = new Bno055(0);
        Console.WriteLine($"mpu9250 {motion.Open()} {motion.Id} {motion.HasMagnetometer}");
        Timing.DelayMilliseconds(50);
        Console.WriteLine($"field {motion.Read()} {motion.MagneticValid} {motion.MilliGaussX} {motion.MilliGaussY} {motion.MilliGaussZ} " +
            $"{motion.HeadingTenths}");
        Console.WriteLine($"bno055 {fusion.Open()}");
        Timing.DelayMilliseconds(100);
        Console.WriteLine($"heading {fusion.Read()} {fusion.HeadingTenths} {fusion.RollTenths} {fusion.PitchTenths} {fusion.Celsius}");
        Timing.DelayMilliseconds(2000 - (Environment.TickCount - start));

        Console.WriteLine($"later {fusion.Read()} {fusion.HeadingTenths}");
        """;

    /// <summary>GPIO 2 high: the MH-Z19, else the PMS5003, on UART1.</summary>
    private const string Serial = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        Pin.Input(2, Pull.Down);
        var start = Environment.TickCount;
        Uart.Open(1, tx: 4, rx: 5, baud: 9600);
        if (!Pin.Read(2))
        {
            var dust = new Pms5003(1);
            Console.WriteLine($"pms5003 {dust.Open()} {dust.WarmingUp} {(Environment.TickCount - start) / 100}");
            Timing.DelayMilliseconds(900);
            var warming = dust.Read();                   // a frame, but its fan has not run 30 s
            Timing.DelayMilliseconds(800);
            Console.WriteLine($"early {warming} {dust.Read(early: true)} {dust.Pm1} {dust.Pm25} {dust.Pm10}");
            while (Environment.TickCount - start < 31_000)
            {
                Timing.DelayMilliseconds(100);
            }

            var frames = 0;
            for (var i = 0; i < 10; i++)
            {
                Timing.DelayMilliseconds(800);
                frames += dust.Read() ? 1 : 0;
            }

            Console.WriteLine($"steady {frames} {dust.WarmingUp} {dust.Pm1} {dust.Pm25} {dust.Pm10} {dust.StandardPm1} {dust.StandardPm25} " +
                $"{dust.StandardPm10} {dust.Particles(Pms5003Size.Above300Nanometers)} {dust.Particles(Pms5003Size.Above10Micrometers)}");
            return;
        }

        var air = new MhZ19(1);
        Console.WriteLine($"mhz19 {air.Open()} {air.WarmingUp} {air.Read()} {air.Read(early: true)} {air.Ppm}");
        var answers = 0;
        for (var i = 0; i < 6; i++)
        {
            answers += air.Read(early: true) ? 1 : 0;
        }

        Console.WriteLine($"answers {answers}");
        while (Environment.TickCount - start < 181_000)
        {
            Timing.DelayMilliseconds(1000);
        }

        Console.WriteLine($"steady {air.Read()} {air.Ppm} {air.WarmingUp} {air.CalibrateZero()} {air.SelfCalibration(false)}");
        """;

    /// <summary>GPIO 2 high: the reader on SPI (chip select GPIO 17), else on I2C.</summary>
    private const string Nfc = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Pin.Input(2, Pull.Down);
                Bytes16 id = default;
                Span<byte> message = stackalloc byte[320];
                if (Pin.Read(2))
                {
                    Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 1_000_000, mode: 0);
                    var reader = new Pn532Spi(0, cs: 17);
                    Console.WriteLine($"open {reader.Open()} {reader.Firmware}");
                    var found = reader.ReadUid(id, out var length);
                    Console.WriteLine($"uid {found} {length} {reader.Sak} {id[0]} {id[length > 0 ? length - 1 : 0]}");
                    var read = reader.ReadNdef(message, out var size);
                    Show(read, size, message);
                }
                else
                {
                    I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
                    var reader = new Pn532(0);
                    Console.WriteLine($"open {reader.Open()} {reader.Firmware}");
                    var found = reader.ReadUid(id, out var length);
                    Console.WriteLine($"uid {found} {length} {reader.Sak} {id[0]} {id[length > 0 ? length - 1 : 0]}");
                    var read = reader.ReadNdef(message, out var size);
                    Show(read, size, message);
                    Console.WriteLine($"release {reader.Release()}");
                }
            }

            static void Show(bool read, int size, ReadOnlySpan<byte> message)
            {
                Console.WriteLine($"ndef {read} {size}");
                if (!read)
                {
                    return;
                }

                var at = 0;
                var records = 0;
                while (Ndef.Next(message[..size], ref at, out var record))
                {
                    records++;
                    Console.Write(record.Kind == NdefKind.Uri ? "link " : record.Kind == NdefKind.Text ? "text " : "other ");
                    if (record.Kind == NdefKind.Uri)
                    {
                        Console.Write(Ndef.UriPrefix(record.UriCode) ?? "?");
                    }

                    for (var i = 0; i < record.Length && i < 40; i++)
                    {
                        Console.Write((char)message[record.Start + i]);
                    }

                    Console.WriteLine();
                }

                Console.WriteLine($"records {records}");
            }
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_air_sensors_read_their_datasheets_values_through_each_of_their_options()
    {
        var uf2 = Build(Air, "Air");
        async Task<List<string>> Run(params string[] devices) =>
            Lines(await Rp2040Simulator.RunAsync(uf2, 21_000, [.. devices.SelectMany(device => new[] { "--i2c", device })]));

        // the datasheets' examples: 500 ppm, 25 C, 37 % every 5 s from the start (the first read after it, at 6 s); the SGP30
        // at 400 ppm and 0 ppb for 15 s, then 462 and 125, its first reading a second after those 15 s (its own clock); an
        // ENS160 warming up for 3 minutes: AQI 1, 0 ppb, 400 ppm meanwhile, new data each second, each checked by its MISR
        Assert.Equal([
            "open True True True True",
            "ens160 WarmingUp 1 0 400 True",
            "scd4x 6 500 2500 3700",
            "scd4x 11 500 2500 3700",
            "scd4x 16 500 2500 3700",
            "sgp30 17 462 125 False",
            "reads 4 19 19",
        ], await Run("0:98=scd4x", "0:88=sgp30", "0:83=ens160"));

        // every 0.1 s; every second SGP30 measurement with a wrong CRC; an ENS160 running for long: AQI 2, 120 ppb, 650 ppm
        var fast = await Run("0:98=scd4x@fast", "0:88=sgp30@badcrc", "0:83=ens160@warm");
        Assert.Equal("scd4x 1 500 2500 3700", fast[1]);
        Assert.Equal(20, fast.Count(line => line.StartsWith("scd4x ", StringComparison.Ordinal)));
        Assert.Contains("ens160 Ok 2 120 650 True", fast);
        Assert.Matches(@"^reads [12] 20 20$", fast[^1]);            // warm: new data from the first second on

        // every second SCD4x measurement with a wrong CRC: the one at 11 s is no reading; a new ENS160's first hour
        var spoilt = await Run("0:98=scd4x@badcrc", "0:88=sgp30", "0:83=ens160@new");
        Assert.Equal(["scd4x 6 500 2500 3700", "scd4x 16 500 2500 3700"], spoilt.Where(line => line.StartsWith("scd4x ", StringComparison.Ordinal)));
        Assert.Contains("ens160 FirstHour 1 0 400 True", spoilt);
        Assert.Equal("reads 4 19 19", spoilt[^1]);

        // readings it says are not valid are none; no MISR: read, not checked; a bit changed on the way: refused
        Assert.Equal(["open False False True False", "reads 0 0 0"], await Run("0:83=ens160@invalid"));
        Assert.Equal(["open False False True False", "ens160 Ok 2 120 650 False", "reads 0 20 0"], await Run("0:83=ens160@nomisr"));
        Assert.Matches(@"^reads 0 ([7-9]|1[0-2]) \1$", (await Run("0:83=ens160@noise"))[^1]);

        // none there, and an ENS160 at the other address
        Assert.Equal(["open False False False False", "reads 0 0 0"], await Run());
        Assert.Equal(["open False False False False", "reads 0 0 0"], await Run("0:82=ens160"));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_thermometer_and_light_sensors_read_their_datasheets_values_and_say_a_bad_word()
    {
        var uf2 = Build(LightHeat, "LightHeat");
        async Task<List<string>> Run(params string[] devices) =>
            Lines(await Rp2040Simulator.RunAsync(uf2, 1500, [.. devices.SelectMany(device => new[] { "--i2c", device })]));

        // 28.75 C and 24.37 C; 1658 lx is 5580 counts at a gain of 1/4 and 100 ms (the application note's 5581 is 1658.3 lx);
        // 200 lx, UV 5.5
        Assert.Equal([
            "open True True True",
            "mlx90614 6 2875 2437",
            "veml7700 True 5580 1658 False",
            "ltr390 True 200 True 550 6",
        ], await Run("0:90=mlx90614", "0:16=veml7700@1658", "0:83=ltr390@200:550"));

        var other = await Run("0:90=mlx90614@badpec", "0:16=veml7700@120", "0:83=ltr390@1000:120");
        Assert.Equal("mlx90614 6 2875 2437", other[1]);                // every second word with a wrong PEC: read again, once
        Assert.Equal("veml7700 True 441 120 False", other[2]);
        Assert.Equal("ltr390 True 1000 True 120 1", other[3]);
        // its error flag: no measurement, not even to open
        Assert.Equal(["open False False False", "mlx90614 0 -27315 -27315"], (await Run("0:90=mlx90614@flag"))[..2]);

        Assert.Equal(["open False False False", "mlx90614 0 -27315 -27315", "veml7700 False 0 0 False", "ltr390 False 0 False 0 0"],
            await Run());
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_motion_sensors_read_the_field_and_heading_and_say_a_missing_magnetometer_a_failed_test_and_a_reset()
    {
        var uf2 = Build(Motion, "Motion");
        async Task<List<string>> Run(params string[] devices) =>
            Lines(await Rp2040Simulator.RunAsync(uf2, 2500, [.. devices.SelectMany(device => new[] { "--i2c", device })]));

        // 178, -240 and 300 mG and its heading; 123.4 degrees (1974 sixteenths: 1233 tenths, cut toward 0), a roll of 1.5, a
        // pitch of -2, 24 C
        var all = await Run("0:104=mpu9250", "0:40=bno055");
        Assert.Equal(["mpu9250 True 113 True", "bno055 True", "heading True 1233 15 -20 24", "later True 1233"], [all[0], .. all[2..]]);
        Assert.StartsWith("field True True 178 -240 300 ", all[1], StringComparison.Ordinal);
        var heading = int.Parse(all[1].Split(' ')[^1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(heading, 3063, 3069);           // atan2(-240, 178): 306.56 degrees, within the 0.3 CompassHeading keeps to

        var other = await Run("0:104=mpu9250@6500", "0:40=bno055@running");
        Assert.Equal(["mpu9250 True 112 False", "field True False 0 0 0 0"], other[..2]);
        Assert.Equal(["bno055 True", "heading True 1233 15 -20 24", "later True 1233"], other[2..]);
        Assert.Equal(["mpu9250 True 113 True", "field True False 0 0 0 0"], (await Run("0:104=mpu9250@overflow"))[..2]);   // HOFL
        Assert.Equal("bno055 False", (await Run("0:40=bno055@failed"))[2]);
        Assert.Matches(@"^later False ", (await Run("0:40=bno055@reset"))[^1]);   // its power dipped at 1.5 s

        Assert.Equal(["mpu9250 False 0 False", "field False False 0 0 0 0", "bno055 False", "heading False 0 0 0 0", "later False 0"],
            await Run());
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_dust_sensor_is_steady_after_30_s_and_says_noise_sleep_and_silence()
    {
        var uf2 = Build(Serial, "Dust");
        async Task<List<string>> Run(string option) =>
            Lines(await Rp2040Simulator.RunAsync(uf2, 40_000, option.Length == 0 ? [] : ["--serial", "1=" + option]));

        // a tenth of its numbers until its fan has run 30 s; then 11, 23, 30 in the air, 12, 25, 31 standard, 1980 and 1 grains
        Assert.Equal(["pms5003 True True 10", "early False True 1 2 3", "steady 10 False 11 23 30 12 25 31 1980 1"], await Run("pms5003"));
        Assert.Equal(["pms5003 True True 3", "early False True 11 23 30", "steady 10 False 11 23 30 12 25 31 1980 1"],
            await Run("pms5003@settled"));
        Assert.Equal(["pms5003 True True 10", "early False True 1 2 3", "steady 10 False 11 23 30 12 25 31 1980 1"],
            await Run("pms5003@asleep"));                                    // Open wakes it
        var noisy = await Run("pms5003@noise");
        Assert.Equal(["pms5003 True True 3", "early False True 11 23 30"], noisy[..2]);
        Assert.Matches(@"^steady [4-6] False 11 23 30 12 25 31 1980 1$", noisy[^1]);   // every second frame spoilt
        Assert.Equal(["pms5003 False False 50", "early False False 0 0 0", "steady 0 False 0 0 0 0 0 0 0 0"], await Run("pms5003@silent"));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_CO2_sensor_preheats_3_minutes_and_says_noise_and_silence()
    {
        var uf2 = Build(Serial, "Co2");
        async Task<List<string>> Run(string option) =>
            Lines(await Rp2040Simulator.RunAsync(uf2, 182_000, ["--input", "2=high", .. option.Length == 0 ? Array.Empty<string>() : ["--serial", "1=" + option]]));

        // 410 ppm while it preheats, then the manual's 544
        Assert.Equal(["mhz19 True True False True 410", "answers 6", "steady True 544 False False True"], await Run("mhz19"));
        Assert.Equal(["mhz19 True True False True 544", "answers 6", "steady True 544 False False True"], await Run("mhz19@settled"));
        Assert.Equal("answers 3", (await Run("mhz19@noise"))[1]);    // every second answer with a wrong checksum
        Assert.Equal(["mhz19 False False False False 0", "answers 0", "steady False 0 False False False"], await Run("mhz19@silent"));
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_NFC_reader_reads_each_card_on_I2C_and_on_SPI()
    {
        var uf2 = Build(Nfc, "Nfc");
        async Task<List<string>> I2c(string card) => Lines(await Rp2040Simulator.RunAsync(uf2, 3000, "--i2c", "0:36=pn532" + card));

        // an NTAG213 with a link and a text
        string[] tag = ["open True 16", "uid True 7 0 4 246", "ndef True 32", "link https://chipsharp.dev/a", "text Hello", "records 2"];
        Assert.Equal([.. tag, "release True"], await I2c(""));
        Assert.Equal(tag, Lines(await Rp2040Simulator.RunAsync(uf2, 3000, "--input", "2=high", "--spi", "0=pn532@17")));

        Assert.Equal(["open True 16", "uid False 0 0 0 0", "ndef False 0", "release True"], await I2c("@none"));
        // a MIFARE Classic: a 4-byte id and SAK 8, a key wanted, no pages to read; a bank card (SAK 32: ISO/IEC 14443-4)
        Assert.Equal(["open True 16", "uid True 4 8 222 1", "ndef False 0", "release True"], await I2c("@classic"));
        Assert.Equal(["open True 16", "uid True 7 32 4 102", "ndef False 0", "release True"], await I2c("@bank"));
        // an NTAG216's 300 bytes; a new tag's empty message; a message longer than the tag; a record longer than the message
        Assert.Equal(["open True 16", "uid True 7 0 4 246", "ndef True 300", "text abcdefghijklmnopqrstuvwxyzabcdefghijklmn", "records 1",
            "release True"], await I2c("@long"));
        Assert.Equal(["open True 16", "uid True 7 0 4 246", "ndef True 0", "records 0", "release True"], await I2c("@blank"));
        Assert.Equal(["open True 16", "uid True 7 0 4 246", "ndef False 0", "release True"], await I2c("@evil"));
        Assert.Equal(["open True 16", "uid True 7 0 4 246", "ndef True 8", "records 0", "release True"], await I2c("@records"));
        // each second answer with a wrong checksum: opened and found, the pages refused; a chip that never answers
        Assert.Equal(["open True 16", "uid True 7 0 4 246", "ndef False 0", "release True"], await I2c("@badsum"));
        Assert.Equal(["open False 0", "uid False 0 0 0 0", "ndef False 0", "release False"], await I2c("@mute"));
        Assert.Equal("open False 0", Lines(await Rp2040Simulator.RunAsync(uf2, 3000))[0]);                // no reader
    }

    private static List<string> Lines(SimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        return [.. Encoding.UTF8.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
    }

    private string Build(string source, string name) =>
        PicoBuild.Build(source, name, Path.Combine(_scratch, name), PicoBuild.Pico, [PicoBuild.ComponentsAssembly]).Uf2;
}

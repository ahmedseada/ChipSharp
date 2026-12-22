using System.Text;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// Pack A's 17 I2C parts in one program on the simulated Pico (rp2040js with tools/rp2040-sim's models of them, which
/// follow the datasheets' timings): each part's Read before Open says no (false, or -1), Open then Read at once gives a
/// real reading (no first reading taken too early), and with nothing on the bus, or a device that holds the clock, Open
/// says no and nothing hangs. And the models' cases the drivers must see: a compass or the INA226 that overflowed (Read
/// false), the LM75 at half a degree, the APDS-9960's swipes, the VL53L0X with nothing in reach, the MAX30102's pulse,
/// the MPR121's touches and its over-current stop, the PCF8563 halted (it lost its power) and an alarm over a new year,
/// the PCF8575 with a pin held low.
/// </summary>
public sealed class PackAPartsProgramTests : IDisposable
{
    /// <summary>Every part at its default address (the TCS34725, whose address is the VL53L0X's, on bus 1), each a line.</summary>
    private const string AllParts = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
        I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);

        var qmc = new Qmc5883l(0);
        var hmc = new Hmc5883l(0);
        var adxl = new Adxl345(0);
        var ina = new Ina226(0);
        var gauge = new Max17048(0);
        var mcp = new Mcp9808(0);
        var lm75 = new Lm75(0);
        var sht = new Sht4x(0);
        var bmp = new Bmp180(0);
        var tof = new Vl53l0x(0);
        var pulse = new Max30102(0);
        var apds = new Apds9960(0);
        var tcs = new Tcs34725(1);
        var touch = new Mpr121(0);
        var dac = new Mcp4725(0);
        var io = new Pcf8575(0);

        // before Open: nothing on the bus, and no (the PCF8575 has no Open to wait for: its Read reads the chip, as the PCF8574's)
        Console.WriteLine($"before {qmc.Read()} {hmc.Read()} {adxl.Read()} {ina.Read()} {gauge.Read()} {mcp.Read()} {lm75.Read()} " +
            $"{sht.Read()} {bmp.Read()} {tof.Read()} {pulse.Read()} {apds.Read()} {tcs.Read()} {touch.Read()} {dac.Read()}");

        // Open, then Read at once
        Console.WriteLine($"qmc5883l {qmc.Open()} {qmc.Read()} {qmc.X} {qmc.Y} {qmc.HeadingTenths}");
        Console.WriteLine($"hmc5883l {hmc.Open()} {hmc.Read()} {hmc.X} {hmc.Y} {hmc.HeadingTenths}");
        Console.WriteLine($"adxl345 {adxl.Open()} {adxl.Read()} {adxl.X} {adxl.Y} {adxl.Z}");
        Console.WriteLine($"ina226 {ina.Open()} {ina.Read()} {ina.BusMillivolts} {ina.Milliamps} {ina.Milliwatts}");
        Console.WriteLine($"max17048 {gauge.Open()} {gauge.Read()} {gauge.Millivolts} {gauge.PercentTenths}");
        Console.WriteLine($"mcp9808 {mcp.Open()} {mcp.Read()} {mcp.CelsiusHundredths}");
        Console.WriteLine($"lm75 {lm75.Open(Lm75Resolution.Half)} {lm75.Read()} {lm75.CelsiusHundredths}");
        Console.WriteLine($"sht4x {sht.Open()} {sht.Read()} {sht.CelsiusHundredths} {sht.HumidityHundredths}");
        Console.WriteLine($"bmp180 {bmp.Open()} {bmp.Read()} {bmp.CelsiusHundredths} {bmp.Pascals}");
        Console.WriteLine($"vl53l0x {tof.Open()} {tof.Read()} {tof.Valid} {tof.Millimeters}");
        Console.WriteLine($"max30102 {pulse.Open()} {pulse.Read()} {pulse.Infrared > 50000}");
        Console.WriteLine($"apds9960 {apds.Open(gestures: true)} {apds.Read()} {apds.Proximity}");
        Console.WriteLine($"tcs34725 {tcs.Open()} {tcs.Read()} {tcs.Red} {tcs.Green} {tcs.Blue}");
        // the MPR121's first reading comes once its electrodes have run (4 samples, one every 16 ms): before it, none touched
        var touchOpened = touch.Open();
        var touchedAtOnce = touch.Read();
        Timing.DelayMilliseconds(100);
        Console.WriteLine($"mpr121 {touchOpened} {touchedAtOnce} {touch.Read()}");
        Console.WriteLine($"mcp4725 {dac.Open()} {dac.Write(1241)} {dac.Read()}");
        Console.WriteLine($"pcf8575 {io.Open()} {io.Read()}");
        Console.WriteLine($"pcf8563 {Pcf8563.Open(0)} {Pcf8563.LostPower}");

        // a swipe and a pulse take time
        var swipe = Apds9960Gesture.None;
        var beats = new HeartBeat();
        for (var i = 0; i < 300; i++)
        {
            var gesture = apds.ReadGesture();
            if (gesture != Apds9960Gesture.None)
            {
                swipe = gesture;
            }

            if (pulse.Read())
            {
                beats.Add(pulse.Infrared);
            }

            Timing.DelayMilliseconds(10);
        }

        Console.WriteLine($"later {swipe} {beats.BeatsPerMinute}");
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task Each_part_says_no_before_Open_reads_at_once_after_it_and_says_no_with_nothing_or_a_stuck_device_there()
    {
        var uf2 = Build();

        var all = Lines(await Rp2040Simulator.RunAsync(uf2, 5000, Devices(
            "qmc5883l", "hmc5883l", "adxl345", "ina226", "max17048", "mcp9808", "lm75", "sht4x", "bmp180", "vl53l0x@150",
            "max30102@72", "apds9960@left", "mpr121@9", "mcp4725", "pcf8575", "pcf8563@2026-12-22T18:00:00")
            .Concat(["--i2c", "1:41=tcs34725"]).ToArray()));

        Assert.Equal("before False False False False False False False False False False False False False -1 -1", all[0]);
        foreach (var line in all.Skip(1).Take(17))
        {
            Assert.Matches(@"^[a-z0-9]+ True ", line);   // every part opened
        }

        // the models' readings (the INA226's 11980 mV, 200 mA and 2395 mW are the battery clock example's load)
        Has(all, "qmc5883l True True 1200 -900 3233");
        Has(all, "hmc5883l True True 436 -327 3233");
        Has(all, "adxl345 True True 128 -64 222");
        Has(all, "ina226 True True 11980 200 2395");
        Has(all, "max17048 True True 3850 875");         // 87.5 %, the battery clock example's
        Has(all, "mcp9808 True True 2525");
        Has(all, "sht4x True True 2500 4500");
        Has(all, "max30102 True False False");           // no sample in its FIFO yet at once: false, then the pulse below
        Has(all, "apds9960 True True 16");
        Has(all, "tcs34725 True True 1200 600 300");
        Has(all, "bmp180 True True 1500 69962");         // the standard mode's (oss 1); 69964 at oss 0, the datasheet's
        Has(all, "lm75 True True 2300");                 // 23.125 C at half a degree: 23.00
        Has(all, "vl53l0x True True True 150");
        Has(all, "mpr121 True 0 9");                     // at once none, 100 ms later electrodes 0 and 3
        Has(all, "mcp4725 True True 1241");
        Has(all, "pcf8575 True 65535");
        Has(all, "pcf8563 True False");
        Assert.Matches(@"^later Left (6[89]|7[0-6])$", all[^1]);

        // nothing on either bus: every Open says no, at once
        var none = Lines(await Rp2040Simulator.RunAsync(uf2, 5000));
        Assert.All(none.Skip(1).Take(16), line => Assert.Matches(@"^[a-z0-9]+ False ", line));
        Assert.Equal("pcf8563 False True", none[17]);
        Assert.Equal("later None 0", none[^1]);

        // a device that holds the clock: the same, and the program goes on
        var stuck = Lines(await Rp2040Simulator.RunAsync(uf2, 8000, "--i2c", "0:13=stuck"));
        Assert.All(stuck.Skip(1).Take(16), line => Assert.Matches(@"^[a-z0-9]+ False ", line));
        Assert.StartsWith("later ", stuck[^1], StringComparison.Ordinal);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task Overflows_over_current_a_halted_clock_nothing_in_reach_and_a_pin_held_low_are_seen()
    {
        var uf2 = Build();

        var run = Lines(await Rp2040Simulator.RunAsync(uf2, 5000, Devices(
            "qmc5883l@overflow", "hmc5883l@overflow", "ina226@overflow", "lm75@half", "vl53l0x@none", "max30102@180",
            "apds9960@down", "mpr121@overcurrent", "pcf8575@32768", "pcf8563@halted")));

        Has(run, "qmc5883l True False 0 0 0");           // overflowed: no reading
        Has(run, "hmc5883l True False 0 0 0");
        Has(run, "ina226 True False 0 0 0");
        Has(run, "lm75 True True 2300");
        Assert.Matches(@"^vl53l0x True True False \d+$", Line(run, "vl53l0x "));   // nothing in reach: not Valid
        Has(run, "mpr121 True 0 -1");                    // over current: stopped once it has run, no reading
        Has(run, "pcf8575 True 32767");                  // P17 held low
        Has(run, "pcf8563 True True");                   // halted: it lost its power
        Assert.Matches(@"^later Down (1[7-8]\d)$", run[^1]);
    }

    [SimulatorFact]
    [RunsLong]
    public async Task The_PCF8563s_alarm_fires_when_its_minute_comes_round_over_a_new_year()
    {
        const string Alarm = """
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
            Console.WriteLine($"open {Pcf8563.Open(0)} lost {Pcf8563.LostPower} alarm {Pcf8563.Alarm(0, 0)} fired {Pcf8563.AlarmFired()}");
            var waited = 0;
            while (!Pcf8563.AlarmFired() && waited < 30)
            {
                Timing.DelayMilliseconds(500);
                waited++;
            }

            var now = Pcf8563.Read();
            Console.WriteLine($"fired {waited > 0 && waited < 30} at {now.Year}-{now.Month}-{now.Day} {now.Hour}:{now.Minute}");
            """;
        var uf2 = PicoBuild.Build(Alarm, "Alarm", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]).Uf2;

        var lines = Lines(await Rp2040Simulator.RunAsync(uf2, 16000, "--i2c", "0:81=pcf8563@2026-12-31T23:59:55"));

        Assert.Equal("open True lost False alarm True fired False", lines[0]);
        Assert.Equal("fired True at 2027-1-1 0:0", lines[1]);
    }

    private static void Has(List<string> lines, string line) =>
        Assert.True(lines.Contains(line), $"no line \"{line}\" in:\n{string.Join("\n", lines)}");

    private static string Line(List<string> lines, string start) =>
        lines.FirstOrDefault(line => line.StartsWith(start, StringComparison.Ordinal))
        ?? throw new Xunit.Sdk.XunitException($"no line \"{start}...\" in:\n{string.Join("\n", lines)}");

    private static string[] Devices(params string[] devices) =>
        [.. devices.SelectMany(device => new[] { "--i2c", $"0:{Address(device.Split('@')[0])}={device}" })];

    // each part's default address, as the program's constructors take it (decimal: no hex in what a reader writes)
    private static int Address(string part) => part switch
    {
        "qmc5883l" => 13, "hmc5883l" => 30, "adxl345" => 83, "ina226" => 64, "max17048" => 54, "mcp9808" => 24, "lm75" => 72,
        "sht4x" => 68, "bmp180" => 119, "vl53l0x" => 41, "max30102" => 87, "apds9960" => 57, "tcs34725" => 41, "mpr121" => 90,
        "mcp4725" => 96, "pcf8575" => 32, "pcf8563" => 81,
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "not a pack A part"),
    };

    private static List<string> Lines(SimulatorRun run)
    {
        Assert.True(run.ExitCode == 0, run.ToString());
        return [.. Encoding.UTF8.GetString(run.Uart0).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
    }

    private string Build() =>
        PicoBuild.Build(AllParts, "PackA", _scratch, PicoBuild.Pico, [PicoBuild.ComponentsAssembly]).Uf2;
}

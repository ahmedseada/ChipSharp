using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' bus parts on the simulated Pico (no heap), end to end on the simulators' existing devices only
/// (tools/rp2040-sim/devices): Hc595 on the 74HC595 model over SPI0 (latch GPIO 17), a chain's nearest chip sent last,
/// and on three pins, its bits read back from the pins' log; Hc165 over SPI1 and on pins, its load before the clocks
/// (no model has a 74HC165: the data pin held high from outside, all ones); Mcp3008 on SPI1's loopback, its chip select
/// around each frame; Ds3231 on the DS1307 model (the same seven time registers; its 0x07 to 0x12 RAM standing for
/// the DS3231's alarm, control, status and temperature registers); At24c on the BMP280 model as a 24C02 (256
/// registers behind a pointer that goes up each byte); Pcf8574 on the LCD's PCF8574 backpack; Mcp23017 and Pca9685 on
/// the BMP280 model as their register files. What each sends is read from the I2C bus's log line by line.
/// </summary>
public sealed partial class BusPartsSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    public async Task Hc595_shows_a_byte_at_Q0_to_Q7_over_SPI_sends_a_chains_nearest_chip_last_and_shifts_bits_out_on_pins()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: -1, frequency: 8_000_000, mode: 0);
            var leds = new Hc595(bus: 0, latch: 17);
            leds.Write(0x81);
            Timing.DelayMilliseconds(1);
            leds.Write(3, true);
            Timing.DelayMilliseconds(1);
            leds.Write(SevenSegment.Pattern(4));
            Timing.DelayMilliseconds(1);

            // two in a chain: values[0] the nearest chip, sent last, so the model's one chip shows it
            var chain = new Hc595(bus: 0, latch: 17, count: 2);
            Span<byte> two = stackalloc byte[2];
            two[0] = 0x01;
            two[1] = 0xF0;
            chain.Write(two);
            Console.WriteLine($"{leds.Outputs:X2} {chain.Outputs:X4}");

            var slow = Hc595.Pins(data: 2, clock: 3, latch: 4);
            slow.Write(0xA5);
            slow.Write(0, false);
            Console.WriteLine($"{slow.Outputs:X2}");
            """, "Hc595Spi");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=74hc595@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("66 F001\r\nA4\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(["SPI0 mode 0, 7812500 Hz"], After(run, "SPI0 mode"));
        Assert.Equal(
            [
                // 0x81; then Q3 too, 0x89; then 4's pattern, 0x66 (B, C, F, G); then the chain's nearest byte, 0x01
                "SPI0 74HC595 Q0 high", "SPI0 74HC595 Q7 high",
                "SPI0 74HC595 Q3 high",
                "SPI0 74HC595 Q0 low", "SPI0 74HC595 Q1 high", "SPI0 74HC595 Q2 high", "SPI0 74HC595 Q3 low",
                "SPI0 74HC595 Q5 high", "SPI0 74HC595 Q6 high", "SPI0 74HC595 Q7 low",
                "SPI0 74HC595 Q0 high", "SPI0 74HC595 Q1 low", "SPI0 74HC595 Q2 low", "SPI0 74HC595 Q5 low",
                "SPI0 74HC595 Q6 low",
            ],
            After(run, "SPI0 74HC595"));

        // on pins: SER's level at each rise of SRCLK, MSB first, latched by RCLK's rise; the pins rest low
        Assert.Equal([0xA5, 0xA4], ShiftedOut(run.Pins, data: 2, clock: 3, latch: 4));
        Assert.All(new[] { 3, 4 }, pin => Assert.Equal("low", run.Pins.Last(p => p.Pin == pin).State));
    }

    [SimulatorFact]
    public async Task Hc165_loads_before_its_clocks_over_SPI_and_on_pins_and_Mcp3008_selects_the_chip_around_each_frame()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(1, sck: 10, tx: 11, rx: 12, frequency: 1_000_000, mode: 0);
            var keys = new Hc165(bus: 1, load: 14);
            Console.WriteLine(keys.Read());

            // QH held high from outside: every bit a 1, read before each clock
            var panel = Hc165.Pins(data: 5, clock: 6, load: 7, count: 2);
            Console.WriteLine($"{panel.ReadAll():X4} {Hc165.Bit(panel.ReadAll(), 15)}");

            // on the loopback a frame comes back as it went: 0 whatever the input
            var adc = new Mcp3008(bus: 1, cs: 13);
            Console.WriteLine($"{adc.Read(0)} {adc.Read(7)} {adc.ReadDifferential(1)} {adc.Millivolts(2, 3300)} {adc.Read(8)}");
            """, "Hc165Mcp3008");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "1=loopback@13", "--input", "5=high");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("0\r\nFFFF True\r\n0 0 0 0 -1\r\n", Encoding.UTF8.GetString(run.Uart0));

        // over SPI: SH/LD (GPIO 14) high, then low and high again before the bus's first transfer
        var lines = Lines(run);
        var load = lines.Select((line, index) => (line, index)).Where(l => l.line == "GPIO14 low" || l.line == "GPIO14 high")
            .ToList();
        Assert.Equal(["GPIO14 low", "GPIO14 high", "GPIO14 low", "GPIO14 high"], load.Select(l => l.line));
        Assert.True(load[3].index < lines.IndexOf("SPI1 mode 0, 992063 Hz"), string.Join("\n", lines));

        // on pins: SH/LD (GPIO 7) high and CLK (GPIO 6) low once made; then SH/LD low and high, and 16 rises of CLK,
        // for each read
        var pins = Driven(run, 6, 7).Select(p => $"{p.Pin} {p.State}").ToList();
        string[] read = ["7 low", "7 high", .. Enumerable.Repeat<string[]>(["6 high", "6 low"], 16).SelectMany(x => x)];
        Assert.Equal(["7 low", "7 high", "6 low", .. read, .. read], pins);

        // the converter's CS (GPIO 13): high once made, then low and high around each of its four frames
        string[] select = ["low", "high"];
        Assert.Equal([.. select, .. select, .. select, .. select, .. select], Driven(run, 13).Select(p => p.State));
    }

    [SimulatorFact]
    public async Task Ds3231_reads_and_sets_the_time_of_the_DS1307_model_and_its_status_alarm_and_temperature_registers()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            Console.WriteLine($"{Ds3231.Open(1)} {Ds3231.LostPower} {Ds3231.CelsiusQuarters}");
            Console.WriteLine($"{Ds3231.Read():yyyy-MM-dd HH:mm:ss dddd}");
            Timing.DelayMilliseconds(2_100);
            Console.WriteLine($"{Ds3231.Read():yyyy-MM-dd HH:mm:ss}");

            // the model is a DS1307, whose 0x08 to 0x3F are RAM: the DS3231's status (OSF and A1F set), aging and
            // temperature (25.25 C) as a DS3231 would have them
            Span<byte> registers = stackalloc byte[5];
            registers[0] = 0x0F;
            registers[1] = 0x81;
            registers[2] = 0x00;
            registers[3] = 0x19;
            registers[4] = 0x40;
            I2c.Write(1, 0x68, registers);
            Console.WriteLine($"{Ds3231.LostPower} {Ds3231.CelsiusQuarters} {Ds3231.Celsius}");
            Console.WriteLine(Ds3231.Write(new DateTime(2030, 12, 31, 23, 59, 58, 750)));
            Console.WriteLine($"{Ds3231.LostPower} {Ds3231.AlarmFired()} {Ds3231.AlarmFired()}");
            Console.WriteLine($"{Ds3231.Alarm(6, 30, 0)} {Ds3231.Alarm(24, 0, 0)}");
            Timing.DelayMilliseconds(2_500);
            Console.WriteLine($"{Ds3231.Read():yyyy-MM-dd HH:mm:ss dddd}");
            Console.WriteLine($"{Ds3231.Open(1, 0x50)} {Ds3231.Read().Ticks} {Ds3231.LostPower} {Ds3231.Write(DateTime.MinValue)}");
            """, "Ds3231Time");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 6_000, "--i2c", "1:0x68=ds1307@2026-11-27T18:00:00");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            "True False 0\r\n2026-11-27 18:00:00 Friday\r\n2026-11-27 18:00:02\r\nTrue 101 25.25\r\nTrue\r\n" +
            "False True False\r\nTrue False\r\n2031-01-01 00:00:00 Wednesday\r\nFalse 0 True False\r\n",
            Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "I2C1 0x68 write 00",                                  // Open
                "I2C1 0x68 write 0f, read 00",                         // LostPower: OSF clear
                "I2C1 0x68 write 11, read 00 00",                      // the temperature
                "I2C1 0x68 write 00, read 00 00 18 06 27 11 26",       // the seven time registers at once
                "I2C1 0x68 write 00, read 02 00 18 06 27 11 26",
                "I2C1 0x68 write 0f 81 00 19 40",
                "I2C1 0x68 write 0f, read 81",
                "I2C1 0x68 write 11, read 19 40",
                "I2C1 0x68 write 11, read 19 40",
                "I2C1 0x68 write 00 58 59 23 03 31 12 30",             // Write: 24-hour form, Tuesday is 3
                "I2C1 0x68 write 0f, read 81", "I2C1 0x68 write 0f 01",    // OSF cleared, A1F kept
                "I2C1 0x68 write 0f, read 01",                         // LostPower
                "I2C1 0x68 write 0f, read 01", "I2C1 0x68 write 0f, read 01", "I2C1 0x68 write 0f 00",   // AlarmFired: A1F
                "I2C1 0x68 write 0f, read 00",
                "I2C1 0x68 write 07 00 30 06 80",                      // alarm 1: 06:30:00, A1M4 only (any day)
                "I2C1 0x68 write 0e, read 00", "I2C1 0x68 write 0e 05",    // INTCN and A1IE
                "I2C1 0x68 write 0f, read 00", "I2C1 0x68 write 0f 00",    // A1F cleared
                "I2C1 0x68 write 00, read 00 00 00 04 01 01 31",
            ],
            After(run, "I2C1 0x68"));
        Assert.Contains("DS1307 0x68 set to 2030-12-31 23:59:58 (Tuesday, day 3), running", Lines(run));
        Assert.Equal(["I2C1 0x50 write: no answer"], After(run, "I2C1 0x50"));
    }

    [SimulatorFact]
    public async Task At24c_writes_a_24C02_a_page_at_a_time_reads_it_back_and_a_larger_part_takes_two_address_bytes()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var memory = new At24c(bus: 1, address: 0x50, size: 256);   // a 24C02: the BMP280 model's registers
            Span<byte> data = stackalloc byte[20];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)('A' + i);
            }

            Console.WriteLine($"{memory.Open()} {memory.Write(0x10, data)}");
            Span<byte> back = stackalloc byte[20];
            Console.WriteLine(memory.Read(0x10, back));
            for (var i = 0; i < back.Length; i++)
            {
                Console.Write((char)back[i]);
            }

            Console.WriteLine();
            Console.WriteLine($"{memory.Write(0x40, 0x5A)} {memory.Read(0x40)} {memory.Read(0x100)} {memory.Write(250, data)}");
            var large = new At24c(bus: 1, address: 0x50, size: 4096);   // an AT24C32: the address in two bytes
            Console.WriteLine(large.Write(0x0010, data[..2]));
            var missing = new At24c(bus: 1, address: 0x51, size: 256);
            Console.WriteLine($"{missing.Open()} {missing.Read(0)} {missing.Write(0, 1)}");
            """, "At24c");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--i2c", "1:0x50=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True True\r\nTrue\r\nABCDEFGHIJKLMNOPQRST\r\nTrue 90 -1 False\r\nTrue\r\nFalse -1 False\r\n",
            Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "I2C1 0x50 read 00",                                   // Open: a probe
                "I2C1 0x50 write 10 41 42 43 44 45 46 47 48",          // 8 bytes to the page's end at 0x17
                "I2C1 0x50 read 00",                                   // stored: it answers
                "I2C1 0x50 write 18 49 4a 4b 4c 4d 4e 4f 50",
                "I2C1 0x50 read 00",
                "I2C1 0x50 write 20 51 52 53 54",                      // the last 4
                "I2C1 0x50 read 00",
                "I2C1 0x50 write 10, read 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f 50 51 52 53 54",
                "I2C1 0x50 write 40 5a", "I2C1 0x50 read 00",
                "I2C1 0x50 write 40, read 5a",
                "I2C1 0x50 write 00 10 41 42", "I2C1 0x50 read 00",   // two address bytes, high first
            ],
            After(run, "I2C1 0x50"));
        Assert.Equal(["I2C1 0x51 read: no answer", "I2C1 0x51 write: no answer", "I2C1 0x51 write: no answer"],
            After(run, "I2C1 0x51"));
    }

    [SimulatorFact]
    public async Task Pcf8574_writes_its_pins_as_one_byte_to_an_LCD_backpacks_PCF8574_and_a_missing_one_says_false()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 100_000);
            var port = new Pcf8574(bus: 1, address: 0x27);
            Console.WriteLine($"{port.Open()} {port.Write(0xF0)} {port.Write(0, true)} {port.Write(7, false)} {port.Write(8, true)}");
            Console.WriteLine($"{port.Outputs:X2} {port.Read():X2} {port.Read(0)} {port.Read(7)}");
            var missing = new Pcf8574(bus: 1, address: 0x20);
            Console.WriteLine($"{missing.Open()} {missing.Read()} {missing.Write(3, true)}");
            """, "Pcf8574");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--i2c", "1:0x27=lcd1602");

        Assert.True(run.ExitCode == 0, run.ToString());

        // the backpack's port reads back as written
        Assert.Equal("True True True True False\r\n71 71 True False\r\nFalse -1 False\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            ["I2C1 0x27 write ff", "I2C1 0x27 write f0", "I2C1 0x27 write f1", "I2C1 0x27 write 71", "I2C1 0x27 read 71",
                "I2C1 0x27 read 71", "I2C1 0x27 read 71"],
            After(run, "I2C1 0x27"));
        Assert.Equal(["I2C1 0x20 write: no answer", "I2C1 0x20 read: no answer", "I2C1 0x20 write: no answer"],
            After(run, "I2C1 0x20"));
    }

    [SimulatorFact]
    public async Task Mcp23017_and_Pca9685_write_their_registers_on_the_BMP280_model_as_a_register_file()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var pins = new Mcp23017(bus: 1, address: 0x20);
            Console.WriteLine(pins.Open());
            Console.WriteLine($"{pins.Output(0)} {pins.Write(0, true)} {pins.Input(8, pullUp: true)} {pins.Input(15)}");

            // GPIOA and GPIOB, as the pins' levels would be, through the register file
            Span<byte> levels = stackalloc byte[3];
            levels[0] = 0x12;
            levels[1] = 0x34;
            levels[2] = 0x02;
            I2c.Write(1, 0x20, levels);
            Console.WriteLine($"{pins.ReadPorts():X4} {pins.Read(2)} {pins.Read(9)} {pins.Read(8)}");
            Console.WriteLine($"{pins.WatchChanges(0x0100)} {pins.Changed()} {pins.WritePorts(0xA55A)}");

            var servos = new Pca9685(bus: 1);
            Console.WriteLine(servos.Open(50));
            Console.WriteLine($"{servos.Pulse(0, 1500)} {servos.Duty(15, 4096)} {servos.Off(1)} {servos.Duty(16, 1)}");
            Console.WriteLine(new Pca9685(bus: 1, address: 0x41).Open());
            """, "Expanders");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--i2c", "1:0x20=bmp280", "--i2c", "1:0x40=bmp280");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True\r\nTrue True True False\r\n0234 True True False\r\nTrue 0 True\r\nTrue\r\nTrue True True False\r\nFalse\r\n",
            Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "I2C1 0x20 write 0a 00",                               // Open: IOCON 0, then IODIR to GPPU, then OLAT
                "I2C1 0x20 write 00 ff ff 00 00 00 00 00 00 00 00 00 00 00 00",
                "I2C1 0x20 write 14 00 00",
                "I2C1 0x20 write 00 fe",                               // Output(0): IODIRA
                "I2C1 0x20 write 14 01",                               // Write(0, true): OLATA
                "I2C1 0x20 write 0d 01", "I2C1 0x20 write 01 ff",     // Input(8, pullUp): GPPUB, IODIRB
                "I2C1 0x20 write 12 34 02",
                "I2C1 0x20 write 12, read 34 02",                      // ReadPorts
                "I2C1 0x20 write 12, read 34", "I2C1 0x20 write 13, read 02", "I2C1 0x20 write 13, read 02",
                "I2C1 0x20 write 08 00 00", "I2C1 0x20 write 0a 40", "I2C1 0x20 write 04 00 01",   // INTCON, MIRROR, GPINTEN
                "I2C1 0x20 write 0e, read 00 00 00 00",                // INTF and INTCAP
                "I2C1 0x20 write 14 5a a5",
            ],
            After(run, "I2C1 0x20"));
        Assert.Equal(
            [
                "I2C1 0x40 write 00 30", "I2C1 0x40 write 01 04",     // asleep, AI, no ALLCALL; totem pole
                "I2C1 0x40 write fe 79",                               // PRE_SCALE 121: 50 Hz
                "I2C1 0x40 write 00 20", "I2C1 0x40 write 00 a0",     // awake; 500 us later, RESTART
                "I2C1 0x40 write 06 00 00 33 01",                      // channel 0: off at 307, 1500 us
                "I2C1 0x40 write 42 00 10 00 00",                      // channel 15: always on
                "I2C1 0x40 write 0a 00 00 00 10",                      // channel 1: always off
            ],
            After(run, "I2C1 0x40"));
        var awake = Time(run, "I2C1 0x40 write 00 20");
        Assert.True(Time(run, "I2C1 0x40 write 00 a0") - awake >= 0.5, run.Output);
        Assert.Equal(["I2C1 0x41 write: no answer"], After(run, "I2C1 0x41"));
    }

    /// <summary>
    /// The bytes shifted out bit by bit on <paramref name="data"/> and <paramref name="clock"/>: the level of the data
    /// pin at each rise of the clock, eight to a byte, MSB first, each byte ended by a rise of <paramref name="latch"/>.
    /// </summary>
    internal static List<int> ShiftedOut(IEnumerable<(string Pin, string State)> changes, string data, string clock, string latch)
    {
        var bytes = new List<int>();
        var level = false;
        var value = 0;
        var bits = 0;
        foreach (var (pin, state) in changes)
        {
            if (pin == data)
            {
                level = state == "high";
            }
            else if (pin == clock && state == "high")
            {
                value = (value << 1) | (level ? 1 : 0);
                bits++;
            }
            else if (pin == latch && state == "high")
            {
                Assert.Equal(8, bits);
                bytes.Add(value & 0xFF);
                value = 0;
                bits = 0;
            }
        }

        return bytes;
    }

    private static List<int> ShiftedOut(IReadOnlyList<PinChange> pins, int data, int clock, int latch) =>
        ShiftedOut(pins.Select(p => (p.Pin.ToString(CultureInfo.InvariantCulture), p.State)),
            data.ToString(CultureInfo.InvariantCulture), clock.ToString(CultureInfo.InvariantCulture),
            latch.ToString(CultureInfo.InvariantCulture));

    /// <summary>The changes of <paramref name="pins"/> while the program drove them (high and low), in order.</summary>
    private static IEnumerable<PinChange> Driven(SimulatorRun run, params int[] pins) =>
        run.Pins.Where(p => pins.Contains(p.Pin) && p.State is "low" or "high");

    /// <summary>What the run printed, each line without its time.</summary>
    private static List<string> Lines(SimulatorRun run) =>
        [.. run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success).Select(m => m.Groups[2].Value)];

    /// <summary>The lines that start with <paramref name="prefix"/>, without their times.</summary>
    private static List<string> After(SimulatorRun run, string prefix) =>
        [.. Lines(run).Where(line => line.StartsWith(prefix, StringComparison.Ordinal))];

    /// <summary>When (simulated milliseconds) the first line that is <paramref name="text"/> was printed.</summary>
    private static double Time(SimulatorRun run, string text) =>
        run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success && m.Groups[2].Value == text)
            .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).First();

    [GeneratedRegex(@"^\[\s*([0-9.]+) ms\] (.+)$")]
    private static partial Regex TimedLine();

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);
}

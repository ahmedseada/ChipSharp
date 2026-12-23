using System.Globalization;
using System.Text;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp8266;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// The D1 Mini's programs, built as chipsharp build builds them (the flash image, Name.bin), run in chipsim's esp8266
/// (<see cref="Esp8266Chip"/>, from the SDKs' and esptool's facts): the start-up (the reset handler in IRAM stops the
/// watchdog the ROM leaves running, which would reset the chip at 1 s, and turns the flash's cache on with the ROM's
/// Cache_Read_Enable before any code in the flash runs; VECBASE at the program's vectors), the console on UART0 at 115200
/// baud both ways (UTF-8 in), the delays and the clock on CCOUNT, the timer event at its times, the pin event, PWM in
/// software on FRC1 at its frequency and duty, Pin.PulseIn, the failure stop with .NET's message; and each example as its
/// README runs it. Not checked against a real board: none has been tried.
/// </summary>
public sealed class Esp8266ChipsimTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [XtensaFact]
    public void The_start_up_stops_the_watchdog_turns_the_cache_on_and_runs_the_program_from_the_flash()
    {
        var bin = Build("Start", "Pin.Output(2);\nwhile (true)\n{\n    Pin.Toggle(2);\n    Timing.DelayMilliseconds(250);\n}");

        Esp8266Chip? chip = null;
        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = bin, Milliseconds = 2600 }, setUp: c => chip = (Esp8266Chip)c);

        // past the watchdog's 1 s, which the start-up stopped; the cache on, VECBASE the program's IRAM vectors
        Assert.Equal(0, run.ExitCode);
        Assert.True(chip!.CacheOn);
        Assert.Equal(0x40100000u, chip.Cpu.Vecbase);
        var changes = run.Pins.Where(p => p.Pin == "GPIO2").Select(p => p.Milliseconds).ToList();
        Assert.Equal(12, changes.Count);
        for (var i = 2; i < changes.Count; i++)
        {
            Assert.InRange(changes[i] - changes[i - 1], 250.0, 250.1);
        }
    }

    [XtensaFact]
    public void The_console_says_and_reads_at_115200_baud_and_the_clock_counts_the_delays()
    {
        var bin = Build("Console", """
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Timing.DelayMicroseconds(1500);
            Timing.DelayMilliseconds(20);
            var micros = watch.ElapsedTicks;
            Console.WriteLine(micros >= 21500 && micros < 21600 ? "delays ok" : "delays " + micros);
            Console.WriteLine("Name?");
            var name = Console.ReadLine();
            Console.WriteLine("Hello, " + name + " (" + name!.Length + ")");
            """);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp8266",
            Image = bin,
            Milliseconds = 200,
            Sends = [new SerialSend(Encoding.UTF8.GetBytes("Zoë €\n"), 60)],
        });

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("delays ok\r\nName?\r\nHello, Zoë € (5)\r\n", Encoding.UTF8.GetString(run.Serial));
        Assert.Contains(run.Lines, line => line.Contains("UART0 baud 115299", StringComparison.Ordinal));
        Assert.Contains(run.Lines, line => line.Contains("the program has finished", StringComparison.Ordinal));
    }

    [XtensaFact]
    public void The_timer_event_comes_at_its_times_and_the_pin_event_at_each_watched_change()
    {
        var bin = Build("Events", """
            Pin.Output(12);
            Pin.Output(13);
            Pin.Input(14, Pull.Up);
            Pin.WatchFalling(14);
            Timing.EveryMicroseconds(2000);
            Timing.DelayMilliseconds(30);
            Timing.Stop();
            Pin.Unwatch(14);
            Console.WriteLine("ticks " + Program.Ticks + ", presses " + Program.Presses);

            partial class Program
            {
                public static volatile int Ticks, Presses;

                [Interrupt(Event.Timer)]
                static void Tick() { Ticks++; Pin.Toggle(12); }

                [Interrupt(Event.Pin)]
                static void Pressed() { Presses++; Pin.Toggle(13); }
            }
            """);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp8266",
            Image = bin,
            Milliseconds = 100,
            Inputs = [new PinInput("GPIO14", false, 5), new PinInput("GPIO14", true, 7), new PinInput("GPIO14", false, 9),
                new PinInput("GPIO14", true, 11)],
        });

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("ticks 15, presses 2\r\n", Encoding.UTF8.GetString(run.Serial));
        var ticks = run.Pins.Where(p => p.Pin == "GPIO12").Select(p => p.Milliseconds).Skip(1).ToList();
        for (var i = 1; i < ticks.Count; i++)
        {
            Assert.InRange(ticks[i] - ticks[i - 1], 1.99, 2.01);
        }

        var presses = run.Pins.Where(p => p.Pin == "GPIO13").Select(p => p.Milliseconds).Skip(1).ToList();
        Assert.Equal(2, presses.Count);
        Assert.InRange(presses[0], 5.0, 5.05);
        Assert.InRange(presses[1], 9.0, 9.05);
    }

    [XtensaFact]
    public void Pwm_in_software_makes_its_frequency_and_duty_and_PulseIn_times_a_pulse()
    {
        var bin = Build("Pwm", """
            Pwm.Output(15, 500);
            Pwm.Duty(15, 0.25);
            Timing.DelayMilliseconds(20);
            Pwm.Stop(15);
            Pin.Input(5);
            Console.WriteLine("pulse " + Pin.PulseIn(5, true, 100000));
            """);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp8266",
            Image = bin,
            Milliseconds = 100,
            Inputs = [new PinInput("GPIO5", true, 30), new PinInput("GPIO5", false, 30.75)],
        });

        Assert.Equal(0, run.ExitCode);
        // 500 Hz: a rising edge every 2 ms, high 0.5 ms, from the second period on (the first starts at the next period)
        var edges = run.Pins.Where(p => p.Pin == "GPIO15" && p.Milliseconds < 20).ToList();
        var rises = edges.Where(p => p.State == "high").Select(p => p.Milliseconds).ToList();
        var falls = edges.Where(p => p.State == "low").Select(p => p.Milliseconds).Skip(1).ToList();
        Assert.True(rises.Count >= 8, string.Join(", ", edges));
        for (var i = 1; i < rises.Count; i++)
        {
            Assert.InRange(rises[i] - rises[i - 1], 1.99, 2.01);
            Assert.InRange(falls[i - 1] - rises[i - 1], 0.49, 0.51);
        }

        var said = Encoding.UTF8.GetString(run.Serial);
        var pulse = int.Parse(said.Split(' ')[1].Trim(), CultureInfo.InvariantCulture);
        Assert.InRange(pulse, 745, 755);
    }

    [XtensaFact]
    public void A_failure_says_dotnets_message_on_UART0_and_stops_at_the_breakpoint()
    {
        var bin = Build("Fails", """
            var numbers = new int[2];
            Console.WriteLine("before");
            numbers[Program.Index] = 1;

            partial class Program
            {
                public static int Index = 2;
            }
            """);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = bin, Milliseconds = 100 });

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("before\r\nUnhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array.\r\n",
            Encoding.UTF8.GetString(run.Serial));
        Assert.Contains(run.Lines, line => line.Contains("BREAK 1, 15", StringComparison.Ordinal));
    }

    [Fact]
    public void The_LX106_has_the_call0_core_and_none_of_the_options_it_does_not_configure()
    {
        var lx106 = ChipSharp.Simulators.Xtensa.XtensaIsa.Lx106;
        var ops = lx106.Patterns.Select(p => p.Op).ToHashSet();
        var esp32 = ChipSharp.Simulators.Xtensa.XtensaIsa.Esp32.Patterns.Select(p => p.Op).ToHashSet();

        foreach (var op in new[] { ChipSharp.Simulators.Xtensa.XtensaOp.Call0, ChipSharp.Simulators.Xtensa.XtensaOp.Callx0,
            ChipSharp.Simulators.Xtensa.XtensaOp.Ret, ChipSharp.Simulators.Xtensa.XtensaOp.Mull, ChipSharp.Simulators.Xtensa.XtensaOp.Mul16u,
            ChipSharp.Simulators.Xtensa.XtensaOp.Nsau, ChipSharp.Simulators.Xtensa.XtensaOp.Waiti, ChipSharp.Simulators.Xtensa.XtensaOp.Rfe })
        {
            Assert.Contains(op, ops);
        }

        foreach (var op in new[] { ChipSharp.Simulators.Xtensa.XtensaOp.Entry, ChipSharp.Simulators.Xtensa.XtensaOp.Retw,
            ChipSharp.Simulators.Xtensa.XtensaOp.Call8, ChipSharp.Simulators.Xtensa.XtensaOp.Loop, ChipSharp.Simulators.Xtensa.XtensaOp.Quos,
            ChipSharp.Simulators.Xtensa.XtensaOp.Muluh, ChipSharp.Simulators.Xtensa.XtensaOp.Min, ChipSharp.Simulators.Xtensa.XtensaOp.Sext,
            ChipSharp.Simulators.Xtensa.XtensaOp.AddS, ChipSharp.Simulators.Xtensa.XtensaOp.S32c1i })
        {
            Assert.Contains(op, esp32);
            Assert.DoesNotContain(op, ops);
        }

        // WINDOWBASE, LCOUNT, CPENABLE and THREADPTR are not the LX106's; CCOMPARE0, VECBASE, EXCSAVE1 are
        Assert.False(lx106.CanRead(72) || lx106.CanRead(2) || lx106.CanRead(224) || lx106.CanReadUser(231));
        Assert.True(lx106.CanRead(240) && lx106.CanWrite(231) && lx106.CanExchange(209) && !lx106.CanRead(241));
        Assert.Equal((0x50u, 0x30u, 0x70u, 0x10u, 0x20u), (ChipSharp.Simulators.Xtensa.XtensaCore.Lx106.UserVectorOffset,
            ChipSharp.Simulators.Xtensa.XtensaCore.Lx106.KernelVectorOffset, ChipSharp.Simulators.Xtensa.XtensaCore.Lx106.DoubleVectorOffset,
            ChipSharp.Simulators.Xtensa.XtensaCore.Lx106.LevelVectorOffset(2), ChipSharp.Simulators.Xtensa.XtensaCore.Lx106.LevelVectorOffset(3)));
    }

    [XtensaFact]
    public void Code_in_the_flash_does_not_run_before_the_cache_is_on()
    {
        // the QEMU build has the call0 start-up without the ESP8266's first steps: nothing turns the cache on
        var elf = Esp8266Programs.BuildForQemu("System.Console.WriteLine(1);", "NoCache", _scratch);

        var run = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = elf, Milliseconds = 10 });

        Assert.Equal(3, run.ExitCode);
        Assert.Contains(run.Lines, line => line.Contains("before its cache is on", StringComparison.Ordinal));
    }

    public static TheoryData<string> Examples => new(Directory.GetDirectories(Repository.Examples, "d1mini-*")
        .Select(folder => Path.GetFileName(folder)).Order(StringComparer.Ordinal));

    [XtensaTheory]
    [MemberData(nameof(Examples))]
    public async Task An_example_runs_as_its_README_says(string example)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "d1-mini", "-o", Path.Combine(_scratch, "d1-mini"));
        Assert.True(exitCode == 0, error);
        var bin = Path.Combine(_scratch, "d1-mini", Path.GetFileNameWithoutExtension(project) + ".bin");

        // the README's chipsim command, its options on the image the build wrote
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, example, "README.md"));
        var command = readme.Split('\n').Select(line => line.Trim()).First(line => line.StartsWith("chipsim esp8266 ", StringComparison.Ordinal));
        // a flash file the README names goes to this test's own folder, so every run starts from a new flash
        var arguments = Arguments(command)[3..].Select(a => a == "boots.bin" ? Path.Combine(_scratch, a) : a).ToArray();
        var run = Simulation.Run(SimulationOptions.Parse("esp8266", [bin, .. arguments]));
        var said = Encoding.UTF8.GetString(run.Serial);

        Assert.True(run.ExitCode == 0, run.ToString());
        switch (example)
        {
            case "d1mini-blink":
                Assert.Equal([0.5, 0.5], Gaps(run, "GPIO2").Skip(1).Take(2).Select(g => Math.Round(g, 1)));
                break;
            case "d1mini-button":
                Assert.Equal(3, run.Pins.Count(p => p.Pin == "GPIO2"));
                break;
            case "d1mini-serial":
                Assert.Contains("LED blinking every 200 ms", said);
                Assert.Contains("you said: hello world", said);
                Assert.Contains("LED off, 6 commands", said);
                break;
            case "d1mini-timer-blink":
                Assert.Contains("uptime 3 s (Stopwatch), 3 s (DateTime), 6 toggles", said);
                break;
            case "d1mini-classes":
                Assert.Contains("turn 1 : green cut short", said);
                Assert.Contains("turn 2   signal: green 4", said);
                break;
            case "d1mini-pwm-fade":
                FadesInSoftwarePwm(run);
                break;
            case "d1mini-lcd-clock":
                // chipsim's LCD plugs into an I2C controller, and the ESP8266's bus is software: nobody answers its address
                Assert.Equal("No LCD answers at address 39: check its wiring.\r\n", said);
                Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
                Assert.Contains(run.Pins, p => p is { Pin: "GPIO5", State: "input pull-up" });
                Assert.Contains(run.Pins, p => p is { Pin: "GPIO4", State: "input pull-up" });
                break;
            case "d1mini-spi-shift-register":
                ShiftsEachDigitOutInSoftwareSpi(run, said);
                break;
            case "d1mini-storage":
                // the first boot of a new flash: Settings sets up its first sector (one erase, 45 ms here), then the count
                Assert.Equal("boot 1\r\nkept in the flash's storage area (4016 KB): press RST to count again\r\n", said);
                Assert.InRange(run.Times("UART0: boot 1").Single(), Esp8266Chip.SectorEraseMilliseconds, 60);
                break;
            default:
                Assert.Fail($"{example} has no expectation here");
                break;
        }
    }

    /// <summary>
    /// d1mini-storage's second boot through chipsim's API (the README does it with --flash-file, which
    /// Esp8266StorageTests checks): the flash the first run left, image and all, is booted again, as
    /// Settings_keeps_its_values_from_one_run_to_the_next does: boot 1, then boot 2, with no erase the second time.
    /// </summary>
    [XtensaFact]
    public async Task The_storage_example_counts_boot_2_on_the_flash_its_first_boot_left()
    {
        var project = ExampleProjects.Project("d1mini-storage");
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var (exitCode, _, error) = await ChipSharpCli.RunAsync("build", dll, "-t", "d1-mini", "-o", Path.Combine(_scratch, "d1-mini"));
        Assert.True(exitCode == 0, error);
        var bin = Path.Combine(_scratch, "d1-mini", Path.GetFileNameWithoutExtension(project) + ".bin");

        Esp8266Chip? chip = null;
        var first = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = bin, Milliseconds = 500 }, setUp: c => chip = (Esp8266Chip)c);
        var again = Path.Combine(_scratch, "D1MiniStorageAgain.bin");
        File.WriteAllBytes(again, chip!.Flash);
        var second = Simulation.Run(new SimulationOptions { Chip = "esp8266", Image = again, Milliseconds = 500 });

        Assert.True(first.ExitCode == 0, first.ToString());
        Assert.Equal("boot 1\r\nkept in the flash's storage area (4016 KB): press RST to count again\r\n", Encoding.UTF8.GetString(first.Serial));
        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.Equal("boot 2\r\nkept in the flash's storage area (4016 KB): press RST to count again\r\n", Encoding.UTF8.GetString(second.Serial));
        Assert.InRange(second.Times("UART0: boot 2").Single(), 0, Esp8266Chip.SectorEraseMilliseconds);
    }

    /// <summary>
    /// d1mini-pwm-fade's 2.1 s on GPIO2 (software PWM on FRC1 at 1 kHz): low until the first step at 20 ms, then each
    /// period's high 20 us longer every 20 ms, 980 us at 1 s, the whole period for the next 20 ms (pulse 1000: steady high),
    /// shrinking again to 20 us at 2 s, low for 20 ms (pulse 0), and growing again, 80 us at 2.1 s.
    /// </summary>
    private static void FadesInSoftwarePwm(SimulationResult run)
    {
        var levels = run.Pins.Where(p => p.Pin == "GPIO2" && p.State is "high" or "low").ToList();
        Assert.Equal("low", levels[0].State);
        Assert.True(levels.Count > 4000, $"{levels.Count} changes of GPIO2");
        var highs = levels.Zip(levels.Skip(1)).Where(pair => pair.First.State == "high" && pair.Second.State == "low")
            .Select(pair => (At: pair.First.Milliseconds, Microseconds: (pair.Second.Milliseconds - pair.First.Milliseconds) * 1000))
            .ToList();
        double Pulse(double at) => highs.Single(high => Math.Abs(high.At - at) < 0.5).Microseconds;

        Assert.InRange(highs[0].At, 21.1, 21.3);
        Assert.InRange(highs[0].Microseconds, 19, 22);
        foreach (var (at, pulse) in new[] { (41.18, 40), (61.18, 60), (500.18, 480), (1001.18, 980), (1500.18, 520), (1981.18, 40),
            (2001.18, 20), (2099.18, 80) })
        {
            Assert.InRange(Pulse(at), pulse - 1.5, pulse + 1.5);
        }

        // the whole period at the top (high from 1002.2 ms for 21 ms) and nothing at the bottom (low from 2001.2 ms for 21 ms)
        var top = highs.Single(high => high.Microseconds > 1000);
        Assert.InRange(top.At, 1001.5, 1003);
        Assert.InRange(top.Microseconds, 20_000, 21_500);
        var rises = highs.Select(high => high.At).ToList();
        Assert.Single(rises.Zip(rises.Skip(1)), pair => pair.Second - pair.First is > 20 and < 22.5 && pair.First > 2000);
        Assert.All(rises.Zip(rises.Skip(1)).Where(pair => pair.Second - pair.First < 2), pair => Assert.InRange(pair.Second - pair.First, 0.99, 1.01));
    }

    /// <summary>
    /// d1mini-spi-shift-register's 1.1 s: the software SPI (mode 0, MSB first) clocks each digit's byte out on GPIO14 (SCK)
    /// with its bits on GPIO13 (MOSI), eight rises a byte, then pulses the latch on GPIO12 once; the bytes are the digits'
    /// segments, 0, 1 and 2, the console saying each just after, half a second apart.
    /// </summary>
    private static void ShiftsEachDigitOutInSoftwareSpi(SimulationResult run, string said)
    {
        Assert.Equal("digit 0\r\ndigit 1\r\ndigit 2\r\n", said);
        var bytes = new List<int>();
        var mosi = false;
        var bits = 0;
        var count = 0;
        foreach (var change in run.Pins.Where(p => p.State is "high" or "low"))
        {
            var high = change.State == "high";
            switch (change.Pin)
            {
                case "GPIO13":
                    mosi = high;
                    break;
                case "GPIO14" when high:
                    bits = (bits << 1) | (mosi ? 1 : 0);
                    count++;
                    break;
                case "GPIO12" when high:
                    Assert.Equal(8, count);
                    bytes.Add(bits & 0xFF);
                    (bits, count) = (0, 0);
                    break;
            }
        }

        Assert.Equal(XtensaExamples.DigitSegments.Take(3), bytes);
        var times = run.Times("UART0: digit");
        Assert.All(times.Zip(new[] { 0.0, 500.0, 1000.0 }), pair => Assert.InRange(pair.First - pair.Second, 0.5, 1.5));
    }

    /// <summary>The seconds between a pin's changes.</summary>
    private static IEnumerable<double> Gaps(SimulationResult run, string pin)
    {
        var times = run.Pins.Where(p => p.Pin == pin).Select(p => p.Milliseconds / 1000).ToList();
        return times.Zip(times.Skip(1), (a, b) => b - a);
    }

    /// <summary>A command line split as a shell splits it: by spaces, with "..." kept together.</summary>
    private static string[] Arguments(string line)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == ' ' && !quoted)
            {
                if (current.Length > 0)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            parts.Add(current.ToString());
        }

        return [.. parts];
    }

    /// <summary>A program of <paramref name="statements"/> built for the D1 Mini as chipsharp build builds it; its flash image.</summary>
    private string Build(string name, string statements)
    {
        var source = "using System;\nusing ChipSharp.Hardware;\n\n" + statements;
        var dll = Path.Combine(_scratch, name + ".dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "d1-mini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, name),
        }).OutputPath;
    }
}

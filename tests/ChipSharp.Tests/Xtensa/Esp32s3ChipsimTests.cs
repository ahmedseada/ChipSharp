using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-S3's runtime (wave 1) in chipsim's esp32s3, for what Espressif's QEMU does not model
/// (<see cref="Esp32s3QemuTests"/>): the pins of the GPIO block's second bank (GPIO 32-48) with their pulls and edge
/// interrupts, the CPU's clock (the times stay the same whatever it is; a busy loop goes as fast as it), and Console.Read
/// from UART0 as well as from the USB Serial/JTAG port. The conformance suite runs the rest on esp32s3-devkitc (its slot,
/// EspXtensaChipSimulator: pins, pulls, events, delays, the clock, the console). Programs built as chipsharp build builds
/// them, run from the ROM's hand-off.
/// </summary>
public sealed partial class Esp32s3ChipsimTests : IDisposable
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    private string Build(string source, string name)
    {
        var dll = Path.Combine(_scratch, "dll", name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = ShippedTargets,
            OutputFolder = Path.Combine(_scratch, name),
        }).FlashPath;
    }

    [XtensaFact]
    public void Pins_of_the_second_bank_drive_read_with_pulls_and_their_edges_run_the_pin_event()
    {
        var image = Build("""
            using System;
            using ChipSharp.Hardware;

            Pin.Output(38);
            Pin.Output(47);
            Pin.Input(41, Pull.Up);
            Pin.Input(42, Pull.Down);
            Pin.WatchFalling(41);
            Pin.Write(38, true);
            Timing.DelayMilliseconds(5);
            Pin.Toggle(47);
            Console.WriteLine($"41 {Pin.Read(41)}, 42 {Pin.Read(42)}, 38 {Pin.Read(38)}");
            Timing.DelayMilliseconds(20);
            Console.WriteLine($"edges {Program.edges}, 41 {Pin.Read(41)}");
            Pin.Unwatch(41);
            Timing.DelayMilliseconds(20);
            Console.WriteLine($"edges {Program.edges}");
            Pin.Write(38, false);

            partial class Program
            {
                public static volatile int edges;

                [Interrupt(Event.Pin)]
                static void Edge() => edges++;
            }
            """, "S3Bank1");

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp32s3",
            Image = image,
            Milliseconds = 200,
            // 41 pulled low at 10 ms (a falling edge), high and low again after Unwatch
            Inputs = [new PinInput("GPIO41", false, 10), new PinInput("GPIO41", true, 30), new PinInput("GPIO41", false, 35)],
        });

        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.Equal("41 True, 42 False, 38 True\r\nedges 1, 41 False\r\nedges 1\r\n", Encoding.UTF8.GetString(run.SerialOf("USB")));
        string Changes(string pin) => string.Join(" ", run.Pins.Where(p => p.Pin == pin).Select(p => p.State));
        Assert.Equal("low high low", Changes("GPIO38"));
        Assert.Equal("low high", Changes("GPIO47"));
    }

    /// <summary>
    /// The program of <see cref="Esp32s3QemuTests"/>'s timing, without its seconds, with the CPU first put where
    /// <paramref name="clock"/> says: as the ROM leaves it (the crystal, 40 MHz), or on the PLL as ESP-IDF's bootloader
    /// leaves it (80 MHz: SYSTEM_CPU_PER_CONF's CPUPERIOD_SEL 0, then SYSCLK_CONF's SOC_CLK_SEL 1, the order of ESP-IDF's
    /// rtc_clk_cpu_freq_set_config), or at its fastest (240 MHz: the 480 MHz PLL, CPUPERIOD_SEL 2).
    /// </summary>
    private static string TimingProgram(int clock) => $$"""
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        if ({{clock}} != 40)
        {
            Registers.Write(0x600C0010, {{(clock == 240 ? "0x6u" : "0x4u")}}); // SYSTEM_CPU_PER_CONF: the 480 MHz PLL, the CPU's period
            Registers.Write(0x600C0060, 1u << 10);                        // SYSTEM_SYSCLK_CONF: SOC_CLK_SEL, the PLL
        }

        var start = Stopwatch.GetTimestamp();
        Timing.DelayMilliseconds(250);
        var afterMilliseconds = Stopwatch.GetTimestamp();
        Timing.DelayMicroseconds(1500);
        var afterMicroseconds = Stopwatch.GetTimestamp();
        var date = DateTime.UtcNow;
        Timing.DelayMilliseconds(100);
        var dateSpan = DateTime.UtcNow - date;
        var timerStart = Stopwatch.GetTimestamp();
        Timing.EveryMilliseconds(20);
        while (Program.ticks < 10)
        {
        }

        var timerEnd = Stopwatch.GetTimestamp();
        Timing.Stop();
        long loops = 0;
        var loopStart = Stopwatch.GetTimestamp();
        while (Stopwatch.GetTimestamp() - loopStart < 50000)
        {
            loops++;
        }

        Console.WriteLine($"delay 250 ms: {afterMilliseconds - start} us");
        Console.WriteLine($"delay 1500 us: {afterMicroseconds - afterMilliseconds} us");
        Console.WriteLine($"DateTime over 100 ms: {dateSpan.Ticks / 10} us");
        Console.WriteLine($"timer 10 x 20 ms: {timerEnd - timerStart} us");
        Console.WriteLine($"loops in 50 ms: {loops}");

        partial class Program
        {
            public static volatile int ticks;

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;
        }
        """;

    [XtensaFact]
    public void The_times_are_the_same_whatever_the_CPUs_clock_and_a_busy_loop_goes_as_fast_as_the_CPU()
    {
        var loops = new Dictionary<int, long>();
        foreach (var clock in (int[])[40, 80, 240])
        {
            var run = Simulation.Run(new SimulationOptions
            {
                Chip = "esp32s3",
                Image = Build(TimingProgram(clock), "S3Clock" + clock.ToString(CultureInfo.InvariantCulture)),
                Milliseconds = 2000,
            });
            var text = Encoding.UTF8.GetString(run.SerialOf("USB"));
            Assert.True(run.ExitCode == 0, $"{clock} MHz: {run}");
            string[] changed = clock == 40 ? [] : [$"CPU clock {clock} MHz"];
            Assert.Equal(changed, run.After("CPU clock"));
            // UART0's clock is the crystal, whatever the CPU's: one speed
            Assert.Equal(["UART0 baud 115212"], run.After("UART0 baud").Distinct());

            // SYSTIMER counts the crystal: the delays, the clock and the timer event are the same at every CPU clock
            Assert.InRange(Number(text, "delay 250 ms"), 250_000, 250_050);
            Assert.InRange(Number(text, "delay 1500 us"), 1_500, 1_550);
            Assert.InRange(Number(text, "DateTime over 100 ms"), 100_000, 100_050);
            Assert.InRange(Number(text, "timer 10 x 20 ms"), 199_990, 200_050);
            loops[clock] = Number(text, "loops in 50 ms");
        }

        // and the CPU runs at its clock
        Assert.InRange((double)loops[80] / loops[40], 1.8, 2.2);
        Assert.InRange((double)loops[240] / loops[40], 5.4, 6.6);
    }

    /// <summary>
    /// The start-up puts the CPU on the crystal, undivided, as ESP-IDF's rtc_clk_cpu_freq_to_xtal does (PRE_DIV_CNT 0,
    /// then SOC_CLK_SEL 0): SYSCLK_CONF then reads 0x000a8000, its CLK_DIV_EN set by the write (the ROM's reset value,
    /// 0x00028001, has it clear), and the CPU runs at 40 MHz.
    /// </summary>
    [XtensaFact]
    public void The_start_up_puts_the_CPU_on_the_crystal_undivided()
    {
        var image = Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine($"SYSCLK_CONF {Registers.Read(0x600C0060):x8}");
            """, "S3Crystal");

        var run = Simulation.Run(new SimulationOptions { Chip = "esp32s3", Image = image, Milliseconds = 200 });

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("SYSCLK_CONF 000a8000\r\n", Encoding.UTF8.GetString(run.SerialOf("UART0")));
        Assert.Empty(run.After("CPU clock"));
        Assert.Equal(40_000_000, ((ChipSharp.Simulators.Esp32.EspXtensaChip)run.Chip).CpuHertz);
    }

    [XtensaFact]
    public void Console_Read_takes_the_bytes_that_come_on_UART0_and_on_the_USB_port()
    {
        var image = Build("""
            using System;

            Console.WriteLine("ready");
            Console.WriteLine($"first: {Console.ReadLine()}");
            Console.WriteLine($"second: {Console.ReadLine()}");
            """, "S3TwoPorts");

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "esp32s3",
            Image = image,
            Milliseconds = 500,
            Sends = [new SerialSend(Encoding.UTF8.GetBytes("über UART0\n"), 20, "UART0"),
                new SerialSend(Encoding.UTF8.GetBytes("via USB\n"), 100, "USB")],
        });

        Assert.True(run.ExitCode == 0, run.ToString());
        const string expected = "ready\r\nfirst: über UART0\r\nsecond: via USB\r\n";
        Assert.Equal(expected, Encoding.UTF8.GetString(run.SerialOf("USB")));
        Assert.Equal(expected, Encoding.UTF8.GetString(run.SerialOf("UART0")));
    }

    private static long Number(string text, string label)
    {
        var match = Regex.Match(text, "^" + Regex.Escape(label) + @": (\d+)", RegexOptions.Multiline);
        Assert.True(match.Success, $"'{label}' is not in:\n{text}");
        return long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
}

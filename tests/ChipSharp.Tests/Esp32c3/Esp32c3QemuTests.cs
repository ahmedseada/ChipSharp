using System.Text;
using ChipSharp.Build;
using ChipSharp.Hardware;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Sdk;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>
/// C# programs built for the ESP32-C3 SuperMini run in Espressif's QEMU (qemu-system-riscv32 -machine esp32c3, the simulator
/// ChipSharp did not write: the real ROM, the CPU, SYSTIMER, the interrupt matrix with INTC, UART0 both ways). QEMU's C3 USB
/// Serial/JTAG controller is a stub that reads 0 (its EP1_CONF never says the FIFO has room), so the programs are built
/// with the console on UART0 (the board's "consolePort": "uart0": <see cref="QemuMachine.QemuBoard"/>), -serial 0: the
/// console, the delays, the timer event and the clock, the uart event (UART0's interrupt and the software interrupt
/// FROM_CPU_INTR0) with the console on the same port, a failure's stop at ebreak, the end at chipsharp_halt's wfi, the ROM's
/// boot of the image at flash 0x0 (the C3's ROM writes no mie, and the runtime names none: INTC's enable alone lets a line
/// in), and the eight examples as far as QEMU models the chip (no I2C, SPI, LEDC or ADC).
/// </summary>
public sealed class Esp32c3QemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static QemuMachine C3 => QemuMachine.Esp32c3;

    /// <summary>The console: UART0, -serial 0.</summary>
    private static string Console(QemuRun run) => Encoding.UTF8.GetString(run.UartOf(C3.ConsoleSerial));

    /// <summary>
    /// Builds <paramref name="source"/> with chipsharp build for QEMU's board (esp32c3-supermini with its console on UART0):
    /// its .elf (the images beside it).
    /// </summary>
    private string Build(string source, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name));
        ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = C3.BuildTarget,
            TargetsFolder = C3.TargetsFolder,
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
        });
        return Path.Combine(folder, "out", name + ".elf");
    }

    private const string Timers = """
        using System;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        static class Program
        {
            static volatile int ticks;

            static void Main()
            {
                var watch = Stopwatch.StartNew();
                Console.WriteLine("start");
                Timing.DelayMilliseconds(20);
                Console.WriteLine("after 20 ms: " + (watch.ElapsedMilliseconds >= 20 && watch.ElapsedMilliseconds < 23));
                Timing.EveryMilliseconds(5);
                Timing.DelayMilliseconds(52);
                Timing.Stop();
                Console.WriteLine("ticks " + ticks);
                var uptime = Environment.TickCount64;
                Console.WriteLine("uptime " + (uptime >= 72 && uptime < 90));
            }

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;
        }
        """;

    /// <summary>
    /// The delays (SYSTIMER's alarm 0 on line 16), the timer event (alarm 1 on line 17) and the clock, through the interrupt
    /// matrix, INTC and the vector table, printed on the console (UART0); the program ends at chipsharp_halt's wfi, with
    /// nothing left to wake the CPU. QEMU loads the .elf itself (every segment is in its SRAM, the code on the instruction
    /// bus and the rest on the data bus, which QEMU's C3 has as one memory too).
    /// </summary>
    [Esp32c3QemuFact]
    public async Task Delays_the_timer_event_and_the_clock_run_from_the_interrupts_and_the_program_ends_at_its_halt()
    {
        var elf = Build(Timers, "Timers");

        var options = EspQemu.OptionsFor(C3, elf);
        var run = await EspQemu.RunAsync(options with { Milliseconds = 500 });

        Assert.Equal(elf, options.Kernel);
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("chipsharp_halt", run.At!.Function);
        Assert.Equal("wfi", run.At.Instruction);
        Assert.Equal("start\r\nafter 20 ms: True\r\nticks 10\r\nuptime True\r\n", Console(run));
    }

    /// <summary>
    /// The image the ROM boots: Name.rom.bin at flash 0x0, as chipsharp flash writes it. The ROM's lines come first (on
    /// UART0), loading the data-bus segment and the instruction-bus one, then the program's; the delays and the timer event
    /// work behind the ROM too, with no mie written by anyone.
    /// </summary>
    [Esp32c3QemuFact]
    public async Task The_ROM_boots_the_image_at_flash_0x0_and_the_interrupts_work_after_it()
    {
        var elf = Build(Timers, "RomBoot");

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = C3, Flash = Path.ChangeExtension(elf, ".rom.bin"), Symbols = elf, Milliseconds = 500,
            BootMilliseconds = 3000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var boot = Encoding.UTF8.GetString(run.Boot);
        Assert.Contains("ESP-ROM:esp32c3", boot);
        Assert.Contains("boot:0x8 (SPI_FAST_FLASH_BOOT)", boot);
        Assert.Contains("load:0x3fc8", boot);
        Assert.Contains("load:0x4038", boot);
        Assert.Contains($"entry 0x{ChipSharp.Image.Uf2.ElfFile.Read(elf).Entry:x8}", boot);
        Assert.Equal("start\r\nafter 20 ms: True\r\nticks 10\r\nuptime True\r\n", Console(run));
    }

    /// <summary>
    /// UART0 both ways (GPIO21 and GPIO20, -serial 0), shared with the console: bytes that come while nothing watches the
    /// port reach its buffer (UART0's interrupt on line 20), the uart event's method runs at once for them when Watch is
    /// called (the software interrupt FROM_CPU_INTR0 on line 19) and for those that come after (UART0's interrupt, now on
    /// line 19), and writes them back, upper case, between the console's lines. The bytes come 16 at a time, the FIFO's
    /// threshold (RXFIFO_FULL). The program waits for the bytes by looking (busy), so that QEMU's time, which the runner
    /// sends by, goes on as it waits.
    /// </summary>
    [Esp32c3QemuFact]
    public async Task UART0_echoes_what_comes_through_the_uart_event_between_the_consoles_lines()
    {
        var elf = Build("""
            using System;
            using ChipSharp.Hardware;

            static class Program
            {
                static volatile int echoed;

                static void Main()
                {
                    Uart.Open(0, 21, 20, 115200);
                    Console.WriteLine("open");
                    while (Uart.Available(0) < 16)
                    {
                    }

                    Console.WriteLine("buffered " + Uart.Available(0));
                    Uart.Watch(0);                  // the bytes already there run the event at once
                    while (echoed < 32)
                    {
                    }

                    Console.WriteLine("done");
                }

                [Interrupt(Event.Uart)]
                static void Received()
                {
                    int value;
                    while ((value = Uart.ReadByte(0)) >= 0)
                    {
                        Uart.WriteByte(0, (byte)char.ToUpperInvariant((char)value));
                        echoed++;
                    }
                }
            }
            """, "UartEcho");

        var run = await EspQemu.RunAsync(EspQemu.OptionsFor(C3, elf) with
        {
            Milliseconds = 500,
            Sends = [new QemuSend(0, "abcdefghijklmnop"u8.ToArray(), 5), new QemuSend(0, "qrstuvwxyz012345"u8.ToArray(), 40)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("open\r\nbuffered 16\r\nABCDEFGHIJKLMNOPQRSTUVWXYZ012345done\r\n", Console(run));
    }

    /// <summary>Console.ReadLine reads UART0's bytes, the console's input with "consolePort": "uart0".</summary>
    [Esp32c3QemuFact]
    public async Task Console_ReadLine_reads_the_lines_that_come_on_UART0()
    {
        var elf = Build("""
            using System;

            static class Program
            {
                static void Main()
                {
                    Console.WriteLine("name?");
                    var name = Console.ReadLine();
                    Console.WriteLine("hello " + name);
                }
            }
            """, "Read");

        var run = await EspQemu.RunAsync(EspQemu.OptionsFor(C3, elf) with
        {
            Milliseconds = 500,
            Sends = [new QemuSend(0, "C3\r\n"u8.ToArray(), 20)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("name?\r\nhello C3\r\n", Console(run));
    }

    /// <summary>A failure says what happened on the console, then stops at chipsharp_halt_failure's ebreak.</summary>
    [Esp32c3QemuFact]
    public async Task A_failure_is_said_on_the_console_and_stops_at_its_ebreak()
    {
        var elf = Build("""
            using System;

            static class Program
            {
                static int[] table = new int[3];
                static volatile int index = 5;

                static void Main()
                {
                    Console.WriteLine("before");
                    table[index] = 1;
                    Console.WriteLine("after");
                }
            }
            """, "Failure");

        var run = await EspQemu.RunAsync(EspQemu.OptionsFor(C3, elf) with { Milliseconds = 500 });

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("chipsharp_halt_failure", run.At!.Function);
        Assert.Contains("ebreak", run.At.Instruction);
        var console = Console(run);
        Assert.StartsWith("before\r\n", console);
        Assert.Contains("IndexOutOfRangeException", console);
        Assert.DoesNotContain("after", console);
    }

    public static TheoryData<string, string> Examples => new()
    {
        { "esp32c3-blink", "" },
        { "esp32c3-button", "" },
        { "esp32c3-timer-blink", "ChipSharp on an ESP32-C3: the LED blinks from the timer event\r\nuptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles\r\n" },
        { "esp32c3-serial", "ChipSharp on an ESP32-C3. Commands: on, off, blink <ms>, status\r\n> " },
        // QEMU's C3 GPIO block keeps no output selection (GPIO_FUNCn_OUT_SEL_CFG reads 0), so the servo's first
        // Pwm.PulseMicroseconds, which checks that its pin still carries the LEDC's signal, stops the program: QEMU's limit
        { "esp32c3-servo", "Unhandled exception. System.InvalidOperationException: GPIO 10 is not a PWM output: call Pwm.Output(10, frequency) first." },
        { "esp32c3-classes", "turn 1   signal: green 4\r\n" },
        { "esp32c3-lcd-clock", "No LCD answers at address 39: check its wiring.\r\n" },
        { "esp32c3-lcd-traffic-light", "road : 1\r\n    green 4\r\n" },
    };

    /// <summary>
    /// Each example built as its README says (for QEMU's board: the console on UART0), its ROM-direct image booted by the
    /// ROM: it runs (it is still running when the time is up, or, the LCD clock without an LCD, ends), and what it prints on
    /// the console starts as it should. QEMU models no I2C (no LCD answers), SPI, LEDC or ADC, nor the GPIO matrix's output
    /// selection, so only the console is checked, and the servo stops at its first pulse (above).
    /// </summary>
    [Esp32c3QemuTheory]
    [MemberData(nameof(Examples))]
    public async Task Each_example_boots_from_the_ROM_and_runs(string example, string printed)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var output = Path.Combine(_scratch, "out");
        ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = C3.BuildTarget,
            TargetsFolder = C3.TargetsFolder,
            OutputFolder = output,
            KeepIntermediates = true,
        });
        var elf = Path.Combine(output, Path.GetFileNameWithoutExtension(dll) + ".elf");

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = C3, Flash = Path.ChangeExtension(elf, ".rom.bin"), Symbols = elf, Milliseconds = 1100,
            BootMilliseconds = 3000,
        });

        Assert.True(run.Started, run.ToString());
        Assert.True(example == "esp32c3-servo" ? run.Stop == QemuStop.Failed : run.Stop is QemuStop.TimeUp or QemuStop.Finished,
            run.ToString());
        Assert.StartsWith(printed, Console(run), StringComparison.Ordinal);
    }
}

/// <summary>A test of the ESP32-C3 in Espressif's QEMU: skipped, with the reason, without its machine and ROM, or LLVM.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class Esp32c3QemuFactAttribute : FactAttribute
{
    public Esp32c3QemuFactAttribute()
    {
        if ((QemuTools.MissingFor(QemuMachine.Esp32c3) ?? PicoTools.MissingLlvm.Value) is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="Esp32c3QemuFactAttribute"/>, for a test with cases.</summary>
public sealed class Esp32c3QemuTheoryAttribute : TheoryAttribute
{
    public Esp32c3QemuTheoryAttribute()
    {
        if ((QemuTools.MissingFor(QemuMachine.Esp32c3) ?? PicoTools.MissingLlvm.Value) is { } reason)
        {
            Skip = reason;
        }
    }
}

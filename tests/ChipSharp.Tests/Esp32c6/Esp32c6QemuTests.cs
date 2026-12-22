using System.Text;
using ChipSharp.Build;
using ChipSharp.Hardware;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// C# programs built for the ESP32-C6 SuperMini run in Espressif's QEMU (qemu-system-riscv32 -machine esp32c6, the simulator
/// ChipSharp did not write: the real ROM, the CPU, SYSTIMER, the interrupt matrix with PLIC_MX, UART0 both ways and the
/// USB Serial/JTAG controller's output, its -serial 2): the console, the delays, the timer event and the clock, the uart
/// event (UART0's interrupt and the software interrupt FROM_CPU_INTR0), a failure's stop at ebreak, the end at chipsharp_halt's
/// wfi, the ROM's boot of the image at flash 0x0 (the ROM clears mie: the runtime's lines must be set there too), and the
/// eight examples as far as QEMU models the chip (no GPIO, I2C, SPI, LEDC or ADC).
/// </summary>
public sealed class Esp32c6QemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private static QemuMachine C6 => QemuMachine.Esp32c6;

    /// <summary>The console: the USB Serial/JTAG port, -serial 2.</summary>
    private static string Console(QemuRun run) => Encoding.UTF8.GetString(run.UartOf(C6.ConsoleSerial));

    /// <summary>Builds <paramref name="source"/> for esp32c6-supermini with chipsharp build: its .elf (the images beside it).</summary>
    private string Build(string source, string name)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(Pin).Assembly.Location], name));
        ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = C6.Target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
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
                Console.WriteLine("after 20 ms: " + (watch.ElapsedMilliseconds >= 20 && watch.ElapsedMilliseconds < 22));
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
    /// matrix, PLIC_MX and the vector table, printed on the USB console; the program ends at chipsharp_halt's wfi, with
    /// nothing left to wake the CPU. QEMU loads the .elf itself (every segment is in its SRAM).
    /// </summary>
    [RiscvQemuFact]
    public async Task Delays_the_timer_event_and_the_clock_run_from_the_interrupts_and_the_program_ends_at_its_halt()
    {
        var elf = Build(Timers, "Timers");

        var options = EspQemu.OptionsFor(C6, elf);
        var run = await EspQemu.RunAsync(options with { Milliseconds = 500 });

        Assert.Equal(elf, options.Kernel);
        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("chipsharp_halt", run.At!.Function);
        Assert.Equal("wfi", run.At.Instruction);
        Assert.Equal("start\r\nafter 20 ms: True\r\nticks 10\r\nuptime True\r\n", Console(run));
        Assert.Empty(run.Uart0); // UART0 is the program's, not the console
    }

    /// <summary>
    /// The image the ROM boots: Name.rom.bin at flash 0x0, as chipsharp flash writes it. The ROM's lines come first (on UART0
    /// and the USB port), then the program's; the delays and the timer event work behind the ROM too (it leaves mie clear).
    /// </summary>
    [RiscvQemuFact]
    public async Task The_ROM_boots_the_image_at_flash_0x0_and_the_interrupts_work_after_it()
    {
        var elf = Build(Timers, "RomBoot");

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = C6, Flash = Path.ChangeExtension(elf, ".rom.bin"), Symbols = elf, Milliseconds = 500,
            BootMilliseconds = 3000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var boot = Encoding.UTF8.GetString(run.Boot);
        Assert.Contains("ESP-ROM:esp32c6", boot);
        Assert.Contains("boot:0x8 (SPI_FAST_FLASH_BOOT)", boot);
        Assert.Contains("load:0x40800000", boot);
        Assert.Contains($"entry 0x{ChipSharp.Image.Uf2.ElfFile.Read(elf).Entry:x8}", boot);
        Assert.Equal("start\r\nafter 20 ms: True\r\nticks 10\r\nuptime True\r\n", Console(run));
    }

    /// <summary>
    /// UART0 both ways (GPIO16 and GPIO17, -serial 0): bytes that come while nothing watches the port reach its buffer
    /// (UART0's interrupt on line 20), the uart event's method runs at once for them when Watch is called (the software
    /// interrupt FROM_CPU_INTR0 on line 19) and for those that come after (UART0's interrupt, now on line 19), and writes
    /// them back, upper case. The bytes come 16 at a time, the FIFO's threshold (RXFIFO_FULL): QEMU's C6 UART raises no
    /// receive time-out (RXFIFO_TOUT), which on the chip brings fewer bytes in. The program waits for the bytes by looking
    /// (busy), so that QEMU's time, which the runner sends by, goes on as it waits.
    /// </summary>
    [RiscvQemuFact]
    public async Task UART0_echoes_what_comes_through_the_uart_event()
    {
        var elf = Build("""
            using System;
            using ChipSharp.Hardware;

            static class Program
            {
                static volatile int echoed;

                static void Main()
                {
                    Uart.Open(0, 16, 17, 115200);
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

        var run = await EspQemu.RunAsync(EspQemu.OptionsFor(C6, elf) with
        {
            Milliseconds = 500,
            Sends = [new QemuSend(0, "abcdefghijklmnop"u8.ToArray(), 5), new QemuSend(0, "qrstuvwxyz012345"u8.ToArray(), 40)],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal("open\r\nbuffered 16\r\ndone\r\n", Console(run));
        Assert.Equal("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", Encoding.UTF8.GetString(run.Uart0));
    }

    /// <summary>A failure says what happened on the console, then stops at chipsharp_halt_failure's ebreak.</summary>
    [RiscvQemuFact]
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

        var run = await EspQemu.RunAsync(EspQemu.OptionsFor(C6, elf) with { Milliseconds = 500 });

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
        { "esp32c6-blink", "" },
        { "esp32c6-button", "" },
        { "esp32c6-timer-blink", "ChipSharp on an ESP32-C6: the LED blinks from the timer event\r\nuptime 1 s (Stopwatch), 1 s (DateTime), 2 toggles\r\n" },
        { "esp32c6-serial", "ChipSharp on an ESP32-C6. Commands: on, off, blink <ms>, status\r\n> " },
        { "esp32c6-servo", "servo at 0 degrees: pulse 1000 us\r\nservo at 30 degrees: pulse 1166 us\r\n" },
        { "esp32c6-classes", "turn 1   signal: green 4\r\n" },
        { "esp32c6-lcd-clock", "No LCD answers at address 39: check its wiring.\r\n" },
        { "esp32c6-lcd-traffic-light", "road : 1\r\n    green 4\r\n" },
    };

    /// <summary>
    /// Each example built as its README says, its ROM-direct image booted by the ROM: it runs (it is still running when the
    /// time is up, or, the LCD clock without an LCD, ends), and what it prints on the USB console starts as it should.
    /// QEMU models no GPIO, I2C (no LCD answers), SPI, LEDC or ADC, so only the console is checked.
    /// </summary>
    [RiscvQemuTheory]
    [MemberData(nameof(Examples))]
    public async Task Each_example_boots_from_the_ROM_and_runs(string example, string printed)
    {
        var project = ExampleProjects.Project(example);
        var dll = await ExampleProjects.DotnetBuildAsync(project, _scratch);
        var output = Path.Combine(_scratch, "out");
        ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = C6.Target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = output,
            KeepIntermediates = true,
        });
        var elf = Path.Combine(output, Path.GetFileNameWithoutExtension(dll) + ".elf");

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = C6, Flash = Path.ChangeExtension(elf, ".rom.bin"), Symbols = elf, Milliseconds = 1100,
            BootMilliseconds = 3000,
        });

        Assert.True(run.Started, run.ToString());
        Assert.True(run.Stop is QemuStop.TimeUp or QemuStop.Finished, run.ToString());
        Assert.StartsWith(printed, Console(run), StringComparison.Ordinal);
    }
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-S3's runtime (wave 1) in Espressif's QEMU, through the QEMU runner (<see cref="EspQemu"/>): C# programs
/// built for esp32s3-devkitc as <c>chipsharp build</c> builds them (<see cref="ChipSharpBuilder"/>: Name.bin, Name.rom.bin
/// and the .elf), loaded by QEMU itself, booted by the chip's own ROM (Name.rom.bin at 0x0), or by ESP-IDF's second-stage
/// bootloader (Name.bin at 0x10000 behind a prebuilt bootloader and the single-app partition table: esptool merge-bin),
/// the console read on UART0. QEMU's USB Serial/JTAG controller is a stub that reads 0, so the console's USB half finds
/// no host and drops its bytes. What QEMU models of the S3, and so what these check: SYSTIMER (16 MHz on QEMU's clock,
/// its alarms' level interrupts), the interrupt matrix and the core's interrupts, UART0 (TX, and RX with its FIFO and
/// interrupts). Not the GPIO block (its model answers GPIO_STRAP alone: GPIO_OUT, GPIO_ENABLE and GPIO_IN read 0 whatever
/// is written), the IO MUX, nor the CPU's clock (SYSTEM_SYSCLK_CONF reads the PLL, 0x000a8401, and CPU_PER_CONF 80 MHz,
/// whoever boots; writes to them do nothing): chipsim's esp32s3 checks those (<see cref="Esp32s3ChipsimTests"/>, the
/// conformance slot esp32s3-devkitc). The backend suite runs the corpora in QEMU (esp32s3-devkitc+qemu). Never a write to
/// a board.
/// </summary>
public sealed partial class Esp32s3QemuTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The program built as chipsharp build builds it, its .elf kept next to the images: for esp32s3-devkitc with an N8
    /// module, its heap the SRAM's three regions alone, without the PSRAM an R8 module may have, whose probe calls the ROM's
    /// functions: QEMU loads no ROM when it loads the program itself, which these compare with the other ways to start it
    /// (OptionalPsramTests has the probe).
    /// </summary>
    private BuildResult Build(string source, string name)
    {
        var dll = Path.Combine(_scratch, "dll", name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = DevKitCN8,
            TargetsFolder = ChipSharp.Tests.Build.TargetFiles.WithShipped(Path.Combine(_scratch, "targets"), (DevKitCN8,
                """{ "inherits": "esp32s3-devkitc", "link": { "heap": ["dram", "romstack", "sram2"] }, "capabilities": { "heap": "309K" } }""")),
            OutputFolder = Path.Combine(_scratch, name),
            KeepIntermediates = true,
        });
    }

    /// <summary>The DevKitC with an N8 module, as <see cref="Build"/> builds for it.</summary>
    private const string DevKitCN8 = "esp32s3-devkitc-n8";

    private static string Elf(BuildResult build) => Path.ChangeExtension(build.OutputPath, ".elf");

    /// <summary>The board's 8 MB flash: <paramref name="bootloader"/> at 0x0, the partition table, Name.bin at 0x10000.</summary>
    private string AppFlash(BuildResult build, IdfBootloader bootloader)
    {
        var flash = Path.Combine(_scratch, Path.GetFileNameWithoutExtension(build.OutputPath) + "-" + bootloader.Name + ".bin");
        var tool = EsptoolTheoryAttribute.Tool!;
        var (exitCode, said) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, "--chip", "esp32s3", "merge-bin", "-o", flash,
            "--pad-to-size", "8MB", "--flash-mode", "dio", "--flash-freq", "80m", "--flash-size", "8MB",
            "0x0", bootloader.File("esp32s3"), "0x8000", XtensaImageTools.PartitionTable, "0x10000", build.OutputPath]);
        Assert.True(exitCode == 0, $"esptool merge-bin: {said}");
        return flash;
    }

    /// <summary>
    /// The delays, the clock, the timer event and the heap, measured by the program on SYSTIMER's count and printed on
    /// the console, then three seconds of delays.
    /// </summary>
    private const string TimingProgram = """
        using System;
        using System.Collections.Generic;
        using System.Diagnostics;
        using ChipSharp.Hardware;

        Console.WriteLine("timing");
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
        var names = new List<string> { "delays", "the timer", "the clock" };
        Console.WriteLine($"delay 250 ms: {afterMilliseconds - start} us");
        Console.WriteLine($"delay 1500 us: {afterMicroseconds - afterMilliseconds} us");
        Console.WriteLine($"DateTime over 100 ms: {dateSpan.Ticks / 10} us");
        Console.WriteLine($"timer 10 x 20 ms: {timerEnd - timerStart} us");
        Console.WriteLine($"{names.Count} on the heap: {names[0]}, {names[1]}, {names[2]}");
        var seconds = Stopwatch.GetTimestamp();
        for (var second = 1; second <= 3; second++)
        {
            Timing.DelayMilliseconds(1000);
        }

        Console.WriteLine($"3 s: {Stopwatch.GetTimestamp() - seconds} us");

        partial class Program
        {
            public static volatile int ticks;

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;
        }
        """;

    [XtensaBootloaderTheory]
    [InlineData("loaded by QEMU")]
    public async Task A_program_times_the_same_loaded_by_QEMU_booted_by_the_ROM_or_by_two_ESP_IDF_bootloaders(string first)
    {
        var build = Build(TimingProgram, "S3Timing");
        var machine = QemuMachine.Esp32s3;
        var routes = new Dictionary<string, QemuOptions>
        {
            [first] = new() { Machine = machine, Kernel = Elf(build) },
            ["booted by the ROM"] = new() { Machine = machine, Flash = build.FlashPath, Symbols = Elf(build) },
        };
        foreach (var bootloader in IdfBootloader.All)
        {
            routes["behind " + bootloader.Name] = new() { Machine = machine, Flash = AppFlash(build, bootloader), Symbols = Elf(build) };
        }

        var runs = await Task.WhenAll(routes.Values.Select(options => EspQemu.RunAsync(options with { Milliseconds = 6000 })));

        // each starts the program (the ROM, the bootloader before it said what they say), which ends at its halt
        var texts = new Dictionary<string, string>();
        foreach (var (route, run) in routes.Keys.Zip(runs))
        {
            Assert.True(run.Stop == QemuStop.Finished && run.At?.Function == "chipsharp_halt", $"{route}: {run}");
            texts[route] = run.Text;
        }

        Assert.Contains("entry 0x", Encoding.UTF8.GetString(runs[1].Boot), StringComparison.Ordinal);
        Assert.Contains("boot: Loaded app from partition at offset 0x10000", Encoding.UTF8.GetString(runs[2].Boot),
            StringComparison.Ordinal);

        // the times are SYSTIMER's: the delays wait the time given and a few microseconds more, the timer event comes every
        // 20 ms from its first time (no drift), and the clock counts with them
        var text = texts[first];
        Assert.StartsWith("timing\r\n", text, StringComparison.Ordinal);
        Assert.InRange(Number(text, "delay 250 ms"), 250_000, 250_100);
        Assert.InRange(Number(text, "delay 1500 us"), 1_500, 1_600);
        Assert.InRange(Number(text, "DateTime over 100 ms"), 100_000, 100_100);
        Assert.InRange(Number(text, "timer 10 x 20 ms"), 199_900, 200_100);
        Assert.Contains("3 on the heap: delays, the timer, the clock\r\n", text, StringComparison.Ordinal);
        Assert.InRange(Number(text, "3 s"), 3_000_000, 3_000_300);

        // the same program prints the same however it was started (QEMU's time is -icount's: an instruction's worth)
        Assert.All(texts, pair => Assert.True(pair.Value == text, $"{pair.Key}:\n{pair.Value}\n{first}:\n{text}"));
    }

    [QemuFact]
    public async Task SYSTIMERs_seconds_are_seconds_of_the_PCs_clock_in_QEMU_without_icount()
    {
        var build = Build(TimingProgram, "S3WallClock");

        // QEMU's own time, which is the PC's while the machine runs: the run's milliseconds are the wall clock's. Without
        // -icount the runner cannot tell that the halt's WAITI is for good (the timer event's interrupt is still enabled),
        // so the run ends with the program's last line
        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32s3, Kernel = Elf(build), IcountShift = null, Milliseconds = 20_000,
            WallClock = TimeSpan.FromSeconds(40), Until = ["3 s: "],
        });

        Assert.True(run.Stop == QemuStop.Said, run.ToString());
        // the program waits some 3.6 s in all; QEMU's timers fire late on a busy PC, never early
        Assert.InRange(Number(run.Text, "3 s"), 3_000_000, 3_500_000);
        Assert.InRange(run.Milliseconds, 3_600, 8_000);
    }

    [QemuTheory]
    [InlineData("héllo wörld\nab")]
    public async Task Console_ReadLine_and_Read_take_what_comes_on_UART0_and_a_failure_says_what_dotnet_says(string input)
    {
        var build = Build("""
            using System;

            Console.WriteLine("ready");
            var line = Console.ReadLine();
            Console.WriteLine($"read: {line} ({line.Length} chars)");
            var first = (char)Console.Read();
            var second = Console.Read();
            Console.WriteLine($"then: {first} {second}");
            var numbers = new int[3];
            Console.WriteLine(numbers[second - 95]);
            """, "S3Console");

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32s3, Kernel = Elf(build), Milliseconds = 2000,
            Sends = [new QemuSend(0, Encoding.UTF8.GetBytes(input), 200)],
        });

        Assert.True(run.Stop == QemuStop.Failed && run.At?.Function == "chipsharp_halt_failure", run.ToString());
        Assert.Equal("ready\r\nread: héllo wörld (11 chars)\r\nthen: a 98\r\nUnhandled exception. System.IndexOutOfRangeException: " +
            "Index was outside the bounds of the array.\r\n", run.Text);
    }

    /// <summary>
    /// Wave 2's gaps: Spi.Open with an RX pin the S3 does not have (GPIO 22; pins from volatile fields, which check does
    /// not see) stops the program naming the RX pin and its parameter, where it named the TX pin before.
    /// </summary>
    [QemuFact]
    public async Task Spi_Open_with_an_RX_pin_the_chip_lacks_names_the_RX_pin()
    {
        var build = Build("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("open");
            Spi.Open(0, Pins.Sck, Pins.Tx, Pins.Rx, 1_000_000, 0);
            Console.WriteLine("not here");

            static class Pins
            {
                public static volatile int Sck = 12;
                public static volatile int Tx = 11;
                public static volatile int Rx = 22;
            }
            """, "S3SpiRx");

        var run = await EspQemu.RunAsync(new QemuOptions { Machine = QemuMachine.Esp32s3, Kernel = Elf(build), Milliseconds = 1000 });

        Assert.True(run.Stop == QemuStop.Failed && run.At?.Function == "chipsharp_halt_failure", run.ToString());
        Assert.Equal("open\r\nUnhandled exception. System.ArgumentException: GPIO 22 is not an RX pin: SPI2 can use GPIO0 to " +
            "GPIO21 and GPIO26 to GPIO48, or -1 for none. (Parameter 'rx')\r\n", run.Text);
    }

    private static long Number(string text, string label)
    {
        var match = Regex.Match(text, "^" + Regex.Escape(label) + @": (\d+)", RegexOptions.Multiline);
        Assert.True(match.Success, $"'{label}' is not in:\n{text}");
        return long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
}

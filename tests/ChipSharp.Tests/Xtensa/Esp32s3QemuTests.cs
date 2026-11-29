using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-S3's runtime (wave 1) in Espressif's QEMU (<see cref="XtensaImageTools.BootLines"/>): C# programs built for
/// esp32s3-devkitc as <c>chipsharp build</c> builds them (<see cref="ChipSharpBuilder"/>: Name.bin and Name.rom.bin), in a
/// whole flash image, started by the chip's own ROM (Name.rom.bin at 0x0) or by ESP-IDF's second-stage bootloader (Name.bin
/// at 0x10000, a prebuilt bootloader at 0x0 and the single-app partition table at 0x8000: esptool merge-bin), the console
/// read on UART0 (QEMU's serial port; its USB Serial/JTAG controller is a stub that reads 0, so the console's USB half
/// finds no host and drops its bytes). What QEMU models of the S3, and so what these check: SYSTIMER (16 MHz on the PC's
/// clock, its alarms' level interrupts), the interrupt matrix and the core's interrupts, UART0 (TX, and RX from QEMU's
/// stdin with its FIFO and interrupts), the heap's SRAM. Not the GPIO block (its model answers GPIO_STRAP alone:
/// GPIO_OUT, GPIO_ENABLE and GPIO_IN read 0 whatever is written), the IO MUX (a stub that reads 0), nor the CPU's clock
/// (SYSTEM_SYSCLK_CONF reads the PLL, 0x000a8401, and CPU_PER_CONF 80 MHz whoever boots; writes to them do nothing), which
/// chipsim's esp32s3 models (<see cref="Esp32s3ChipsimTests"/>). QEMU runs on the PC beside other tests: its timers fire
/// late when the PC is busy, so a time is checked to be at least what was asked and not far more. Never a write to a
/// board.
/// </summary>
public sealed partial class Esp32s3QemuTests : IDisposable
{
    private static readonly string ShippedTargets = Path.Combine(AppContext.BaseDirectory, "targets");

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The program built for esp32s3-devkitc as chipsharp build builds it, into its own folder.</summary>
    private BuildResult Build(string source, string name)
    {
        var dll = Path.Combine(_scratch, "dll", name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(dll)!);
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32s3-devkitc",
            TargetsFolder = ShippedTargets,
            OutputFolder = Path.Combine(_scratch, name),
        });
    }

    /// <summary>
    /// The board's 8 MB flash with the program as the ROM boots it (Name.rom.bin at 0x0, the rest 0xff, as esptool
    /// merge-bin --pad-to-size writes it), or behind <paramref name="bootloader"/> (Name.bin at 0x10000).
    /// </summary>
    private string Flash(BuildResult build, IdfBootloader? bootloader)
    {
        var flash = Path.Combine(_scratch, Path.GetFileNameWithoutExtension(build.OutputPath) + "-" + (bootloader?.Name ?? "rom") + ".bin");
        if (bootloader is null)
        {
            var image = File.ReadAllBytes(build.FlashPath);
            var bytes = new byte[8 << 20];
            Array.Fill(bytes, (byte)0xff);
            image.CopyTo(bytes, 0);
            File.WriteAllBytes(flash, bytes);
            return flash;
        }

        var tool = EsptoolTheoryAttribute.Tool!;
        var (exitCode, said) = XtensaImageTools.Run(tool.Path, [.. tool.Prefix, "--chip", "esp32s3", "merge-bin", "-o", flash,
            "--pad-to-size", "8MB", "--flash-mode", "dio", "--flash-freq", "80m", "--flash-size", "8MB",
            "0x0", bootloader.File("esp32s3"), "0x8000", XtensaImageTools.PartitionTable, "0x10000", build.OutputPath]);
        Assert.True(exitCode == 0, $"esptool merge-bin: {said}");
        return flash;
    }

    /// <summary>The lines the program printed: those after the ROM's (and the bootloader's) own, which end with its jump.</summary>
    private static List<(double Seconds, string Text)> ProgramLines(IReadOnlyList<(double Seconds, string Text)> lines)
    {
        var last = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Text.StartsWith("entry 0x", StringComparison.Ordinal) || BootloaderLine().IsMatch(lines[i].Text))
            {
                last = i;
            }
        }

        return [.. lines.Skip(last + 1)];
    }

    private static string Text(IEnumerable<(double Seconds, string Text)> lines) => string.Concat(lines.Select(line => line.Text + "\n"));

    /// <summary>
    /// The delays, the clock, the timer event, the heap and the console, measured by the program on SYSTIMER's count and
    /// printed; then a line a second, timed by the test on the PC's clock.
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
        long loops = 0;
        var loopStart = Stopwatch.GetTimestamp();
        while (Stopwatch.GetTimestamp() - loopStart < 50000)
        {
            loops++;
        }

        var names = new List<string> { "delays", "the timer", "the clock" };
        Console.WriteLine($"delay 250 ms: {afterMilliseconds - start} us");
        Console.WriteLine($"delay 1500 us: {afterMicroseconds - afterMilliseconds} us");
        Console.WriteLine($"DateTime over 100 ms: {dateSpan.Ticks / 10} us");
        Console.WriteLine($"timer 10 x 20 ms: {timerEnd - timerStart} us");
        Console.WriteLine($"loops in 50 ms: {loops}");
        Console.WriteLine($"{names.Count} on the heap: {names[0]}, {names[1]}, {names[2]}");
        for (var second = 1; second <= 3; second++)
        {
            Timing.DelayMilliseconds(1000);
            Console.WriteLine($"second {second}");
        }

        partial class Program
        {
            public static volatile int ticks;

            [Interrupt(Event.Timer)]
            static void Tick() => ticks++;
        }
        """;

    [XtensaBootloaderTheory]
    [InlineData("rom")]
    [InlineData("espflash-4.7.0")]
    [InlineData("arduino-esp32-3.3.13")]
    public void A_program_times_the_same_started_by_the_ROM_or_by_ESP_IDFs_bootloader_and_SYSTIMER_keeps_the_PCs_time(string boot)
    {
        var build = Build(TimingProgram, "S3Timing");
        var flash = Flash(build, boot == "rom" ? null : IdfBootloader.Named(boot));

        var all = XtensaImageTools.BootLines("esp32s3", flash, null, TimeSpan.FromSeconds(30), "second 3");
        var lines = ProgramLines(all);
        var text = Text(lines);

        Assert.True(text.StartsWith("timing\n", StringComparison.Ordinal), Text(all));
        // the delays wait at least the time given, and not far more (QEMU's timers fire late on a busy PC)
        Assert.InRange(Number(text, "delay 250 ms"), 250_000, 350_000);
        Assert.InRange(Number(text, "delay 1500 us"), 1_500, 100_000);
        Assert.InRange(Number(text, "DateTime over 100 ms"), 100_000, 200_000);
        // the timer event's every 20 ms: ten times in 200 ms, its times kept from the first (no drift)
        Assert.InRange(Number(text, "timer 10 x 20 ms"), 199_000, 300_000);
        Assert.True(Number(text, "loops in 50 ms") > 0, text);
        Assert.Contains("3 on the heap: delays, the timer, the clock\n", text, StringComparison.Ordinal);

        // a second of the program's is a second on the PC's clock: QEMU's SYSTIMER counts its virtual clock, which keeps
        // the PC's time while the machine runs
        var seconds = lines.Where(line => line.Text.StartsWith("second ", StringComparison.Ordinal)).ToList();
        Assert.Equal(["second 1", "second 2", "second 3"], seconds.Select(line => line.Text));
        Assert.InRange(seconds[2].Seconds - seconds[0].Seconds, 1.5, 3.5);
    }

    /// <summary>
    /// A slice of the corpus that needs the heap and the console: objects, virtual calls and interfaces, strings (UTF-8),
    /// boxing, collections, exceptions and finally, the collector, generic classes, events, records.
    /// </summary>
    public static TheoryData<string> HeapPrograms =>
    [
        "Classes/Basics", "Classes/Survivors", "Virtual/Dispatch", "Virtual/Interfaces", "Strings/Building", "Strings/NotAscii",
        "Boxing/Values", "Collections/Lists", "Collections/Dictionaries", "Collections/Exceptions", "Collections/Garbage",
        "GenericClasses/Containers", "Delegates/Events", "Records/Positional", "samples/Shapes", "samples/VendingMachine",
    ];

    [XtensaQemuTheory]
    [MemberData(nameof(HeapPrograms))]
    public async Task A_program_with_objects_prints_on_UART0_what_dotnet_prints(string name)
    {
        var file = name.Replace('/', '_');
        var source = ConformancePrograms.Source(name);
        var build = Build(source, file);
        Assert.True(build.Target.HasHeap, $"{name} has no objects");
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile([source, StringPrograms.Utf8Console], file), file,
            Path.Combine(_scratch, "dotnet"));
        var expected = dotnet.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(0, dotnet.ExitCode);

        // until all of it has come (as the helper joins the lines); a program that prints otherwise runs to the limit
        var all = XtensaImageTools.BootLines("esp32s3", Flash(build, null), null, TimeSpan.FromSeconds(45),
            expected.Replace("\n", Environment.NewLine, StringComparison.Ordinal));

        Assert.Equal(expected, Text(ProgramLines(all)));
    }

    [XtensaQemuTheory]
    [InlineData("héllo wörld\nab")]
    public void Console_ReadLine_and_Read_take_what_comes_on_UART0_and_a_failure_says_what_dotnet_says(string input)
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

        var all = XtensaImageTools.BootLines("esp32s3", Flash(build, null), ("ready", input), TimeSpan.FromSeconds(30),
            "Unhandled exception.");
        var text = Text(ProgramLines(all));

        Assert.Equal("ready\nread: héllo wörld (11 chars)\nthen: a 98\nUnhandled exception. System.IndexOutOfRangeException: " +
            "Index was outside the bounds of the array.\n", text);
    }

    private static long Number(string text, string label)
    {
        var match = Regex.Match(text, "^" + Regex.Escape(label) + @": (\d+)", RegexOptions.Multiline);
        Assert.True(match.Success, $"'{label}' is not in:\n{text}");
        return long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    // a log line of ESP-IDF's bootloader ("I (152) boot: Loaded app ...")
    [GeneratedRegex(@"^[IWE] \(\d+\) [\w.]+: ")]
    private static partial Regex BootloaderLine();
}

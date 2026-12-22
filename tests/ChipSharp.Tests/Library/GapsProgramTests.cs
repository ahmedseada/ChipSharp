using System.Text;
using ChipSharp.Build;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Library;

/// <summary>
/// Wave 2's Wi-Fi gaps in programs built as chipsharp build builds them: ChipSharp.Hardware's Memory (the heap's size,
/// what is free of it, the RAM a system beside ChipSharp has free) on the PC through both code generators and on the
/// Pico; Console.KeyAvailable (whether console input waits, without waiting) on the Pico's UART0 in rp2040js and the
/// Uno's USART0 in avr8js; and Timing's delays on the PC, which wait at least the time asked through each engine. The
/// check's side of them is GapsCheckTests'; the ESP-IDF build's SystemFree and relinks are EspIdfGapsTests'.
/// </summary>
public sealed class GapsProgramTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// Memory's numbers through a program's life: the heap all free at the start; an object kept lowers HeapFree by its
    /// bytes at least (an int[1000], 4000 and its header); garbage (arrays replaced in a static field) lowers it more, and
    /// GC.Collect gives back exactly the garbage; HeapSize never changes; SystemFree is 0 where nothing but ChipSharp takes RAM. The heap's size last.
    /// </summary>
    private const string Measures = """
        using System;
        using ChipSharp.Hardware;

        var size = Memory.HeapSize;
        var start = Memory.HeapFree;
        Console.WriteLine(size > 0);
        Console.WriteLine(start == size);
        Probe.Numbers = new int[1000];
        var kept = Memory.HeapFree;
        Console.WriteLine(start - kept >= 4000);
        for (var i = 0; i < 50; i++)
        {
            Probe.Garbage = new int[100];   // each one replaced is garbage
        }

        Probe.Garbage = null;
        Console.WriteLine(Memory.HeapFree < kept);
        GC.Collect();
        Console.WriteLine(Memory.HeapFree == kept);
        Console.WriteLine(Memory.HeapSize == size);
        Console.WriteLine(Memory.SystemFree);
        Console.WriteLine(size);

        static class Probe
        {
            public static int[]? Numbers;
            public static int[]? Garbage;
        }
        """;

    private const string MeasuresPrinted = "True\r\nTrue\r\nTrue\r\nTrue\r\nTrue\r\nTrue\r\n0\r\n";

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Memory_says_the_heaps_size_and_what_is_free_of_it_on_the_PC(string target)
    {
        var folder = Path.Combine(_scratch, target);

        var run = await HostRun.RunAsync(Build(Measures, "Measures", target, folder), [], folder);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.StartsWith(MeasuresPrinted, run.Text, StringComparison.Ordinal);
        // the PC's heap: some 248 MB (260,292,864 bytes measured on both)
        Assert.InRange(long.Parse(run.Text[MeasuresPrinted.Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture),
            64L * 1024 * 1024, 4L * 1024 * 1024 * 1024);
    }

    [SimulatorFact]
    public async Task Memory_says_the_heaps_size_and_what_is_free_of_it_on_the_Pico()
    {
        var run = await Rp2040Simulator.RunAsync(Build(Measures, "Measures", "pico", Path.Combine(_scratch, "pico")), 1000);
        var text = Encoding.UTF8.GetString(run.Uart0);

        Assert.StartsWith(MeasuresPrinted, text, StringComparison.Ordinal);
        // the Pico's heap: the RAM its program's variables and stack leave, 221,952 bytes measured
        Assert.InRange(long.Parse(text[MeasuresPrinted.Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture),
            128L * 1024, 264L * 1024);
    }

    /// <summary>
    /// Console.KeyAvailable is false before any input, true while a key waits (four of them: "a", "b", "é" in its two bytes
    /// of UTF-8, "c"), and false once Console.Read took them; it never waits.
    /// </summary>
    private const string Keys = """
        using System;
        using ChipSharp.Hardware;

        Console.WriteLine(Console.KeyAvailable);
        Timing.DelayMilliseconds(300);
        var keys = 0;
        while (Console.KeyAvailable)
        {
            Console.WriteLine(Console.Read());
            keys++;
        }

        Console.WriteLine(keys);
        Console.WriteLine(Console.KeyAvailable);
        """;

    private const string KeysPrinted = "False\r\n97\r\n98\r\n233\r\n99\r\n4\r\nFalse\r\n";

    [SimulatorFact]
    public async Task Console_KeyAvailable_says_whether_a_key_waits_on_the_Picos_UART0()
    {
        var run = await Rp2040Simulator.RunAsync(Build(Keys, "Keys", "pico", Path.Combine(_scratch, "pico")), 1000,
            "--send", @"0=ab\xc3\xa9c@100ms");

        Assert.Equal(KeysPrinted, Encoding.UTF8.GetString(run.Uart0));
    }

    [AvrSimulatorFact]
    public async Task Console_KeyAvailable_says_whether_a_key_waits_on_the_Unos_USART0()
    {
        var run = await AvrSimulator.RunAsync(Build(Keys, "Keys", "uno", Path.Combine(_scratch, "uno")), 1000,
            "--send", @"ab\xc3\xa9c@100ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(KeysPrinted, Encoding.ASCII.GetString(run.Usart0));
    }

    /// <summary>
    /// The PC's delays wait (wave 2's gaps: they returned at once before): each at least the time asked, from below zero
    /// (no wait) to 250 ms, and in microseconds to 20 ms, measured by the PC's clock (no upper bound: a busy PC is late).
    /// </summary>
    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    [InlineData("host-vm")]
    public async Task On_the_PC_the_delays_wait_at_least_the_time_asked(string target)
    {
        var folder = Path.Combine(_scratch, target);
        const string Delays = """
            using System;
            using System.Diagnostics;
            using ChipSharp.Hardware;

            Milliseconds(-5);
            Milliseconds(0);
            Milliseconds(1);
            Milliseconds(15);
            Milliseconds(16);
            Milliseconds(17);
            Milliseconds(250);
            Microseconds(-1);
            Microseconds(0);
            Microseconds(1);
            Microseconds(500);
            Microseconds(20000);

            static void Milliseconds(int milliseconds)
            {
                var start = Stopwatch.GetTimestamp();
                Timing.DelayMilliseconds(milliseconds);
                var ticks = Stopwatch.GetTimestamp() - start;
                Console.WriteLine(ticks * 1000 >= (long)milliseconds * Stopwatch.Frequency);
            }

            static void Microseconds(int microseconds)
            {
                var start = Stopwatch.GetTimestamp();
                Timing.DelayMicroseconds(microseconds);
                var ticks = Stopwatch.GetTimestamp() - start;
                Console.WriteLine(ticks * 1000000 >= (long)microseconds * Stopwatch.Frequency);
            }
            """;

        var run = await HostRun.RunAsync(Build(Delays, "Delays", target, folder), [], folder);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(string.Concat(Enumerable.Repeat("True\r\n", 12)), run.Text);
    }

    /// <summary><paramref name="source"/> built for <paramref name="target"/> as chipsharp build builds it: its output's path.</summary>
    private static string Build(string source, string name, string target, string folder)
    {
        var dll = NamesPrograms.Write(source, name, folder);
        return ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).OutputPath;
    }
}

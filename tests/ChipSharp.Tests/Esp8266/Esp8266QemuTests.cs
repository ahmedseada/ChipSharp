using ChipSharp.Abstractions;
using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp8266;

/// <summary>
/// The ESP8266's core in QEMU's LX106 (<see cref="Lx106Qemu"/>): programs built for the D1 Mini's target by the llvm code
/// generator with the xtensa-call0 runtime (<see cref="Esp8266Programs"/>: the console on semihosting, as QEMU has none of
/// the chip's peripherals) print byte for byte what .NET prints: the division and the 64-bit product the core has no
/// instruction for (__divsi3 and friends, __muldi3), float and double in software, strings and the heap's collector with
/// its root scan of a0 and a12-a15; a failure says .NET's message and stops at the failure stop; and every program of the
/// conformance corpora (<see cref="ConformancePrograms"/>) the target takes. What needs the chip's peripherals (the
/// clock, the pins, the console on UART0) is chipsim's (Esp8266ChipsimTests).
/// </summary>
public sealed class Esp8266QemuTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(120);

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>Divisions of every sign and size, longs, floats and doubles, and text: what the LX106 calls helpers for.</summary>
    private const string Arithmetic = """
        using System;

        uint seed = 12345;
        long sum = 0;
        for (int i = 0; i < 2000; i++)
        {
            seed = seed * 1103515245u + 12345u;
            int a = (int)seed;
            seed = seed * 1103515245u + 12345u;
            int b = (int)(seed >> (int)(seed & 15));
            if (b == 0) b = 7;
            if (a == int.MinValue && b == -1) b = 3;
            sum += a / b + a % b + (int)((uint)a / (uint)b) + (int)((uint)a % (uint)b);
            long x = (long)a * 77777 + b, y = b == 0 ? 1 : b;
            sum += x / y + x % y + (long)((ulong)x / (ulong)(uint)y);
            sum ^= x * (long)b;
        }

        Console.WriteLine(sum);
        Console.WriteLine(int.MaxValue / 3 + " " + -7 / 2 + " " + -7 % 2 + " " + 7u / 2u + " " + (-1234567890L * 98765L));
        float f = 1.5f;
        double d = 2.25;
        for (int i = 0; i < 10; i++)
        {
            f = f * 1.25f - 0.5f / (i + 1);
            d = d * 1.5 + Math.Sqrt(i) - 1.0 / (i + 3);
        }

        Console.WriteLine(f);
        Console.WriteLine(d);
        Console.WriteLine((int)(d * 1000) + " " + (long)(f * 1e6f) + " " + (float)d + " " + (double)f);
        Console.WriteLine(Math.Sin(1.0) + " " + MathF.Cos(0.5f) + " " + Math.Pow(2, 0.5));
        """;

    [Lx106QemuFact]
    public async Task Division_longs_floats_and_doubles_print_what_dotnet_prints()
    {
        await PrintsWhatDotnetPrints("Arithmetic", Arithmetic);
    }

    [Lx106QemuFact]
    public async Task Objects_strings_and_the_collector_print_what_dotnet_prints()
    {
        // 20000 strings of garbage, more than the 56 KB heap holds many times over: the collector frees them (its root scan
        // sees the call0 frames); then 150 kept in a list
        await PrintsWhatDotnetPrints("Objects", """
            using System;
            using System.Collections.Generic;

            string last = "";
            for (int i = 0; i < 20000; i++)
            {
                last = "garbage " + i + " " + (i * 31 % 97);
            }

            Console.WriteLine(last);
            var list = new List<string>(160);   // its room at once: a non-moving heap's holes may hold no bigger array later
            for (int i = 0; i < 1500; i++)
            {
                var text = "item " + i + " " + (i * 31 % 97);
                if (i % 10 == 0)
                {
                    list.Add(text);
                }
            }

            var total = 0;
            foreach (var item in list)
            {
                total += item.Length;
            }

            Console.WriteLine(list.Count + " " + total + " " + list[list.Count - 1]);
            """);
    }

    [Lx106QemuFact]
    public async Task A_failure_says_dotnets_message_and_stops_at_the_failure_stop()
    {
        var elf = Esp8266Programs.BuildForQemu("""
            using System;

            int[] numbers = new int[3];
            Console.WriteLine("before");
            numbers[Index.Value] = 1;
            Console.WriteLine("after");

            static class Index
            {
                public static int Value = 3;
            }
            """, "Fails", _scratch);

        var run = await Lx106Qemu.RunAsync(elf, Limit);

        Assert.Equal(134, run.ExitCode);
        Assert.Equal("before\r\nUnhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array.\r\n", run.Text);
    }

    public static TheoryData<string> Corpus => [.. ConformancePrograms.All.Select(program => program.Name)];

    [Lx106QemuTheory]
    [MemberData(nameof(Corpus))]
    public async Task Each_program_of_the_corpora_the_target_takes_prints_what_dotnet_prints(string program)
    {
        try
        {
            await PrintsWhatDotnetPrints(program.Replace('/', '_'), ConformancePrograms.Source(program));
        }
        catch (ChipSharpException e) when (BackendSkips.Classify(e.Message) is var reason && reason != BackendSkips.Other)
        {
            // the target does not take it, for a reason the backend suite knows (too big, no heap for it, ...)
            output.WriteLine($"{program}: not taken ({reason}): {e.Message}");
        }
    }

    private async Task PrintsWhatDotnetPrints(string name, string source)
    {
        var elf = Esp8266Programs.BuildForQemu(source, name, Path.Combine(_scratch, name));
        var run = await Lx106Qemu.RunAsync(elf, Limit);
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile([source, StringPrograms.Utf8Console], name), name,
            Path.Combine(_scratch, "dotnet", name));

        Assert.True(run.ExitCode == dotnet.ExitCode, $"{name}: {run}\n.NET: {dotnet}");
        Assert.Equal(dotnet.Text, run.Text);
    }
}

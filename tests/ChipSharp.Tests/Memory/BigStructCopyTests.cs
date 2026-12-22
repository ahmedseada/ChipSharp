using System.Text.RegularExpressions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Memory;

/// <summary>
/// Structs of a kilobyte or more are bytes in memory, copied with memcpy and passed and returned by the address of a copy
/// (LlvmMemoryValues): taken and returned, swapped, through a try block, a delegate, an interface and a list, they print on
/// the simulated Pico and ESP32-C3, and on the PC, what .NET prints; Main, which copies them, stays out of chipsharp_entry in
/// a program with a heap, and a struct too big for the Pico's stack in it says "Stack overflow."; Structs/Large at 2 KB
/// builds for the ESP32, and runs as on .NET.
/// </summary>
public sealed class BigStructCopyTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>A struct of 2 KB copied in Main, with a heap (a list) or without.</summary>
    private static string CopiedInMain(bool heap) => $$"""
        using System;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;

        class Program
        {
            static Big s_kept;

            static void Main()
            {
                {{(heap ? "var list = new List<int> { 3 }; var k = list[0];" : "var k = 3;")}}
                Big b = default;
                b[k] = 7;
                s_kept = b;
                var c = s_kept;
                c[k + 1] = 9;
                Console.WriteLine(c[k] + c[k + 1] + s_kept[k + 1]);
            }
        }

        [InlineArray(2048)]
        struct Big { byte e; }
        """;

    [Fact]
    public void Main_that_copies_big_structs_stays_out_of_line_with_a_heap_and_not_without()
    {
        var withHeap = LlvmSamples.Define(Generate(CopiedInMain(heap: true), "pico"), "Program_Main");
        var without = LlvmSamples.Define(Generate(CopiedInMain(heap: false), "pico"), "Program_Main");

        Assert.StartsWith("define internal void @Program_Main() nounwind noinline {", withHeap);
        Assert.StartsWith("define internal void @Program_Main() nounwind {", without);

        // both check the stack in their frame, before they clear their slots
        Assert.Contains("br i1 %stack.low, label %stack_overflow, label %slots", withHeap);
        Assert.Contains("br i1 %stack.low, label %stack_overflow, label %slots", without);
    }

    /// <summary>
    /// A struct of 1112 bytes through a try block, a delegate, an interface and a list: what each sees of it, as hashes.
    /// </summary>
    private const string Through = """
        using System;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;

        Frame a = default;
        a.Fill(3);
        try
        {
            a = P.Throw(a, 0);
            a = P.Throw(a, 1);
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine(P.Hash(a));
        }

        Func<Frame, int> f = x => { x.Data[0]++; return P.Hash(x); };
        Console.WriteLine($"{f(a)} {f(a)} {P.Hash(a)}");
        IStep step = new Doubler();
        var b = step.Step(a);
        Console.WriteLine($"{P.Hash(b)} {P.Hash(a)}");
        var list = new List<Frame> { a, b };
        list[0] = b;
        var c = list[1];
        c.Id = 5;
        list.Add(c);
        Console.WriteLine($"{P.Hash(list[0])} {P.Hash(list[1])} {P.Hash(list[2])} {list.Count}");

        interface IStep
        {
            Frame Step(Frame frame);
        }

        sealed class Doubler : IStep
        {
            public Frame Step(Frame frame)
            {
                for (var i = 0; i < 1100; i++) frame.Data[i] = (byte)(frame.Data[i] * 2 + 1);
                frame.Id++;
                return frame;
            }
        }

        struct Frame
        {
            public int Id;
            public Buf Data;
            public long End;

            public void Fill(int k)
            {
                Id = k;
                End = k * 1000000007L;
                for (var i = 0; i < 1100; i++) Data[i] = (byte)(i * k + 1);
            }
        }

        [InlineArray(1100)]
        struct Buf { byte e; }

        static class P
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Hash(Frame x)
            {
                var h = x.Id;
                for (var i = 0; i < 1100; i++) h = h * 31 + x.Data[i];
                return h ^ (int)x.End;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Frame Throw(Frame x, int n)
            {
                x.Id += 11;
                if (n == 1) throw new InvalidOperationException();
                return x;
            }
        }
        """;

    [SimulatorTheory]
    [InlineData("pico")]
    [InlineData("esp32c3")]
    public async Task A_1_KB_struct_through_a_try_block_a_delegate_an_interface_and_a_list_prints_what_dotnet_prints(string chip)
    {
        var dotnet = await DotnetAsync(Through, "Through");
        var image = await ChipRuns.BuildAsync(Through, "Through", chip, Path.Combine(_scratch, chip));

        var run = await ChipRuns.RunAsync(chip, image, 4_000);
        output.WriteLine(run.ToString());

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet, run.Console);
    }

    /// <summary>The reviewer's program of structs of 1116 bytes: swapped, mixed with itself, copied, through a ref, a try block and a delegate.</summary>
    private const string RemoteCheck = """
        using System;
        using System.Runtime.CompilerServices;

        Frame a = default, b = default;
        a.Fill(3);
        b.Fill(5);
        (a, b) = (b, a);
        Console.WriteLine($"{P.Hash(a)} {P.Hash(b)}");
        a = P.Mix(a, a, 7);
        Console.WriteLine(P.Hash(a));
        var c = a;
        a.Data[9] = 1;
        Console.WriteLine($"{P.Hash(c) == P.Hash(a)} {P.Hash(c)}");
        a = P.Swap(ref a, a);
        Console.WriteLine(P.Hash(a));
        try { b = P.Throw(b, 0); b = P.Throw(b, 1); } catch (InvalidOperationException) { Console.WriteLine(P.Hash(b)); }
        Func<Frame, int> f = x => { x.Data[0]++; return P.Hash(x); };
        Console.WriteLine($"{f(c)} {f(c)}");

        struct Frame
        {
            public int Id;
            public Buf Data;
            public long End;

            public void Fill(int k)
            {
                Id = k;
                End = k * 1000000007L;
                for (var i = 0; i < 1100; i++) Data[i] = (byte)(i * k + 1);
            }
        }

        [InlineArray(1100)]
        struct Buf { byte e; }

        static class P
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static int Hash(Frame x) { var h = x.Id; for (var i = 0; i < 1100; i++) h = h * 31 + x.Data[i]; return h ^ (int)x.End; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Frame Mix(Frame x, in Frame y, int k) { for (var i = 0; i < 1100; i++) x.Data[i] = (byte)(x.Data[i] * k + y.Data[1099 - i]); x.End--; return x; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Frame Swap(ref Frame r, Frame v) { r.Id = 99; r.Data[3] = 0; v.Id += r.Id; return v; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static Frame Throw(Frame x, int n) { x.Id += 11; if (n == 1) throw new InvalidOperationException(); return x; }
        }
        """;

    /// <summary>It needs some 16 KB of stack: the ESP32-C3's, not the Pico's.</summary>
    [SimulatorFact]
    public async Task The_reviewers_program_prints_what_dotnet_prints_on_the_ESP32_C3()
    {
        var dotnet = await DotnetAsync(RemoteCheck, "RemoteCheck");
        var image = await ChipRuns.BuildAsync(RemoteCheck, "RemoteCheck", "esp32c3", _scratch);

        var run = await ChipRuns.RunAsync("esp32c3", image, 4_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet, run.Console);
    }

    [HostFact]
    public async Task The_reviewers_program_prints_what_dotnet_prints_on_the_PC()
    {
        var dotnet = await DotnetAsync(RemoteCheck, "RemoteCheck");
        var program = await ChipBuilds.CliBuildAsync(RemoteCheck, "RemoteCheck", "host", _scratch, ".exe");

        var run = await HostRun.RunAsync(program, [], _scratch);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet, run.Text);
    }

    [SimulatorFact]
    public async Task On_the_Pico_a_9000_byte_struct_in_Main_with_a_heap_says_Stack_overflow()
    {
        var image = await ChipRuns.BuildAsync("""
            using System;
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;

            class Program
            {
                static Big s_kept;

                static void Main()
                {
                    var list = new List<int> { 3 };
                    Big b = default;
                    for (var i = 0; i < 9000; i++) b[i] = (byte)(i * list[0]);
                    s_kept = b;
                    var c = s_kept;
                    Console.WriteLine(c[8999] + s_kept[17]);
                }
            }

            [InlineArray(9000)]
            struct Big { byte e; }
            """, "Huge", "pico", _scratch);

        var run = await ChipRuns.RunAsync("pico", image, 2_000);

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("Stack overflow.\r\n", run.Console);
        Assert.Contains("hit a breakpoint", run.Output);
    }

    /// <summary>Structs/Large with its struct grown to 2 KB (40 longs, a byte and 1712 more): it builds for the ESP32, and runs as on .NET.</summary>
    [SimulatorFact]
    public async Task Structs_Large_at_2_KB_builds_for_the_ESP32_and_prints_what_dotnet_prints()
    {
        var large = StructPrograms.Large.Replace("public byte Tag;", "public byte Tag; public Pad More;", StringComparison.Ordinal)
            .Replace("class Program", """
            [System.Runtime.CompilerServices.InlineArray(1712)]
            struct Pad { byte e; }

            class Program
            """, StringComparison.Ordinal);
        Assert.Contains("public Pad More;", large);
        var dotnet = await DotnetAsync(large, "Large");
        var image = await ChipRuns.BuildAsync(large, "Large", "esp32", _scratch);

        var run = await ChipRuns.RunAsync("esp32", image, 2_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet, run.Console);
    }

    private async Task<string> DotnetAsync(string source, string name) =>
        (await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet-" + name)))
            .Text.ReplaceLineEndings("\r\n");

    private static string Generate(string source, string target)
    {
        var description = Targets.Load(target);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), description));
        return string.Join('\n', new LlvmCodeGenerator().Generate(module, description).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
    }
}

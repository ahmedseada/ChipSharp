using System.Globalization;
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
/// Structs of 128 bytes or more are bytes in memory, copied with memcpy and passed and returned by the address of a copy
/// (LlvmMemoryValues): taken and returned, swapped, through a try block, a delegate, an interface and a list, they print on
/// the simulated Pico and ESP32-C3, and on the PC, what .NET prints, just at the limit too; Main, which copies them, stays
/// out of chipsharp_entry in a program with a heap, and a struct too big for the Pico's stack in it says "Stack overflow."; Structs/Large at 2 KB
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

    /// <summary>The limit on every chip but an AVR: a struct of 127 bytes is a value of LLVM's, one of 128 goes by its address.</summary>
    [Theory]
    [InlineData("pico")]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32-devkitc")]
    public void A_struct_of_127_bytes_is_a_value_and_one_of_128_goes_by_its_address(string target)
    {
        var ll = Generate("""
            using System;
            using System.Runtime.CompilerServices;

            Console.WriteLine(P.Take127(P.Make127(3)) + P.Take128(P.Make128(4)));

            static class P
            {
                [MethodImpl(MethodImplOptions.NoInlining)] public static S127 Make127(int k) { S127 s = default; s[k] = 7; return s; }
                [MethodImpl(MethodImplOptions.NoInlining)] public static int Take127(S127 x) => x[3] + x[126];
                [MethodImpl(MethodImplOptions.NoInlining)] public static S128 Make128(int k) { S128 s = default; s[k] = 7; return s; }
                [MethodImpl(MethodImplOptions.NoInlining)] public static int Take128(S128 x) => x[4] + x[127];
            }

            [InlineArray(127)] struct S127 { byte e; }
            [InlineArray(128)] struct S128 { byte e; }
            """, target);

        Assert.Contains("define internal %struct.S127 @P_Make127(i32 %p.k) ", ll, StringComparison.Ordinal);
        Assert.Contains("define internal i32 @P_Take127(%struct.S127 %p.x) ", ll, StringComparison.Ordinal);
        Assert.Contains("define internal void @P_Make128(ptr noalias %result, i32 %p.k) ", ll, StringComparison.Ordinal);
        Assert.Contains("define internal i32 @P_Take128(ptr noalias readonly captures(none) %p.x) ", ll, StringComparison.Ordinal);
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

    /// <summary>The same with a struct of 128 bytes, the first that goes by its address, and of 256.</summary>
    [SimulatorTheory]
    [InlineData("pico", 128)]
    [InlineData("pico", 256)]
    [InlineData("esp32c3", 128)]
    [InlineData("esp32c3", 256)]
    [InlineData("esp32", 128)]
    public async Task A_struct_at_the_limit_through_a_try_block_a_delegate_an_interface_and_a_list_prints_what_dotnet_prints(
        string chip, int size)
    {
        var source = Through.Replace("1100", (size - 16).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var dotnet = await DotnetAsync(source, "Through");
        var image = await ChipRuns.BuildAsync(source, "Through", chip, Path.Combine(_scratch, chip));

        var run = await ChipRuns.RunAsync(chip, image, 4_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet, run.Console);
    }

    /// <summary>
    /// A line of text of SIZE bytes, passed, changed, joined and kept in an array (r/memcpy-256's mid.cs): as LLVM's values
    /// Espressif's clang did not compile it for the ESP32 at 384 bytes and more.
    /// </summary>
    private const string TextLines = """
        using System;
        // structs of 128 bytes as programs pass them today: a line of text with its length, a small matrix, a page of a chip's memory
        using System.Runtime.CompilerServices;
        var line = Line.Of(Kept.Seed + 7); line = Upper(line); Console.WriteLine(line.Length); Console.WriteLine(Hash(line)); line = Joined(line, Line.Of(3)); Console.WriteLine(Hash(line)); Console.WriteLine(Longer(line, Line.Of(99)).Length);
        for (var i = 0; i < 4; i++) { Kept.Lines[i] = Line.Of(i * 1000); if (Hash(Kept.Lines[i]) > Hash(line)) line = Kept.Lines[i]; } Console.WriteLine(Hash(line)); Kept.Lines[0] = line; Console.WriteLine(Hash(Kept.Lines[0]) - Hash(Kept.Lines[1]));
        static Line Upper(Line l) { for (var i = 0; i < l.Length; i++) if (l.Text[i] >= 'a') l.Text[i] -= 32; return l; }
        static Line Joined(Line a, Line b) { for (var i = 0; i < b.Length && a.Length < Line.Room; i++) a.Text[a.Length++] = b.Text[i]; return a; }
        static Line Longer(Line a, Line b) => a.Length >= b.Length ? a : b;
        static int Hash(Line l) { var h = l.Length; for (var i = 0; i < l.Length; i++) h = h * 31 + l.Text[i]; return h; }
        struct Line { public const int Room = SIZE - 4; public int Length; public Chars Text; public static Line Of(int n) { Line l = default; "value of "u8.CopyTo(((Span<byte>)l.Text)); l.Length = 9; do { l.Text[l.Length++] = (byte)('a' + n % 10); n /= 10; } while (n > 0); return l; } }
        [InlineArray(Line.Room)] struct Chars { byte e; }
        static class Kept { public static readonly Line[] Lines = new Line[4]; public static volatile int Seed; }
        """;

    [SimulatorTheory]
    [InlineData("esp32", 384)]
    [InlineData("pico", 128)]
    public async Task Lines_of_text_passed_around_print_what_dotnet_prints(string chip, int size)
    {
        var source = TextLines.Replace("SIZE", size.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var dotnet = await DotnetAsync(source, "TextLines");
        var image = await ChipRuns.BuildAsync(source, "TextLines", chip, Path.Combine(_scratch, chip));

        var run = await ChipRuns.RunAsync(chip, image, 4_000);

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

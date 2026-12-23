using System.Text.RegularExpressions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Llvm;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Tir;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Memory;

/// <summary>
/// A function with large arrays asks for their room before its frame exists (<see cref="LlvmStackChecks"/>,
/// LlvmStackCheck.BeforeFrame): from 256 bytes of arrays (64 on an AVR, whose margin is 128 bytes) it is two, one under its
/// own symbol with no frame that compares the stack pointer with the limit plus the arrays' bytes, and the part with the
/// frame, ".frame", kept out of line; arrays and structs under 64 bytes, and numbers, do not count; a recursive function with
/// small slots checks in its frame as before; on an AVR one that takes arguments on the stack stays one. And on the simulated
/// Pico, ESP32-C3, ESP32, CH32V003 and Uno, a program whose array does not fit says "Stack overflow." with the stack pointer
/// never below the stack's bottom and the static below the stack intact: in a method, in Main with a heap, in a try block
/// and in an interrupt handler.
/// </summary>
public sealed class StackCheckFirstTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the .ll

    /// <summary>A program whose F, not inlined, has <paramref name="body"/>.</summary>
    private static string WithF(string body, string parameters = "int k", string returns = "int", string call = "F(3)") => $$"""
        using System;
        using System.Runtime.CompilerServices;

        class Program
        {
            static void Main()
            {
                Console.WriteLine({{call}});
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static {{returns}} F({{parameters}})
            {
                {{body}}
            }
        }
        """;

    private static string Array(int bytes) =>
        $"Span<byte> a = stackalloc byte[{bytes}]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; return s;";

    [Fact]
    public void From_256_bytes_of_arrays_a_function_checks_the_limit_plus_its_arrays_before_its_frame_out_of_line()
    {
        var ll = Generate(WithF(Array(256)), "pico");

        var check = LlvmSamples.Define(ll, "Program_F");
        Assert.Matches(@"^define internal i32 @Program_F\(i32 %p\.k\) nounwind \{\ncheck:\n", check);
        Assert.Contains("  %stack.pointer = call ptr @llvm.stacksave.p0()\n" +
            "  %stack.low = icmp ult ptr %stack.pointer, getelementptr (i8, ptr @__chipsharp_stack_limit, i32 256)\n" +
            "  br i1 %stack.low, label %stack_overflow, label %frame\n", check);
        Assert.Contains("frame:\n  %result = tail call i32 @Program_F.frame(i32 %p.k)\n  ret i32 %result\n", check);
        Assert.Contains("stack_overflow:\n  call void @chipsharp_stack_overflow()\n  unreachable\n", check);
        Assert.DoesNotContain("alloca", check);

        var frame = LlvmSamples.Define(ll, "Program_F.frame");
        Assert.StartsWith("define internal i32 @Program_F.frame(i32 %p.k) nounwind noinline {\n", frame);
        Assert.Contains("alloca [256 x i8]", frame);
        Assert.DoesNotContain("stacksave", frame);
    }

    [Fact]
    public void At_255_bytes_it_stays_one_function_with_no_check_of_its_arrays_before_its_frame()
    {
        var ll = Generate(WithF(Array(255)), "pico");

        var f = LlvmSamples.Define(ll, "Program_F");
        Assert.DoesNotContain("Program_F.frame", ll);
        Assert.Contains("alloca [255 x i8]", f);
        Assert.DoesNotContain("getelementptr (i8, ptr @__chipsharp_stack_limit", ll);
        Assert.DoesNotContain("noinline", f.Split('\n')[0]);

        // a function whose slots, all together, come to 256 bytes or more still checks in its frame, as it did
        Assert.Contains("  %stack.low = icmp ult ptr %stack.pointer, @__chipsharp_stack_limit\n", f);
    }

    [Fact]
    public void Arrays_of_new_count_as_stackalloc_does()
    {
        var below = Generate(WithF("var a = new byte[255]; a[k] = 1; return a[k + 1];"), "pico");
        var from = Generate(WithF("var a = new byte[256]; a[k] = 1; return a[k + 1];"), "pico");

        Assert.DoesNotContain("Program_F.frame", below);
        Assert.Contains("getelementptr (i8, ptr @__chipsharp_stack_limit, i32 256)", LlvmSamples.Define(from, "Program_F"));
        Assert.Contains("alloca [256 x i8]", LlvmSamples.Define(from, "Program_F.frame"));
    }

    [Fact]
    public void Arrays_under_64_bytes_and_numbers_do_not_count_and_four_of_64_do()
    {
        var small = Generate(WithF("""
            Span<byte> a = stackalloc byte[63], b = stackalloc byte[63], c = stackalloc byte[63], d = stackalloc byte[63], e = stackalloc byte[63];
            long x = k, y = k * 2, z = k * 3;
            a[k] = 1; b[k] = 2; c[k] = 3; d[k] = 4; e[k] = 5;
            return (int)(a[k] + b[k] + c[k] + d[k + 1] + e[k] + x * y * z);
            """), "pico");
        var four = Generate(WithF("""
            Span<byte> a = stackalloc byte[64], b = stackalloc byte[64], c = stackalloc byte[64], d = stackalloc byte[64];
            a[k] = 1; b[k] = 2; c[k] = 3; d[k] = 4;
            return a[k] + b[k] + c[k] + d[k + 1];
            """), "pico");

        // 315 bytes of arrays of 63 and 24 of numbers: no part with a frame, the check in the frame as before
        Assert.DoesNotContain("Program_F.frame", small);
        Assert.DoesNotContain("getelementptr (i8, ptr @__chipsharp_stack_limit", small);
        Assert.Equal(5, Regex.Count(LlvmSamples.Define(small, "Program_F"), @"alloca \[63 x i8\]"));

        Assert.Contains("getelementptr (i8, ptr @__chipsharp_stack_limit, i32 256)", LlvmSamples.Define(four, "Program_F"));
        Assert.Equal(4, Regex.Count(LlvmSamples.Define(four, "Program_F.frame"), @"alloca \[64 x i8\]"));
    }

    [Fact]
    public void A_recursive_function_with_small_slots_checks_in_its_frame_after_them_as_before()
    {
        var ll = Generate(WithF("Span<byte> a = stackalloc byte[8]; a[k & 7] = (byte)k; return k == 0 ? 0 : F(k - 1) * 3 + a[k & 7];"),
            "pico");

        var f = LlvmSamples.Define(ll, "Program_F");
        Assert.DoesNotContain("Program_F.frame", ll);
        Assert.Matches(@"(?s)alloca \[8 x i8\].*%stack\.pointer = call ptr @llvm\.stacksave\.p0\(\)\n" +
            @"  %stack\.low = icmp ult ptr %stack\.pointer, @__chipsharp_stack_limit\n" +
            @"  br i1 %stack\.low, label %stack_overflow, label %IL_0000\n", f);
    }

    [Fact]
    public void Main_with_large_arrays_and_a_heap_checks_before_its_frame_too()
    {
        var ll = Generate("""
            using System;
            using System.Collections.Generic;

            var list = new List<int> { 1, 2 };
            Span<byte> a = stackalloc byte[300];
            for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * list[1]);
            var t = 0;
            foreach (var b in a) t += b;
            Console.WriteLine(t);
            """, "pico");

        var main = Regex.Match(ll, @"(?ms)^define internal void @(\S+)\(\) nounwind \{\ncheck:\n.*?\n}\n");
        Assert.True(main.Success, ll);
        Assert.Contains("getelementptr (i8, ptr @__chipsharp_stack_limit, i32 300)", main.Value);
        Assert.Contains("alloca [300 x i8]", LlvmSamples.Define(ll, main.Groups[1].Value + ".frame"));
    }

    [Fact]
    public void An_interrupt_handler_with_large_arrays_checks_before_its_frame()
    {
        var ll = Generate("""
            using System;
            using ChipSharp.Hardware;

            class Program
            {
                static volatile int s_done;

                static void Main()
                {
                    Timing.EveryMilliseconds(5);
                    while (s_done == 0)
                    {
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Span<byte> a = stackalloc byte[300];
                    for (var i = 0; i < a.Length; i++) a[i] = (byte)i;
                    s_done = a[7] + 1;
                }
            }
            """, "pico");

        Assert.Contains("getelementptr (i8, ptr @__chipsharp_stack_limit, i32 300)", LlvmSamples.Define(ll, "Program_Tick"));
        Assert.StartsWith("define internal void @Program_Tick.frame() nounwind noinline {", LlvmSamples.Define(ll, "Program_Tick.frame"));
    }

    /// <summary>An exported function (an interrupt's entry, which the vector table names) keeps its symbol on the part that checks.</summary>
    [Fact]
    public void An_exported_function_keeps_its_symbol_and_linkage_on_the_part_that_checks()
    {
        var module = TirSamples.WithMain(new TirModule("Test"));
        var entry = module.AddFunction("<Interrupt timer>", TirType.Void);
        entry.ExportName = "chipsharp_isr_test";
        var type = new TirArrayType(TirType.I8, 300);
        var slot = entry.AddSlot("big", type);
        var ir = new TirBuilder(entry.AddBlock("entry"));
        ir.Store(slot, ir.Zero(type));
        ir.Return();

        var ll = Assert.Single(new LlvmCodeGenerator().Generate(module, LlvmTargets.Pico).Files).Content;

        Assert.StartsWith("define void @chipsharp_isr_test() nounwind {\ncheck:\n", LlvmSamples.Define(ll, "chipsharp_isr_test"));
        Assert.Contains("getelementptr (i8, ptr @__chipsharp_stack_limit, i32 300)", LlvmSamples.Define(ll, "chipsharp_isr_test"));
        Assert.StartsWith("define internal void @chipsharp_isr_test.frame() nounwind noinline {",
            LlvmSamples.Define(ll, "chipsharp_isr_test.frame"));
    }

    [Fact]
    public void On_an_AVR_from_64_bytes_with_an_address_of_16_bits_and_63_not_at_all()
    {
        var from = Generate(WithF(Array(64)), "uno");
        var below = Generate(WithF(Array(63)), "uno");

        Assert.Contains("  %stack.low = icmp ult ptr %stack.pointer, getelementptr (i8, ptr @__chipsharp_stack_limit, i16 64)\n",
            LlvmSamples.Define(from, "Program_F"));
        Assert.Contains(" @Program_F.frame(i32 %p.k) nounwind noinline ", from);
        Assert.DoesNotContain("Program_F.frame", below);
        Assert.DoesNotContain("stacksave", LlvmSamples.Define(below, "Program_F"));
    }

    [Fact]
    public void On_an_AVR_a_function_that_takes_arguments_on_the_stack_stays_one_and_checks_in_its_frame()
    {
        var ll = Generate(WithF(
            "Span<byte> a = stackalloc byte[64]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); long s = l + m + n + o + p + q + r; foreach (var b in a) s += b; return s;",
            "long k, long l, long m, long n, long o, long p, long q, long r", "long", "F(3, 4, 5, 6, 7, 8, 9, 10)"), "uno");

        var f = LlvmSamples.Define(ll, "Program_F");
        Assert.DoesNotContain("Program_F.frame", ll);
        Assert.Matches(@"(?s)alloca \[64 x i8\].*%stack\.pointer = call ptr @llvm\.stacksave\.p0\(\).*br i1 %stack\.low, label %stack_overflow, label %slots\n", f);
    }

    [Fact]
    public void The_PC_checks_nothing()
    {
        var ll = Generate(WithF(Array(4_000)), "host");

        Assert.DoesNotContain("stacksave", ll);
        Assert.DoesNotContain(".frame", ll);
    }

    // ---- on the simulated chips

    /// <summary>The bytes of the array of each chip: more than its stack has room for.</summary>
    private static int Size(string chip) => chip switch
    {
        "pico" => 270_000,
        "esp32c3" or "esp32" => 400_000,
        "ch32v003" => 2_100,
        _ => 2_896,                                              // the Uno: more than its 2 KB of RAM
    };

    /// <summary>True for a chip with a heap (the Pico, the ESP32-C3, the ESP32); the CH32V003 and the Uno have none.</summary>
    private static bool HasHeap(string chip) => chip is "pico" or "esp32c3" or "esp32";

    /// <summary>
    /// A static of 200 bytes below the stack, 165 in each from the static constructor, and an array of <paramref name="size"/>
    /// bytes asked for where <paramref name="mode"/> says: a method, Main (with a heap where the chip has one), a method with
    /// a try block (try/catch with a heap, try/finally without), an interrupt handler. Prints start and the bytes of 165 before.
    /// </summary>
    private static string Canary(string mode, int size, bool heap) => $$"""
        using System;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int s_done, s_index = 3;

            static void Main()
            {
                {{(mode != "main" ? "" : heap ? $"var list = new List<int> {{ 3 }}; Span<byte> big = stackalloc byte[{size}];"
                    : $"Span<int> list = stackalloc int[1]; list[0] = 3; Span<byte> big = stackalloc byte[{size}];")}}
                Console.WriteLine("start");
                Console.WriteLine(Kept.Whole());
                {{mode switch
                {
                    "main" => "for (var i = 0; i < big.Length; i++) big[i] = (byte)(i * list[0]); var t = 0; foreach (var b in big) t += b; Console.WriteLine(t);",
                    "handler" => "Timing.EveryMilliseconds(5); while (s_done == 0) { } Console.WriteLine(s_done);",
                    _ => "Console.WriteLine(Work(3));",
                }}}
                Console.WriteLine(Kept.Whole());
                Console.WriteLine("end");
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int Work(int k)
            {
                {{(mode == "try"
                    ? $"var n = 0; try {{ var a = new byte[{size}]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); foreach (var b in a) n += b; }} " +
                        (heap ? "catch (InvalidOperationException) { n = -1; }" : "finally { s_done++; }") + " return n;"
                    : $"var a = new byte[{size}]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; return s;")}}
            }

            [Interrupt(Event.Timer)]
            static void Tick()
            {
                {{(mode == "handler" ? $"Span<byte> a = stackalloc byte[{size}]; for (var i = 0; i < a.Length; i++) a[i] = (byte)i; s_done = a[s_index & 63] + 1;" : "s_done = 1;")}}
            }
        }

        static class Kept
        {
            public static Buf Data;

            static Kept()
            {
                for (var i = 0; i < 200; i++)
                {
                    Data[i] = 165;
                }
            }

            public static int Whole()
            {
                var n = 0;
                for (var i = 0; i < 200; i++)
                {
                    n += Data[i] == 165 ? 1 : 0;
                }

                return n;
            }
        }

        [InlineArray(200)]
        struct Buf { byte e; }
        """;

    public static TheoryData<string, string> ChipsAndModes()
    {
        var data = new TheoryData<string, string>();
        foreach (var chip in new[] { "pico", "esp32c3", "esp32", "ch32v003", "uno" })
        {
            foreach (var mode in new[] { "method", "main", "try", "handler" })
            {
                data.Add(chip, mode);
            }
        }

        return data;
    }

    [SimulatorTheory]
    [MemberData(nameof(ChipsAndModes))]
    public async Task An_array_too_big_for_the_stack_says_Stack_overflow_with_the_static_below_the_stack_intact(string chip, string mode)
    {
        var image = await ChipRuns.BuildAsync(Canary(mode, Size(chip), HasHeap(chip)), "Canary" + char.ToUpperInvariant(mode[0]) + mode[1..], chip,
            Path.Combine(_scratch, chip));
        var symbols = ChipRuns.Symbols(image);

        var run = await ChipRuns.RunAsync(chip, image, 2_000);
        output.WriteLine(run.ToString());

        Assert.Equal(3, run.ExitCode);
        Assert.Equal(mode == "main" ? "Stack overflow.\r\n" : "start\r\n200\r\nStack overflow.\r\n", run.Console);
        Assert.True(run.LowestStack >= symbols["__chipsharp_stack_bottom"],
            $"the stack pointer went down to {run.LowestStack}, the stack's bottom is {symbols["__chipsharp_stack_bottom"]}");
        if (run.Read is { } read)
        {
            Assert.True(symbols.ContainsKey("Kept_Data"), string.Join(", ", symbols.Keys.Where(key => key.Contains("Kept"))));
            Assert.Equal(Enumerable.Repeat((byte)165, 200), read(symbols["Kept_Data"], 200));
        }
    }

    [SimulatorFact]
    public async Task On_the_Uno_an_endless_recursion_says_Stack_overflow_with_the_static_intact()
    {
        var image = await ChipRuns.BuildAsync("""
            using System;
            using System.Runtime.CompilerServices;

            static class Program
            {
                static int Depth(int n)
                {
                    if (n == 0)
                    {
                        return 0;
                    }

                    int below = Depth(n + 1);
                    return below * 3 + n;
                }

                static void Main()
                {
                    for (var i = 0; i < 200; i++)
                    {
                        Kept.Data[i] = 165;
                    }

                    var whole = 0;
                    for (var i = 0; i < 200; i++)
                    {
                        whole += Kept.Data[i] == 165 ? 1 : 0;
                    }

                    Console.WriteLine("start");
                    Console.WriteLine(whole);
                    Console.WriteLine(Depth(1));
                }
            }

            static class Kept
            {
                public static Buf Data;
            }

            [InlineArray(200)]
            struct Buf { byte e; }
            """, "Endless", "uno", _scratch);
        var symbols = ChipRuns.Symbols(image);

        var run = await ChipRuns.RunAsync("uno", image, 2_000);

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("start\r\n200\r\nStack overflow.\r\n", run.Console);
        Assert.Equal(Enumerable.Repeat((byte)165, 200), run.Read!(symbols["Kept_Data"], 200));
        Assert.True(run.LowestStack >= symbols["__chipsharp_stack_bottom"], run.ToString());
    }

    /// <summary>
    /// A function that returns a struct of 400 bytes, all of it read, on the CH32V003's stack of a few hundred bytes more: it checks
    /// in its own frame, and fits.
    /// </summary>
    [SimulatorFact]
    public async Task On_the_CH32V003_a_400_byte_struct_taken_and_returned_still_fits()
    {
        var image = await ChipRuns.BuildAsync("""
            using System;
            using System.Runtime.CompilerServices;

            Console.WriteLine("start");
            for (var i = 0; i < Kept.Canary.Length; i++) Kept.Canary[i] = 165;
            Console.WriteLine(Kept.Whole());
            Kept.Two = Make(7, 11, 13, 17);
            var sum = 0;
            for (var i = 0; i < 400; i++) sum = sum * 3 + Kept.Two[i];
            Console.WriteLine(sum);
            Console.WriteLine(Kept.Two[3]);
            Console.WriteLine("end");

            static Big Make(int k, int m, int n, int o)
            {
                Big r = default;
                for (var i = 0; i < 400; i++) r[i] = (byte)(i * k + (i ^ m) - n * (i & 3) + (i % 7) * o + r[(i * 5) & 63]);
                return r;
            }

            static class Kept
            {
                public static readonly byte[] Canary = new byte[100];
                public static Big Two;

                public static int Whole()
                {
                    var n = 0;
                    foreach (var b in Canary) if (b == 165) n++;
                    return n;
                }
            }

            [InlineArray(400)]
            struct Big { byte e; }
            """, "ValueOver", "ch32v003", _scratch);

        var run = await ChipRuns.RunAsync("ch32v003", image, 2_000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("start\r\n100\r\n1101006139\r\n41\r\nend\r\n", run.Console);
    }

    private static string Generate(string source, string target)
    {
        var description = Targets.Load(target);
        var module = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), description));
        return string.Join('\n', new LlvmCodeGenerator().Generate(module, description).Files
            .Where(file => file.FileName.EndsWith(".ll", StringComparison.Ordinal)).Select(file => file.Content));
    }
}

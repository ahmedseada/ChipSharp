using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Padauk;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm8;

/// <summary>
/// The STM8's large arrays and struct copies on the stack (the c code generator through SDCC): a zero of 16 bytes or more is
/// made in place by cs_clear, so SDCC makes no second copy of it; a function with 128 bytes of frame (64 when it can call
/// itself) checks before its frame exists, in a part of its own, a large struct it takes passed on by its address, and the
/// check counts the copies that remain and the arguments it pushes; two kinds of function stay one part. The PDK14 clears in
/// place only in its __reentrant functions and never splits, host-c never. On the simulated STM8S103 a static of 200 bytes
/// below the stack stays whole: an array in a method, in Main and in an interrupt handler, a struct passed or copied, fit to
/// a byte or two and then stop with "Stack overflow."; so does an endless recursion. Structs/Large and a 118-byte struct
/// taken and returned compile. On the simulated PFS173, whose 8-bit stack pointer goes round at the end of its 256 bytes, a
/// recursion with a 20-byte struct finishes where it fits and stops with the variables whole where it does not.
/// </summary>
public sealed class Stm8StackCopyTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    // ---- the C for the STM8

    /// <summary>A program whose F, not inlined, has <paramref name="body"/>, and the other members <paramref name="more"/>.</summary>
    private static string WithF(string body, string more = "", string call = "F(3)") => $$"""
        using System;
        using System.Runtime.CompilerServices;

        class Program
        {
            static void Main()
            {
                Console.WriteLine({{call}});
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int F(int k)
            {
                {{body}}
            }
            {{more}}
        }

        [InlineArray(200)]
        struct Big { byte e; }

        [InlineArray(244)]
        struct Wide { byte e; }

        [InlineArray(100)]
        struct Hundred { byte e; }
        """;

    [Fact]
    public void An_array_of_400_bytes_is_cleared_where_it_is_with_no_temporary()
    {
        var c = C(WithF("var a = new byte[400]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; return s;"),
            CSdcc.Stm8s103);

        Assert.Matches(@"cs_clear\(\(uint8_t \*\)&s_\w+, 400\);", c);
        Assert.DoesNotMatch(@"struct cs_a400_i8 t\d+", c);
    }

    [Fact]
    public void Fifteen_bytes_keep_their_initializer_and_sixteen_are_cleared_in_place()
    {
        var fifteen = Definition(C(WithF("var a = new byte[15]; a[k] = 1; return a[k + 1] + a[k];"), CSdcc.Stm8s103), "Program_F");
        var sixteen = Definition(C(WithF("var a = new byte[16]; a[k] = 1; return a[k + 1] + a[k];"), CSdcc.Stm8s103), "Program_F");

        Assert.Matches(@"struct cs_a15_i8 t\d+ = \{ \{ 0 \} \};", fifteen);
        Assert.DoesNotContain("cs_clear", fifteen);
        Assert.Matches(@"cs_clear\(\(uint8_t \*\)&s_\w+, 16\);", sixteen);
        Assert.DoesNotMatch(@"struct cs_a16_i8 t\d+ =", sixteen);
    }

    [Theory]
    [InlineData(128, false, true)]
    [InlineData(127, false, false)]
    [InlineData(64, true, true)]
    [InlineData(63, true, false)]
    public void A_frame_of_128_bytes_checks_before_it_exists_and_one_that_can_call_itself_from_64(int bytes, bool recursive, bool splits)
    {
        var c = C(Frame(bytes, recursive, export: null), CSdcc.Stm8s103);

        var f = Definition(c, "Program_F");
        if (splits)
        {
            Assert.StartsWith("static void Program_F(void)\n", f);
            Assert.Matches(@"uint8_t cs_frame;\n\s*if \(\(uintptr_t\)&cs_frame < CS_STACK_LIMIT \+ \d+u\)\n\s*chipsharp_stack_overflow\(\);", f);
            Assert.Contains("Program_F_frame();", f);
            var frame = Definition(c, "Program_F_frame");
            Assert.StartsWith("static void Program_F_frame(void)\n", frame);
            Assert.DoesNotContain("cs_frame", frame);
            if (recursive)
            {
                Assert.Contains("Program_F();", frame);                          // again through the check
            }
        }
        else
        {
            Assert.DoesNotContain("Program_F_frame", c);
            Assert.Equal(recursive, f.Contains("cs_frame", StringComparison.Ordinal));  // a recursive one checks in its frame
        }
    }

    [Fact]
    public void An_exported_function_keeps_its_symbol_on_the_part_that_checks()
    {
        var c = C(Frame(200, recursive: false, export: "chipsharp_isr_test"), CSdcc.Stm8s103);

        var check = Definition(c, "chipsharp_isr_test");
        Assert.StartsWith("void chipsharp_isr_test(void)\n", check);
        Assert.Contains("cs_frame", check);
        Assert.Contains("chipsharp_isr_test_frame();", check);
        Assert.StartsWith("static void chipsharp_isr_test_frame(void)\n", Definition(c, "chipsharp_isr_test_frame"));
    }

    [Fact]
    public void A_large_struct_parameter_is_its_address_in_the_part_with_the_frame()
    {
        var c = C(WithF("Big b = default; b[3] = 7; return Take(k, b);", """
            [MethodImpl(MethodImplOptions.NoInlining)]
            static int Take(int k, Big b) { var a = new byte[100]; a[k] = b[k]; b[k]++; return b[k] * 100 + a[k] + b[199]; }
            """), CSdcc.Stm8s103);

        Assert.Contains("Program_Take_frame(cs_result, p_k, &p_b);", Definition(c, "Program_Take"));
        Assert.Contains("static void Program_Take_frame(uint32_t *cs_result, uint32_t p_k, struct Big *p_b)", c);
    }

    [Fact]
    public void A_function_that_passes_its_struct_on_and_one_with_a_parameter_behind_244_bytes_stay_one_part()
    {
        var c = C(WithF("Big b = default; b[3] = 7; Wide w = default; w[3] = 7; Big n = default; n[k] = 1; return On(k, b) + Behind(w, k) + Near(n, k);", """
            [MethodImpl(MethodImplOptions.NoInlining)]
            static int On(int k, Big b) => Take(k, b) * 2;

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int Take(int k, Big b) { b[k]++; return b[k] * 100 + b[199]; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int Behind(Wide b, int k) { b[k]++; return b[k] * 100 + b[243]; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static int Near(Big b, int k) { b[k]++; return b[k] * 100 + b[199]; }
            """), CSdcc.Stm8s103);

        Assert.Contains("cs_frame", Definition(c, "Program_On"));
        Assert.DoesNotContain("Program_On_frame", c);
        Assert.Contains("cs_frame", Definition(c, "Program_Behind"));
        Assert.DoesNotContain("Program_Behind_frame", c);

        // the same with 200 bytes before the int: two parts
        Assert.Contains("Program_Near_frame(", Definition(c, "Program_Near"));
    }

    [Fact]
    public void The_check_counts_a_copy_from_memory_to_memory_and_the_arguments_pushed()
    {
        var copied = C(WithF("Hundred a = default; a[k] = 7; s_kept = a; var c = s_kept; return c[k];", "static Hundred s_kept;"),
            CSdcc.Stm8s103);
        var passing = C(WithF("Big b = default; b[3] = 7; return Take(k, b);", """
            [MethodImpl(MethodImplOptions.NoInlining)]
            static int Take(int k, Big b) { b[k]++; return b[k] * 100 + b[199]; }
            """), CSdcc.Stm8s103);

        // two slots of 100 bytes and the copy of 100 between the static and them; a slot of 200 and the 200 pushed for Take
        Assert.InRange(CheckedBytes(Definition(copied, "Program_F")), 300, 400);
        Assert.InRange(CheckedBytes(Definition(passing, "Program_F")), 400, 500);
    }

    // ---- the C for the others

    [Fact]
    public void The_PDK14_clears_in_place_only_in_its_reentrant_functions_and_never_splits()
    {
        var pfs154 = CSdcc.With(CSdcc.Pfs154, "console", "true");
        var plain = C(WithF("var a = new byte[16]; a[k] = 1; return a[k + 1] + a[k];"), pfs154);
        var recursive = C(WithF("var a = new byte[64]; a[k & 7] = (byte)k; return k == 0 ? 0 : F(k - 1) * 3 + a[k & 7];"), pfs154);

        Assert.Matches(@"struct cs_a16_i8 t\d+ = \{ \{ 0 \} \};", Definition(plain, "Program_F"));
        Assert.DoesNotContain("cs_clear((", Definition(plain, "Program_F"));
        Assert.Contains("CS_REENTRANT", recursive);
        Assert.Matches(@"cs_clear\(\(uint8_t \*\)&s_\w+, 64\);", Definition(recursive, "Program_F"));
        Assert.Contains("cs_sp >=", Definition(recursive, "Program_F"));
        Assert.DoesNotContain("_frame(", recursive);
    }

    [Fact]
    public void Host_c_never_clears_in_place()
    {
        var c = C(WithF("var a = new byte[400]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; return s;"),
            Targets.Load("host-c"));

        Assert.DoesNotContain("cs_clear", c);
        Assert.Matches(@"struct cs_a400_i8 t\d+ = \{ \{ 0 \} \};", c);
    }

    // ---- on the simulated STM8S103

    /// <summary>
    /// stm8-canary2.cs: a static of KEEP bytes of 165 below the stack (as data from the start in MAIN), and SIZE bytes on the
    /// stack by the mode #defined first; prints start, the static's bytes of 165, a result, them again, end. (The harness's
    /// compiler had System's implicit using: <see cref="CanaryOf"/> writes it.)
    /// </summary>
    private const string Canary = """
        // a static with a pattern (KEEP bytes) below the stack, and SIZE bytes on the stack, by MODE. Prints start, the pattern's bytes, a result, the pattern's bytes, end
        using System.Runtime.CompilerServices;
        using ChipSharp.Hardware;
        Console.WriteLine("start");
        #if !MAIN
        for (var i = 0; i < Kept.Canary.Length; i++) Kept.Canary[i] = 0xA5;
        #else
        Kept.Canary[7] = 0xA5; // Main asks for its stack before anything runs: the pattern is there from the start
        #endif
        Console.WriteLine(Kept.Whole());
        #if MAIN
        Span<byte> big = stackalloc byte[SIZE]; for (var i = 0; i < big.Length; i++) big[i] = (byte)(i * 3); var t = 0; foreach (var b in big) t += b; Console.WriteLine(t);
        #elif ISR
        Timing.EveryMilliseconds(50); while (Kept.Done == 0) { } Console.WriteLine(Kept.Done);
        #else
        Console.WriteLine(Work(3));
        #endif
        Console.WriteLine(Kept.Whole());
        Console.WriteLine("end");
        #if ISR
        [Interrupt(Event.Timer)] static void Tick() { Span<byte> a = stackalloc byte[SIZE]; for (var i = 0; i < a.Length; i++) a[i] = (byte)i; Kept.Done = a[Kept.Canary[3] & 63] + 1; }
        #elif METHOD
        static int Work(int k) { var a = new byte[SIZE]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; return s; }
        #elif LOOP
        static int Work(int k) { var s = 0; for (var j = 0; j < 3; j++) { var a = new byte[SIZE]; for (var i = 0; i < a.Length; i += k) a[i] = (byte)(i * k + j); foreach (var b in a) s += b; } return s; }
        #elif PRINT
        static int Work(int k) { var a = new byte[SIZE]; for (var i = 0; i < a.Length; i++) a[i] = (byte)(i * k); var s = 0; foreach (var b in a) s += b; Console.WriteLine(s); Console.WriteLine(a[5]); return s + k; }
        #elif DEFAULT
        static int Work(int k) { Big b = default; b[k] = 7; var s = b[k + 1] + b[k]; b = default; return s * 10 + b[k]; }
        #elif PASS
        static int Work(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; return Take(k, b) + b[k]; }
        [MethodImpl(MethodImplOptions.NoInlining)] static int Take(int k, Big b) { b[k]++; return b[k] * 100 + b[SIZE - 1]; }
        #elif PASSON
        static int Work(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; return On(k, b) + b[k]; }
        [MethodImpl(MethodImplOptions.NoInlining)] static int On(int k, Big b) => Take(k, b) * 2;
        [MethodImpl(MethodImplOptions.NoInlining)] static int Take(int k, Big b) { b[k]++; return b[k] * 100 + b[SIZE - 1]; }
        #elif PASSRETURN
        static int Work(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; var c = Change(b, k); return c[k] * 100 + b[k] + c[SIZE - 1]; }
        [MethodImpl(MethodImplOptions.NoInlining)] static Big Change(Big b, int k) { b[k] = 5; return b; }
        #elif RETURN
        static int Work(int k) { var b = Give(k); return b[k] * 100 + b[SIZE - 1] + b[k + 1]; }
        [MethodImpl(MethodImplOptions.NoInlining)] static Big Give(int k) { Big b = default; b[k] = 7; b[SIZE - 1] = 9; return b; }
        #elif COPY
        static int Work(int k) { Big a = default, b = default; a[k] = 7; a[SIZE - 1] = 9; Copy(ref b, ref a); a[k] = 1; return b[k] * 100 + b[SIZE - 1] + a[k]; }
        [MethodImpl(MethodImplOptions.NoInlining)] static void Copy(ref Big to, ref Big from) { to = from; }
        #elif DEEP
        static int Work(int k) => Deep(k);
        static int Deep(int n) { Span<byte> a = stackalloc byte[SIZE]; a[n & 7] = (byte)n; var below = n == 0 ? 0 : Deep(n - 1); return below * 3 + a[n & 7] + a[(n + 1) & 7]; }
        #elif ENDLESS
        static int Work(int k) => Deep(k);
        static int Deep(int n) { Span<byte> a = stackalloc byte[SIZE]; a[n & 7] = (byte)n; var below = Deep(n + 1); return below * 3 + a[n & 7] + a[(n + 1) & 7]; }
        #elif TRY
        static int Work(int k) { Big b = default; b[1] = 7; var n = 0; try { n = 1; b[k] = 3; if (Kept.Canary[5] == 1) throw new InvalidOperationException(); n = b[2] + 2; } catch (InvalidOperationException) { n += b[3]; } return n; }
        #endif
        static class Kept
        {
        #if MAIN
            public static readonly byte[] Canary = { PATTERN };
        #else
            public static readonly byte[] Canary = new byte[KEEP];
        #endif
            public static volatile int Done;
            public static int Whole() { var n = 0; foreach (var b in Canary) if (b == 0xA5) n++; return n; }
        }
        [InlineArray(SIZE)] struct Big { byte e; }
        """;

    /// <summary>The program in <paramref name="mode"/> with <paramref name="size"/> bytes and a static of 200.</summary>
    private static string CanaryOf(string mode, int size) => $"#define {mode}\nusing System;\n" + Canary
        .Replace("SIZE", size.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("KEEP", "200", StringComparison.Ordinal)
        .Replace("PATTERN", string.Join(", ", Enumerable.Repeat("0xA5", 200)), StringComparison.Ordinal);

    /// <summary>What a mode prints for its result at a size: the sums of its bytes, the handler's index plus one, the struct's bytes.</summary>
    private static string Result(string mode, int size) => mode switch
    {
        "METHOD" or "MAIN" => Enumerable.Range(0, size).Sum(i => (byte)(i * 3)).ToString(CultureInfo.InvariantCulture),
        "ISR" => "38",                                                                // a[165 & 63] + 1
        "PASS" => "816",                                                              // (7 + 1) * 100 + 9, and the caller's 7
        "COPY" => "710",                                                              // 7 * 100 + 9 + 1
        _ => throw new ArgumentException(mode),
    };

    [SdccTheory]
    [InlineData("METHOD", 624, 626)]
    [InlineData("MAIN", 654, 656)]
    [InlineData("ISR", 636, 638)]
    [InlineData("PASS", 194, 196)]
    [InlineData("COPY", 194, 196)]
    public void A_static_below_the_stack_stays_whole_to_the_byte_where_the_program_fits_and_where_it_stops(string mode, int runs, int stops)
    {
        var fits = Stm8sProgram.Build(_scratch, $"{mode}{runs}", CanaryOf(mode, runs)).Run(1_000);
        var over = Stm8sProgram.Build(_scratch, $"{mode}{stops}", CanaryOf(mode, stops)).Run(1_000);
        output.WriteLine(fits.Output + "\n" + over.Output);

        Assert.Equal(0, fits.ExitCode);
        Assert.Equal($"start\r\n200\r\n{Result(mode, runs)}\r\n200\r\nend\r\n", Encoding.ASCII.GetString(fits.Serial));
        Assert.Equal(3, over.ExitCode);
        Assert.Equal(mode == "MAIN" ? "Stack overflow.\r\n" : "start\r\n200\r\nStack overflow.\r\n", Encoding.ASCII.GetString(over.Serial));
        Assert.True(HasWholeStatic(over.Chip.Ram), "the 200 bytes of 165 are not whole in the RAM");
    }

    [SdccFact]
    public void An_endless_recursion_with_100_byte_arrays_stops_with_the_static_whole()
    {
        var run = Stm8sProgram.Build(_scratch, "Endless", CanaryOf("ENDLESS", 100)).Run(1_000);

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("start\r\n200\r\nStack overflow.\r\n", Encoding.ASCII.GetString(run.Serial));
        Assert.True(HasWholeStatic(run.Chip.Ram), "the 200 bytes of 165 are not whole in the RAM");
    }

    /// <summary>True when the RAM has the static's 200 bytes of 165 in a row.</summary>
    private static bool HasWholeStatic(byte[] ram) =>
        ram.AsSpan().IndexOf(Enumerable.Repeat((byte)0xA5, 200).ToArray()) >= 0;

    // ---- what compiles

    [SdccFact]
    public void Structs_Large_and_a_118_byte_struct_taken_and_returned_compile_for_the_STM8S103()
    {
        var large = Stm8sProgram.Build(_scratch, "Large", StructPrograms.Large);
        var taken = Stm8sProgram.Build(_scratch, "Taken", """
            using System;
            using System.Runtime.CompilerServices;

            Big b = default;
            b[5] = 9;
            var c = Change(b, 5);
            Console.WriteLine(c[5] * 100 + b[5] + c[117]);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static Big Change(Big b, int k)
            {
                b[k] = 5;
                b[117] = 3;
                return b;
            }

            [InlineArray(118)]
            struct Big { byte e; }
            """);

        Assert.True(File.Exists(large.Hex), large.Hex);
        Assert.True(File.Exists(taken.Hex), taken.Hex);
    }

    // ---- on the simulated PFS173

    /// <summary>
    /// A program for the PFS173, whose 256 bytes of RAM are all that an 8-bit stack pointer reaches: PA4 high while it runs,
    /// PA6 high when <paramref name="call"/> gives <paramref name="want"/>, and six static bytes of 165, the variables an
    /// overflow writes first. No console, whose variables would take the RAM the recursions need.
    /// </summary>
    private static string OnThePfs173(string call, int want) => $$"""
        using System;
        using System.Runtime.CompilerServices;
        using ChipSharp.Hardware;

        Pin.Output(4);
        Pin.Output(6);
        Kept.A = 165; Kept.B = 165; Kept.C = 165; Kept.D = 165; Kept.E = 165; Kept.F = 165;
        Pin.Write(4, true);
        Pin.Write(6, {{call}} == {{want}});
        Pin.Write(4, false);

        // 48 bytes of stack a call
        static byte Bytes(byte n)
        {
            Fields s = default;
            s.T = n;
            if (n == 0)
            {
                return 1;
            }

            var below = Bytes((byte)(n - 1));
            return (byte)(below * 2 + s.T);
        }

        // 66 bytes a call: an int and a span's index checks
        static int Ints(int n)
        {
            Small s = default;
            s[n] = (byte)(n + 1);
            return n == 0 ? s[0] : Ints(n - 1) * 2 + s[n];
        }

        // no parameter below the frame, whose address would show that the stack pointer went round
        static void Down()
        {
            Fields s = default;
            s.B = Kept.Left;
            if (Kept.Left == 0)
            {
                return;
            }

            Kept.Left--;
            Down();
            Kept.Count += s.B;
        }

        static int CountDown(byte n)
        {
            Kept.Left = n;
            Down();
            return Kept.Count;
        }

        struct Fields { public byte A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T; }

        [InlineArray(20)]
        struct Small { byte e; }

        static class Kept { public static volatile byte A, B, C, D, E, F; public static byte Left, Count; }
        """;

    private SimulationResult RunOnThePfs173(string call, int want)
    {
        var (ihx, _) = PadaukCoreBuild.Build(OnThePfs173(call, want), "Deep", PadaukBoards.Targets.Load("pfs173-bare"), _scratch);
        var run = Simulation.Run(SimulationOptions.Parse("pfs173", [ihx, "--ms", "200", "--stack"]));
        output.WriteLine(run.Output);
        return run;
    }

    /// <summary>The changes of PA4 and PA6 in a run: "PA4 low", ...</summary>
    private static string[] PinsOf(SimulationResult run) => [.. run.Lines.Where(line => line.Contains("] PA", StringComparison.Ordinal))
        .Select(line => line[(line.IndexOf("] ", StringComparison.Ordinal) + 2)..])];

    private static bool HasWholeVariables(SimulationResult run) =>
        run.Chip.Ram.AsSpan().IndexOf(Enumerable.Repeat((byte)165, 6).ToArray()) >= 0;

    /// <summary>Four calls with a struct of 20 bytes, 48 bytes of stack each, fit beside 27 bytes of variables; so do two of 66.</summary>
    [SdccTheory]
    [InlineData("Bytes(3)", 19)]                                                      // ((1 * 2 + 1) * 2 + 2) * 2 + 3
    [InlineData("Ints(1)", 4)]                                                        // 1 * 2 + 2
    [InlineData("CountDown(2)", 3)]                                                   // 1 + 2
    public void On_the_PFS173_a_recursion_with_a_20_byte_struct_that_fits_finishes(string call, int want)
    {
        var run = RunOnThePfs173(call, want);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["PA4 low", "PA6 low", "PA4 high", "PA6 high", "PA4 low"], PinsOf(run));
        Assert.Contains("the program has finished", run.Stopped);
        Assert.True(HasWholeVariables(run), "the six bytes of 165 are not whole in the RAM");
    }

    /// <summary>
    /// One level more, and many more: the frame would end past the 256 bytes, where SP goes round to 0 and the calls would
    /// write over the variables and their own return addresses (the program started again and again, and never ended). The
    /// check stops it: the failure stop, a reset, which chipsim names; the variables are as they were.
    /// </summary>
    [SdccTheory]
    [InlineData("Bytes(4)", 42)]
    [InlineData("Bytes(200)", 0)]
    [InlineData("Ints(2)", 11)]
    [InlineData("Ints(4)", 57)]
    [InlineData("CountDown(9)", 45)]
    public void On_the_PFS173_a_recursion_too_deep_stops_with_the_variables_whole(string call, int want)
    {
        var run = RunOnThePfs173(call, want);

        Assert.Equal(3, run.ExitCode);
        Assert.Equal(["PA4 low", "PA6 low", "PA4 high"], PinsOf(run));                // once: it did not start again
        Assert.Contains("the program reset the chip (reset)", run.Stopped);
        Assert.True(HasWholeVariables(run), "the six bytes of 165 are not whole in the RAM");
    }

    /// <summary>
    /// The check there: SP itself, before any slot is made zero, written with >= (of a > SDCC makes a sub that reads the RAM,
    /// not the register), and against the first parameter where SP could go round, which it cannot in the PFS154's 128 bytes.
    /// </summary>
    [Fact]
    public void The_PDK14_and_15_check_the_stack_pointer_before_the_slots()
    {
        const string Source = """
            class Program
            {
                static byte s_kept;

                static void Main() => s_kept = Sum(3);

                static byte Sum(byte n)
                {
                    Fields s = default;
                    s.T = n;
                    return n == 0 ? (byte)1 : (byte)(Sum((byte)(n - 1)) + s.T);
                }
            }

            struct Fields { public byte A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T; }
            """;
        var pfs154 = C(Source, CSdcc.Pfs154);
        var pfs173 = C(Source, PadaukBoards.Targets.Load("pfs173-bare"));

        Assert.Contains("#define CS_STACK_LIMIT 0x0074u\n__sfr __at(0x02) cs_sp;\n", pfs154);
        Assert.Matches(@"CS_REENTRANT\n\{\n    if \(cs_sp >= CS_STACK_LIMIT - \d+u\)\n    \{\n" +
            @"        __asm__\(""disgint""\);\n        cs_sp = CS_STACK_LIMIT & 0xFEu;\n        chipsharp_stack_overflow\(\);\n    \}\n    struct Fields ", Definition(pfs154, "Program_Sum"));
        Assert.Contains("#define CS_STACK_LIMIT 0x00F4u\n__sfr __at(0x02) cs_sp;\n", pfs173);
        Assert.Matches(@"if \(cs_sp >= CS_STACK_LIMIT - \d+u \|\| cs_sp < \(uint8_t\)\(uintptr_t\)&p_n\)", Definition(pfs173, "Program_Sum"));
    }

    // ---- helpers

    /// <summary>A module whose Main calls F, which has one slot of <paramref name="bytes"/> bytes and calls itself when <paramref name="recursive"/>.</summary>
    private static TirModule Frame(int bytes, bool recursive, string? export)
    {
        var module = new TirModule("Test");
        var f = module.AddFunction(export is null ? "Program.F" : "<Interrupt test>", TirType.Void);
        f.ExportName = export;
        var type = new TirArrayType(TirType.I8, bytes);
        var slot = f.AddSlot("big", type);
        var ir = new TirBuilder(f.AddBlock("entry"));
        ir.Store(slot, ir.Zero(type));
        if (recursive)
        {
            ir.Call(f);
        }

        ir.Return();
        var main = module.AddFunction("Program.Main", TirType.Void);
        module.EntryPoint = main;
        var b = new TirBuilder(main.AddBlock("entry"));
        if (export is null)
        {
            b.Call(f);
        }

        b.Return();
        return module;
    }

    private static string C(string source, TargetDescription target)
    {
        var analysis = WholeProgramPass.Check(InterruptCheckTests.Load(source), target);
        Assert.True(analysis.IsSupported, analysis.Summary);
        return C(IlToTir.Lower(analysis.ToProgram()), target);
    }

    private static string C(TirModule module, TargetDescription target) =>
        string.Join('\n', new CCodeGenerator().Generate(module, target).Files.Where(file => file.FileName.EndsWith(".c", StringComparison.Ordinal))
            .Select(file => file.Content));

    /// <summary>The definition of <paramref name="symbol"/>: from its head, a line of its own, to its closing brace.</summary>
    private static string Definition(string c, string symbol)
    {
        var match = Regex.Match(c, $@"(?m)^[^\n;]*\b{Regex.Escape(symbol)}\([^\n;]*\n\{{\n.*?\n\}}\n", RegexOptions.Singleline);
        Assert.True(match.Success, $"no definition of {symbol} in:\n{c}");
        return match.Value;
    }

    /// <summary>The bytes a function's check asks for above the limit.</summary>
    private static long CheckedBytes(string definition)
    {
        var match = Regex.Match(definition, @"CS_STACK_LIMIT \+ (\d+)u");
        Assert.True(match.Success, definition);
        return long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
}

using System.Globalization;
using System.Text;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// C programs (esp-clang, -O2) run on chipsim's Xtensa cores and on Espressif's QEMU, which must print the same: the
/// arithmetic of every integer width against C's rules too (computed here), the FPU's results and flags under each
/// rounding mode, windowed calls deep enough to overflow and underflow the register windows (CALL4, CALL8, CALL12,
/// alloca's MOVSP), and the interrupts (CCOMPARE0 through the level-1 vector and RFE, CCOMPARE1 at level 3 and RFI, a
/// software interrupt from INTSET) taken while the CPU waits (WAITI) and while it computes.
/// </summary>
public sealed class XtensaQemuProgramTests : IDisposable
{
    private const int Pairs = 48;
    private static readonly string[] Operations = ["+", "-", "*", "/", "%", "<<", ">>"];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The 64-bit divisions clang calls for: shift and subtract, signed ones by their magnitudes.</summary>
    private const string Divisions = """
        typedef unsigned long long u64;
        typedef long long i64;
        static u64 divide(u64 n, u64 d, u64 *remainder)
        {
            u64 q = 0, r = 0;
            for (int bit = 63; bit >= 0; bit--)
            {
                r = (r << 1) | ((n >> bit) & 1);
                if (r >= d) { r -= d; q |= 1ull << bit; }
            }
            *remainder = r;
            return q;
        }
        u64 __udivdi3(u64 n, u64 d) { u64 r; return divide(n, d, &r); }
        u64 __umoddi3(u64 n, u64 d) { u64 r; divide(n, d, &r); return r; }
        i64 __divdi3(i64 n, i64 d)
        {
            u64 r, q = divide(n < 0 ? -(u64)n : (u64)n, d < 0 ? -(u64)d : (u64)d, &r);
            return (n < 0) != (d < 0) ? -(i64)q : (i64)q;
        }
        i64 __moddi3(i64 n, i64 d)
        {
            u64 r;
            divide(n < 0 ? -(u64)n : (u64)n, d < 0 ? -(u64)d : (u64)d, &r);
            return n < 0 ? -(i64)r : (i64)r;
        }
        """;

    public static TheoryData<string, string> ChipsAndTypes()
    {
        var data = new TheoryData<string, string>();
        foreach (var chip in (string[])["esp32", "esp32s3"])
        {
            foreach (var type in (string[])["uint8_t", "int8_t", "uint16_t", "int16_t", "uint32_t", "int32_t", "uint64_t", "int64_t"])
            {
                data.Add(chip, type);
            }
        }

        return data;
    }

    [QemuReferenceTheory]
    [MemberData(nameof(ChipsAndTypes))]
    public async Task Integer_arithmetic_gives_what_C_gives_on_chipsim_and_QEMU(string chip, string type)
    {
        var bits = int.Parse(type.TrimStart('u', 'i', 'n', 't').TrimEnd('_', 't'), CultureInfo.InvariantCulture);
        var signed = type[0] == 'i';
        var (a, b, shifts) = Operands(bits, signed);
        var program = await XtensaProgram.BuildAsync(chip, new Dictionary<string, string>
        {
            ["main.c"] = ArithmeticSource(type, bits, signed, a, b, shifts),
        }, _scratch);

        var (qemu, sim) = await RunBothAsync(program);
        var expected = new List<string>();
        for (var pair = 0; pair < Pairs; pair++)
        {
            expected.Add(string.Join(' ', Operations.Select(operation =>
                Expected(operation, a[pair], b[pair], shifts[pair], bits, signed).ToString("x16", CultureInfo.InvariantCulture))));
        }

        Assert.Equal(expected, qemu);
        Assert.Equal(expected, sim);
    }

    [QemuReferenceTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task Floating_point_rounds_and_flags_as_QEMU_does(string chip)
    {
        var program = await XtensaProgram.BuildAsync(chip, new Dictionary<string, string> { ["main.c"] = FloatSource }, _scratch);

        var (qemu, sim) = await RunBothAsync(program);

        Assert.True(qemu.Count == 4 * 32,string.Join('\n', qemu));
        AssertSameLines(qemu, sim);
    }

    [QemuReferenceTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task Windowed_calls_overflow_and_underflow_as_on_QEMU(string chip)
    {
        var program = await XtensaProgram.BuildAsync(chip, new Dictionary<string, string>
        {
            ["main.c"] = WindowSource,
            ["calls.S"] = WindowAssembly,
        }, _scratch);

        var (qemu, sim) = await RunBothAsync(program);

        // depth n of CALL4, CALL8, CALL12 and mixed frames: sum 1..n; alloca's frames; fib(18)
        string[] expected =
        [
            .. Enumerable.Range(1, 6).Select(i => i * 7).Select(n => string.Create(CultureInfo.InvariantCulture,
                $"{n * (n + 1) / 2:x8} {n * (n + 1) / 2:x8} {n * (n + 1) / 2:x8} {n * (n + 1) / 2:x8}")),
            Frames(15, 17).ToString("x8", CultureInfo.InvariantCulture), "00000a18",
        ];
        Assert.Equal(expected, qemu);
        Assert.Equal(expected, sim);
    }

    [QemuReferenceTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task Interrupts_are_taken_and_returned_from_as_on_QEMU(string chip)
    {
        var program = await XtensaProgram.BuildAsync(chip, new Dictionary<string, string>
        {
            ["main.c"] = InterruptSource,
            ["vectors.S"] = InterruptAssembly,
        }, _scratch);

        var (qemu, sim) = await RunBothAsync(program);

        var check = 0u;
        for (var i = 0u; i < 1000; i++)
        {
            check = unchecked((check * 3) + i);
        }

        string[] expected = ["level1 00000005", "level3 00000003", "software 00000002 00000000",
            string.Create(CultureInfo.InvariantCulture, $"computed {check & 0x1FFFF:x8}"), "done"];
        Assert.Equal(expected, qemu);
        Assert.Equal(expected, sim);
    }

    /// <summary>What main.c's frames(n, bytes) returns: its alloca'd bytes' low bits, n × 32, and its callee's.</summary>
    private static int Frames(int n, int bytes)
    {
        var total = n == 0 ? 0 : Frames(n - 1, (((bytes * 5) + 3) % 61) + 1);
        for (var i = 0; i < bytes; i++)
        {
            total += (byte)(n + i) & 1;
        }

        return total + (n * 32);
    }

    private static void AssertSameLines(List<string> qemu, List<string> sim)
    {
        var failures = new List<string>();
        for (var i = 0; i < Math.Max(qemu.Count, sim.Count); i++)
        {
            var expected = i < qemu.Count ? qemu[i] : "";
            var actual = i < sim.Count ? sim[i] : "";
            if (expected != actual)
            {
                failures.Add($"line {i}: QEMU '{expected}', chipsim '{actual}'");
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} of {qemu.Count} lines differ:\n{string.Join('\n', failures.Take(60))}");
    }

    private static async Task<(List<string> Qemu, List<string> Sim)> RunBothAsync(XtensaProgram program)
    {
        var qemu = await program.RunQemuAsync();
        var sim = program.RunChipsim(5000);
        Assert.True(qemu.ExitCode == 0, $"QEMU: exit code {qemu.ExitCode}\n{qemu.Uart}");
        Assert.True(sim.ExitCode == 0 && sim.Stopped.Contains("has finished", StringComparison.Ordinal), sim.ToString());
        return (Lines(qemu.Uart), Lines(Encoding.Latin1.GetString(sim.Serial)));
    }

    private static List<string> Lines(string text) =>
        [.. text.Replace("\r", "", StringComparison.Ordinal).Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0)];

    /// <summary>The operands: edge values, then random ones (the same every run); a divisor is never 0 nor MIN / -1.</summary>
    private static (long[] A, long[] B, int[] Shifts) Operands(int bits, bool signed)
    {
        var random = new Random(bits * 2 + (signed ? 1 : 0));
        var min = signed ? (bits == 64 ? long.MinValue : -(1L << (bits - 1))) : 0;
        var max = signed ? (bits == 64 ? long.MaxValue : (1L << (bits - 1)) - 1) : (bits == 64 ? -1 : (1L << bits) - 1);
        long[] edges = [0, 1, 2, 3, 7, 10, 100, max, max - 1, signed ? min : max / 2, signed ? -1 : max / 3, signed ? -7 : 0x55,
            signed ? min + 1 : 0x8000, 0x7F, 0x80, 0xFF, 0x7FFF];
        long Random() => Wrap((random.NextInt64() << 1) ^ random.Next(2), bits, signed) >> random.Next(bits);
        var a = new long[Pairs];
        var b = new long[Pairs];
        var shifts = new int[Pairs];
        for (var i = 0; i < Pairs; i++)
        {
            a[i] = Wrap(i < edges.Length ? edges[i] : Random(), bits, signed);
            b[i] = Wrap(i < edges.Length ? edges[(i * 5 + 3) % edges.Length] : Random(), bits, signed);
            if (b[i] == 0 || (signed && b[i] == -1 && a[i] == min))
            {
                b[i] = 3;
            }

            shifts[i] = i < 4 ? i : random.Next(Math.Max(bits, 32));
            if (bits == 64 && shifts[i] >= 64)
            {
                shifts[i] = 63;
            }
        }

        return (a, b, shifts);
    }

    private static string ArithmeticSource(string type, int bits, bool signed, long[] a, long[] b, int[] shifts)
    {
        var wide = bits == 64 ? (signed ? "int64_t" : "uint64_t") : (signed ? "int32_t" : "uint32_t");
        var text = new StringBuilder();
        text.AppendLine("#include \"xt.h\"");
        if (bits == 64)
        {
            text.AppendLine(Divisions);
        }

        text.AppendLine("static void hex64(uint64_t v) { hex32((uint32_t)(v >> 32)); }");
        text.AppendLine("static void out(uint64_t v) { for (int i = 60; i >= 0; i -= 4) putc0(\"0123456789abcdef\"[(v >> i) & 15]); putc0(' '); }");
        text.AppendLine(CultureInfo.InvariantCulture, $"static volatile const {type} as[] = {{ {string.Join(", ", a.Select(v => Literal(v, type, bits)))} }};");
        text.AppendLine(CultureInfo.InvariantCulture, $"static volatile const {type} bs[] = {{ {string.Join(", ", b.Select(v => Literal(v, type, bits)))} }};");
        text.AppendLine(CultureInfo.InvariantCulture, $"static volatile const uint8_t ns[] = {{ {string.Join(", ", shifts)} }};");
        text.AppendLine("int main(void) {");
        text.AppendLine(CultureInfo.InvariantCulture, $"  for (int i = 0; i < {Pairs}; i++) {{");
        text.AppendLine(CultureInfo.InvariantCulture, $"    {type} a = as[i], b = bs[i]; uint8_t n = ns[i];");
        foreach (var operation in Operations)
        {
            var right = operation is "<<" or ">>" ? "n" : "b";
            text.AppendLine(CultureInfo.InvariantCulture, $"    out((uint64_t)({wide})({type})(a {operation} {right}));");
        }

        text.AppendLine("    putc0('\\n');");
        text.AppendLine("  }");
        text.AppendLine("  (void)hex64;");
        text.AppendLine("  return 0;");
        text.AppendLine("}");
        return text.ToString();
    }

    private static string Literal(long value, string type, int bits)
    {
        var mask = bits == 64 ? ulong.MaxValue : (1UL << bits) - 1;
        return string.Create(CultureInfo.InvariantCulture, $"({type})0x{(ulong)value & mask:x}ull");
    }

    /// <summary>What C gives for <c>(wide)(type)(a op b)</c>, with C's 32-bit int (and its promotions), as 64 bits.</summary>
    private static ulong Expected(string operation, long a, long b, int shift, int bits, bool signed)
    {
        ulong result;
        if (bits == 64)
        {
            result = signed
                ? (ulong)(operation switch
                {
                    "+" => a + b,
                    "-" => a - b,
                    "*" => a * b,
                    "/" => a / b,
                    "%" => a % b,
                    "<<" => a << shift,
                    _ => a >> shift,
                })
                : operation switch
                {
                    "+" => (ulong)a + (ulong)b,
                    "-" => (ulong)a - (ulong)b,
                    "*" => (ulong)a * (ulong)b,
                    "/" => (ulong)a / (ulong)b,
                    "%" => (ulong)a % (ulong)b,
                    "<<" => (ulong)a << shift,
                    _ => (ulong)a >> shift,
                };
            return result;
        }

        // promoted to int (32 bits) for 8 and 16 bits; uint32_t stays unsigned
        if (bits == 32 && !signed)
        {
            var x = (uint)a;
            var y = (uint)b;
            result = operation switch
            {
                "+" => x + y,
                "-" => x - y,
                "*" => x * y,
                "/" => x / y,
                "%" => x % y,
                "<<" => shift < 32 ? x << shift : 0,
                _ => shift < 32 ? x >> shift : 0,
            };
        }
        else
        {
            var x = (int)a;
            var y = (int)b;
            result = (ulong)(long)(operation switch
            {
                "+" => unchecked(x + y),
                "-" => unchecked(x - y),
                "*" => unchecked(x * y),
                "/" => x / y,
                "%" => x % y,
                "<<" => shift < 32 ? x << shift : 0,
                _ => shift < 32 ? x >> shift : (x < 0 ? -1 : 0),
            });
        }

        // (type) then (wide): truncate to the type, extend to 32 bits by its signedness, then to 64 as the wide type is
        var truncated = Wrap((long)result, bits, signed);
        return bits == 32 && !signed ? (uint)truncated : (ulong)(long)(int)truncated;
    }

    private static long Wrap(long value, int bits, bool signed)
    {
        if (bits == 64)
        {
            return value;
        }

        var mask = (1L << bits) - 1;
        var low = value & mask;
        return signed && (low & (1L << (bits - 1))) != 0 ? low - (1L << bits) : low;
    }

    /// <summary>
    /// main.c of the FPU's test: 32 values (edge cases and random ones), under each rounding mode (FCR), the sum,
    /// difference, product and fused product-sum of pairs, the conversions to and from integers, the comparisons;
    /// the results' bits and FSR's flags.
    /// </summary>
    private const string FloatSource = """
        #include "xt.h"
        static const uint32_t values[] = { 0, 0x80000000, 0x3F800000, 0xBF800000, 0x3F000000, 0x40000000, 0x7F800000,
            0xFF800000, 0x7FC00000, 0x7FC12345, 0xFFC00001, 0x7F800001, 0xFFA00000, 0x00000001, 0x807FFFFF, 0x00800000,
            0x7F7FFFFF, 0xFF7FFFFF, 0x4B800001, 0x4F000000, 0xCF000001, 0x3EAAAAAB, 0x40490FDB, 0x33800001, 0x3F7FFFFF,
            0x4EFFFFFF, 0x0C000000, 0x73000000, 0xC2C80000, 0x3DCCCCCD, 0x461C4000, 0xB3D6BF95 };
        #define N (sizeof values / 4)
        typedef union { uint32_t u; float f; } bits_t;
        static volatile uint32_t sink;
        static inline void set_fcr(uint32_t v) { __asm__ volatile ("wur.fcr %0" :: "r"(v)); }
        static inline void set_fsr(uint32_t v) { __asm__ volatile ("wur.fsr %0" :: "r"(v)); }
        static inline uint32_t fsr(void) { uint32_t v; __asm__ volatile ("rur.fsr %0" : "=r"(v)); return v; }
        static inline float madd(float acc, float a, float b) { __asm__ volatile ("madd.s %0, %1, %2" : "+f"(acc) : "f"(a), "f"(b)); return acc; }
        static inline float msub(float acc, float a, float b) { __asm__ volatile ("msub.s %0, %1, %2" : "+f"(acc) : "f"(a), "f"(b)); return acc; }
        static inline int32_t trunc_s(float a) { int32_t v; __asm__ volatile ("trunc.s %0, %1, 3" : "=r"(v) : "f"(a)); return v; }
        static inline int32_t round_s(float a) { int32_t v; __asm__ volatile ("round.s %0, %1, 0" : "=r"(v) : "f"(a)); return v; }
        static inline int32_t floor_s(float a) { int32_t v; __asm__ volatile ("floor.s %0, %1, 1" : "=r"(v) : "f"(a)); return v; }
        static inline int32_t ceil_s(float a) { int32_t v; __asm__ volatile ("ceil.s %0, %1, 0" : "=r"(v) : "f"(a)); return v; }
        static inline uint32_t utrunc_s(float a) { uint32_t v; __asm__ volatile ("utrunc.s %0, %1, 0" : "=r"(v) : "f"(a)); return v; }
        static inline float float_s(int32_t a) { float v; __asm__ volatile ("float.s %0, %1, 2" : "=f"(v) : "r"(a)); return v; }
        static inline float ufloat_s(uint32_t a) { float v; __asm__ volatile ("ufloat.s %0, %1, 0" : "=f"(v) : "r"(a)); return v; }
        static void flagged(uint32_t v) { hex32(v); hex32(fsr()); set_fsr(0); }
        int main(void)
        {
            for (uint32_t mode = 0; mode < 4; mode++)
            {
                set_fcr(mode);
                for (unsigned i = 0; i < N; i++)
                {
                    bits_t a = { values[i] }, b = { values[(i * 7 + 3) % N] }, c = { values[(i * 13 + 5) % N] }, r;
                    set_fsr(0);
                    r.f = a.f + b.f; flagged(r.u);
                    r.f = a.f - b.f; flagged(r.u);
                    r.f = a.f * b.f; flagged(r.u);
                    r.f = madd(c.f, a.f, b.f); flagged(r.u);
                    r.f = msub(c.f, a.f, b.f); flagged(r.u);
                    flagged((uint32_t)trunc_s(a.f));
                    flagged((uint32_t)round_s(a.f));
                    flagged((uint32_t)floor_s(a.f));
                    flagged((uint32_t)ceil_s(a.f));
                    flagged(utrunc_s(a.f));
                    r.f = float_s((int32_t)b.u); flagged(r.u);
                    r.f = ufloat_s(c.u); flagged(r.u);
                    flagged((a.f < b.f) | (a.f <= b.f) << 1 | (a.f == b.f) << 2 | (a.f != a.f) << 3 | (a.f > c.f) << 4);
                    putc0('\n');
                }
            }
            (void)sink;
            return 0;
        }
        """;

    /// <summary>calls.S: sums 1..n by recursion through CALL4 (sum4), CALL12 (sum12) and alternating CALL4, CALL8, CALL12 frames (mixed).</summary>
    private const string WindowAssembly = """
            .text
            .literal_position
            .align 4
            .global sum4
        sum4:                       // a2 = n: n + sum4(n - 1), through CALL4
            entry a1, 32
            beqz a2, 1f
            addi a6, a2, -1
            call4 sum4
            add a2, a2, a6
        1:  retw
            .align 4
            .global sum12
        sum12:                      // the same through CALL12 (which leaves a0-a11 to its caller)
            entry a1, 48
            beqz a2, 2f
            mov a11, a2
            addi a14, a2, -1
            call12 sum12
            add a2, a11, a14
        2:  retw
            .align 4
            .global mixed
        mixed:                      // n + mixed(n - 1), CALL4, CALL8 and CALL12 by n mod 3
            entry a1, 48
            beqz a2, 5f
            mov a3, a2
            extui a4, a2, 0, 2
            beqi a4, 1, 3f
            beqi a4, 2, 4f
            addi a14, a2, -1
            call12 mixed
            add a2, a3, a14
            retw
        3:  addi a6, a2, -1
            call4 mixed
            add a2, a3, a6
            retw
        4:  addi a10, a2, -1
            call8 mixed
            add a2, a3, a10
        5:  retw
        """;

    private const string WindowSource = """
        #include "xt.h"
        int sum4(int n);
        int sum12(int n);
        int mixed(int n);
        __attribute__((noinline)) int sum8(int n) { return n == 0 ? 0 : n + sum8(n - 1); }
        __attribute__((noinline)) int frames(int n, int bytes)
        {
            volatile char buffer[bytes];
            for (int i = 0; i < bytes; i++) buffer[i] = (char)(n + i);
            int total = n == 0 ? 0 : frames(n - 1, (bytes * 5 + 3) % 61 + 1);
            for (int i = 0; i < bytes; i++) total += buffer[i] & 1;
            return total + n * 32;
        }
        __attribute__((noinline)) int fib(int n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); }
        int main(void)
        {
            for (int n = 7; n <= 42; n += 7)
            {
                hex32((uint32_t)sum4(n)); hex32((uint32_t)sum8(n)); hex32((uint32_t)sum12(n)); hex32((uint32_t)mixed(n));
                putc0('\n');
            }
            hex32((uint32_t)frames(15, 17)); putc0('\n');
            hex32((uint32_t)fib(18)); putc0('\n');
            return 0;
        }
        """;

    /// <summary>
    /// vectors.S: the level-1 handler (CCOMPARE0's interrupt 6, the software interrupt 7; exceptions report and stop) and
    /// the level-3 one (CCOMPARE1's interrupt 15), each counting in memory, rearming or clearing its interrupt, and
    /// returning with RFE and RFI 3.
    /// </summary>
    private const string InterruptAssembly = """
            .text
            .literal_position
            .align 4
            .global level1_vector
        level1_vector:
            wsr.excsave1 a2
            wsr.misc0 a3
            wsr.misc1 a4
            rsr.exccause a2
            bnei a2, 4, 9f
            rsr.interrupt a2
            bbci a2, 6, 1f
            movi a3, ticks
            l32i a4, a3, 0
            addi a4, a4, 1
            s32i a4, a3, 0
            rsr.ccount a2
            movi a3, 20000
            add a2, a2, a3
            wsr.ccompare0 a2
            movi a3, 5
            blt a4, a3, 2f
            movi a2, 1 << 6
            rsr.intenable a3
            xor a3, a3, a2
            wsr.intenable a3
            j 2f
        1:  bbci a2, 7, 2f
            movi a3, soft
            l32i a4, a3, 0
            addi a4, a4, 1
            s32i a4, a3, 0
            movi a2, 1 << 7
            wsr.intclear a2
        2:  rsr.excsave1 a2
            rsr.misc0 a3
            rsr.misc1 a4
            rfe
        9:  j unexpected

            .global level3_vector
            .align 4
        level3_vector:
            wsr.excsave3 a2
            wsr.misc2 a3
            movi a3, slow
            l32i a2, a3, 0
            addi a2, a2, 1
            s32i a2, a3, 0
            rsr.ccount a3
            movi a2, 35000
            add a3, a3, a2
            wsr.ccompare1 a3
            movi a3, slow
            l32i a2, a3, 0
            movi a3, 3
            blt a2, a3, 1f
            rsr.intenable a2
            movi a3, ~(1 << 15)
            and a2, a2, a3
            wsr.intenable a2
        1:  rsr.misc2 a3
            rsr.excsave3 a2
            rfi 3
        """;

    private const string InterruptSource = """
        #include "xt.h"
        volatile uint32_t ticks, slow, soft;
        static inline uint32_t ccount(void) { uint32_t v; __asm__ volatile ("rsr.ccount %0" : "=r"(v)); return v; }
        static inline void waiti0(void) { __asm__ volatile ("waiti 0" ::: "memory"); }
        static inline void intenable(uint32_t v) { __asm__ volatile ("wsr.intenable %0; rsync" :: "r"(v)); }
        static inline uint32_t intenabled(void) { uint32_t v; __asm__ volatile ("rsr.intenable %0" : "=r"(v)); return v; }
        static inline void ccompare0(uint32_t v) { __asm__ volatile ("wsr.ccompare0 %0; rsync" :: "r"(v)); }
        static inline void ccompare1(uint32_t v) { __asm__ volatile ("wsr.ccompare1 %0; rsync" :: "r"(v)); }
        static inline void intset(uint32_t v) { __asm__ volatile ("wsr.intset %0; rsync" :: "r"(v)); }
        int main(void)
        {
            // CCOMPARE0 (interrupt 6, level 1) five times, while the CPU waits
            ccompare0(ccount() + 20000);
            intenable(1u << 6);
            while (ticks < 5) waiti0();
            puts0("level1 "); hex32(ticks); putc0('\n');
            // CCOMPARE1 (interrupt 15, level 3) three times, while the CPU computes
            uint32_t sum = 0;
            ccompare1(ccount() + 35000);
            intenable(1u << 15);
            for (uint32_t i = 0; slow < 3; i++) sum += i & 7;
            puts0("level3 "); hex32(slow); putc0('\n');
            // the software interrupt 7 twice, then with it masked (INTENABLE) once: not taken
            intenable(1u << 7);
            intset(1u << 7);
            intset(1u << 7);
            intenable(0);
            intset(1u << 7);
            uint32_t pending;
            __asm__ volatile ("rsr.interrupt %0" : "=r"(pending));
            __asm__ volatile ("wsr.intclear %0" :: "r"(1u << 7));
            puts0("software "); hex32(soft); hex32(intenabled()); putc0('\n');
            // a computation the interrupts came in between, whatever their number
            uint32_t check = 0;
            for (uint32_t i = 0; i < 1000; i++) check = check * 3 + i;
            puts0("computed "); hex32(check & 0x1FFFF); putc0('\n');
            puts0("done\n");
            (void)sum; (void)pending;
            return 0;
        }
        """;
}

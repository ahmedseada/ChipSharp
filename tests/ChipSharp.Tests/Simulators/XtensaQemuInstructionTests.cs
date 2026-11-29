using System.Globalization;
using System.Text;
using ChipSharp.Simulators.Xtensa;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// Every operation of the Xtensa core the simulator runs, against Espressif's QEMU: the instruction forms of the
/// configuration's decode tables (<see cref="XtensaIsa.Patterns"/>), 12 instances of each with random operands (the
/// registers a2-a15, so that the harness keeps a0 and a1), each run on a random state (a2-a15 from edge and random
/// values; SAR, BR, ACCLO, ACCHI, M0-M3; f0-f15 from the floats' edge cases (zeros, infinities, quiet and signaling NaNs,
/// subnormals) and random ones; FCR's rounding mode; THREADPTR, the ESP32's EXPSTATE, the S3's GPIO_OUT; SCOMPARE1), the
/// base register of a load or store pointing into a 4 KB scratch area whose words are reset before each case. A program
/// (the same ELF on both) runs every case and prints what it changed: each state word that differs, a branch's taken or
/// not, the exception it raised (EXCCAUSE, EXCVADDR; the handler steps over the instruction), and a hash of the scratch
/// area. The lines must be the same on chipsim and on QEMU.
/// <para>
/// Not compared (QEMU models them otherwise, or the harness needs them): jumps through registers, calls, returns, ENTRY,
/// loops, ROTW, RFE and its kin, WAITI, BREAK, SIMCALL (QEMU's semihosting); the TLB writes and invalidations; RER and WER;
/// the special registers that drive the harness or the core (PS, VECBASE, the windows, the loop registers, INTENABLE and
/// the interrupts, CCOUNT, CCOMPARE, the debug registers, EXCSAVE1-2, MISC0-3, CPENABLE, ATOMCTL, MEMCTL, EXCCAUSE); the
/// ESP32's F64 user registers (QEMU's RUR leaves the register as it was) and the S3's PIE (EE.*, which the simulator does
/// not model); RECIP0.S and RSQRT0.S (QEMU does not have them); the ESP32's WRMSK_EXPSTATE (QEMU's is a placeholder:
/// EXPSTATE = ar AND as; the simulator writes the masked bits, EXPSTATE = (EXPSTATE AND NOT as) OR (ar AND as)).
/// </para>
/// </summary>
public sealed class XtensaQemuInstructionTests : IDisposable
{
    private const int Instances = 12;

    /// <summary>The special registers the cases may read and write: SAR, BR, SCOMPARE1, ACCLO, ACCHI, M0-3, EPC2-7, EPS2-7, EXCSAVE3-7, DEPC, EXCVADDR.</summary>
    private static readonly int[] TestedSpecial =
    [
        3, 4, 12, 16, 17, 32, 33, 34, 35, 178, 179, 180, 181, 182, 183, 194, 195, 196, 197, 198, 199, 211, 212, 213, 214, 215,
        192, 238,
    ];

    /// <summary>The special registers the cases may only read: PRID, CONFIGID0 and 1.</summary>
    private static readonly int[] ReadOnlySpecial = [235, 176, 208];

    private static readonly HashSet<XtensaOp> Excluded =
    [
        XtensaOp.Illegal, XtensaOp.Jx, XtensaOp.Call0, XtensaOp.Call4, XtensaOp.Call8, XtensaOp.Call12, XtensaOp.Callx0,
        XtensaOp.Callx4, XtensaOp.Callx8, XtensaOp.Callx12, XtensaOp.Ret, XtensaOp.RetN, XtensaOp.Retw, XtensaOp.RetwN,
        XtensaOp.Entry, XtensaOp.Loop, XtensaOp.Loopnez, XtensaOp.Loopgtz, XtensaOp.Rfe, XtensaOp.Rfde, XtensaOp.Rfi,
        XtensaOp.Rfwo, XtensaOp.Rfwu, XtensaOp.Rfdo, XtensaOp.Rfdd, XtensaOp.Waiti, XtensaOp.Break, XtensaOp.BreakN,
        XtensaOp.Simcall, XtensaOp.Rotw, XtensaOp.Pie, XtensaOp.Dfp, XtensaOp.Lddr32P, XtensaOp.Sddr32P, XtensaOp.Witlb,
        XtensaOp.Wdtlb, XtensaOp.Iitlb, XtensaOp.Idtlb, XtensaOp.Rer, XtensaOp.Wer, XtensaOp.Recip0S, XtensaOp.Rsqrt0S,
        XtensaOp.WrmskExpstate,
    ];

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [QemuReferenceTheory]
    [InlineData("esp32")]
    [InlineData("esp32s3")]
    public async Task Every_instruction_changes_what_QEMU_changes(string chip)
    {
        var isa = chip == "esp32" ? XtensaIsa.Esp32 : XtensaIsa.Esp32s3;
        var cases = Cases(isa, new Random(chip == "esp32" ? 32 : 33));
        var program = await XtensaProgram.BuildAsync(chip, new Dictionary<string, string>
        {
            ["cases.S"] = CasesSource(cases, chip),
            ["main.c"] = Driver(cases.Count, chip),
        }, _scratch);

        var qemu = await program.RunQemuAsync(120);
        var sim = program.RunChipsim(20_000);
        Assert.True(qemu.ExitCode == 0, $"QEMU: exit code {qemu.ExitCode}\n{Tail(qemu.Uart)}");
        Assert.True(sim.ExitCode == 0 && sim.Stopped.Contains("has finished", StringComparison.Ordinal),
            $"chipsim: {sim.Stopped}\n{Tail(Encoding.Latin1.GetString(sim.Serial))}");
        var expected = Lines(qemu.Uart);
        var actual = Lines(Encoding.Latin1.GetString(sim.Serial));
        Assert.Equal(cases.Count + 1, expected.Count);
        var failures = new List<string>();
        for (var i = 0; i < cases.Count; i++)
        {
            if (i >= actual.Count || actual[i] != expected[i])
            {
                var c = cases[i];
                failures.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{c.Op} 0x{c.Word:x6}: QEMU '{expected[i]}', chipsim '{(i < actual.Count ? actual[i] : "")}'"));
            }
        }

        Assert.True(failures.Count == 0,
            $"{failures.Count} of {cases.Count} cases differ (state words: 00-0d a2-a15, 0e SAR, 0f BR, 10 ACCLO, 11 ACCHI, " +
            $"12-15 M0-3, 16-25 f0-f15, 26 FCR, 27 FSR, 28 THREADPTR, 29 EXPSTATE/GPIO_OUT, 2a SCOMPARE1):\n{string.Join('\n', failures.Take(80))}");
    }

    private static string Tail(string text) => text.Length > 3000 ? text[^3000..] : text;

    private static List<string> Lines(string text) => [.. text.Replace("\r", "", StringComparison.Ordinal).Split('\n')
        .Where(line => line.Length > 0)];

    /// <summary>A case: the instruction word, its length, its operation, and what its operands need (Kind, the base and index registers).</summary>
    private sealed record Case(uint Word, int Length, XtensaOp Op, int Kind, int S, int T, int Branch);

    /// <summary>The instances of every pattern the simulator runs and QEMU models alike.</summary>
    private static List<Case> Cases(XtensaIsa isa, Random random)
    {
        var cases = new List<Case>();
        foreach (var (mask, match, op, length) in isa.Patterns)
        {
            if (Excluded.Contains(op))
            {
                continue;
            }

            for (var instance = 0; instance < Instances; instance++)
            {
                for (var attempt = 0; attempt < 20; attempt++)
                {
                    var word = (match | ((uint)random.NextInt64() & ~mask)) & (length == 3 ? 0xFF_FFFFu : 0xFFFFu);
                    if (Shape(isa, op, word, random) is { } shaped && isa.Decode(shaped.Word, out _) == op)
                    {
                        cases.Add(shaped with { Length = length });
                        break;
                    }
                }
            }
        }

        return cases;
    }

    /// <summary>
    /// The word made a case: registers a2-a15 (not a0 and a1, which the harness keeps), a branch's offset to the harness's
    /// taken label, an L32R's literal near the code, a tested special or user register; null for a form not to run.
    /// </summary>
    private static Case? Shape(XtensaIsa isa, XtensaOp op, uint word, Random random)
    {
        uint Field(uint w, int shift, bool register) =>
            register && ((w >> shift) & 15) < 2 ? (w & ~(15u << shift)) | ((uint)random.Next(2, 16) << shift) : w;

        var branch = 0;
        switch (op)
        {
            case XtensaOp.Rsr or XtensaOp.Wsr or XtensaOp.Xsr:
            {
                var pool = op == XtensaOp.Rsr ? [.. TestedSpecial, .. ReadOnlySpecial] : TestedSpecial;
                var number = pool[random.Next(pool.Length)];
                if (!(op == XtensaOp.Rsr ? isa.CanRead(number) : op == XtensaOp.Wsr ? isa.CanWrite(number) : isa.CanExchange(number)))
                {
                    return null;
                }

                word = Field((word & ~0xFF00u) | ((uint)number << 8), 4, true);
                return new Case(word, 3, op, 0, 0, 0, 0);
            }
            case XtensaOp.Rur or XtensaOp.Wur:
            {
                int[] pool = isa.FourByteFormat ? [231, 232, 233, 12] : [230, 231, 232, 233];
                var number = pool[random.Next(pool.Length)];
                word = op == XtensaOp.Rur
                    ? Field((word & ~0xFF0u) | ((uint)number << 4), 12, true)
                    : Field((word & ~0xFF00u) | ((uint)number << 8), 4, true);
                return new Case(word, 3, op, 0, 0, 0, 0);
            }
        }

        word = Field(Field(Field(word, 12, true), 8, true), 4, true);
        switch (op)
        {
            case XtensaOp.Beq or XtensaOp.Bne or XtensaOp.Blt or XtensaOp.Bge or XtensaOp.Bltu or XtensaOp.Bgeu or XtensaOp.Bany
                or XtensaOp.Bnone or XtensaOp.Ball or XtensaOp.Bnall or XtensaOp.Bbc or XtensaOp.Bbs or XtensaOp.Bbci or XtensaOp.Bbsi
                or XtensaOp.Beqi or XtensaOp.Bnei or XtensaOp.Blti or XtensaOp.Bgei or XtensaOp.Bltui or XtensaOp.Bgeui
                or XtensaOp.Bf or XtensaOp.Bt:
                word = (word & 0xFFFF) | (4u << 16);
                branch = 3;
                break;
            case XtensaOp.Beqz or XtensaOp.Bnez or XtensaOp.Bltz or XtensaOp.Bgez:
                word = (word & 0xFFF) | (4u << 12);
                branch = 3;
                break;
            case XtensaOp.J:
                word = (word & 0x3F) | (4u << 6);
                branch = 3;
                break;
            case XtensaOp.BeqzN or XtensaOp.BnezN:
                word = (word & ~0xF030u) | (3u << 12);
                branch = 2;
                break;
            case XtensaOp.L32r:
                word = (word & 0xFF) | ((0xFFFFu - (uint)random.Next(256)) << 8);
                break;
        }

        int s = (int)(word >> 8) & 15, t = (int)(word >> 4) & 15;
        var kind = op switch
        {
            XtensaOp.L8ui or XtensaOp.L16ui or XtensaOp.L16si or XtensaOp.L32i or XtensaOp.L32ai or XtensaOp.S8i or XtensaOp.S16i
                or XtensaOp.S32i or XtensaOp.S32ri or XtensaOp.L32iN or XtensaOp.S32iN or XtensaOp.S32nb or XtensaOp.Lsi
                or XtensaOp.Lsip or XtensaOp.Ssi or XtensaOp.Ssip or XtensaOp.Ldinc or XtensaOp.Lddec => 1,
            XtensaOp.Mac16 when ((word >> 20) & 15) is 0 or 1 or 4 or 5 => 1,
            XtensaOp.Lsx or XtensaOp.Lsxp or XtensaOp.Ssx or XtensaOp.Ssxp => 2,
            XtensaOp.L32e or XtensaOp.S32e => 3,
            XtensaOp.S32c1i => 4,
            _ => 0,
        };
        return new Case(word, 3, op, kind, s, t, branch);
    }

    /// <summary>cases.S: each case's code (CALL0: the state loaded, the instruction, the state stored), and the case table.</summary>
    private static string CasesSource(List<Case> cases, string chip)
    {
        var ur = chip == "esp32" ? "expstate" : "gpio_out";
        var text = new StringBuilder($$"""
            #include "chip.h"
                .section .text, "ax"
                .literal_position
                .align 4
            load_state:
                wsr.misc1 a0
                movi a0, state
                l32i a2, a0, 56
                wsr.sar a2
                l32i a2, a0, 60
                wsr.br a2
                l32i a2, a0, 64
                wsr.acclo a2
                l32i a2, a0, 68
                wsr.acchi a2
                l32i a2, a0, 72
                wsr.m0 a2
                l32i a2, a0, 76
                wsr.m1 a2
                l32i a2, a0, 80
                wsr.m2 a2
                l32i a2, a0, 84
                wsr.m3 a2

            """);
        for (var f = 0; f < 16; f++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    lsi f{f}, a0, {88 + 4 * f}\n");
        }

        text.Append($$"""
                l32i a2, a0, 152
                wur.fcr a2
                l32i a2, a0, 156
                wur.fsr a2
                l32i a2, a0, 160
                wur.threadptr a2
                l32i a2, a0, 164
                wur.{{ur}} a2
                l32i a2, a0, 168
                wsr.scompare1 a2

            """);
        for (var r = 2; r < 16; r++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    l32i a{r}, a0, {4 * (r - 2)}\n");
        }

        text.Append("""
                rsr.misc1 a0
                ret
                .align 4
            store_state:
                wsr.misc1 a0
                movi a0, result

            """);
        for (var r = 2; r < 16; r++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    s32i a{r}, a0, {4 * (r - 2)}\n");
        }

        text.Append("""
                rsr.sar a2
                s32i a2, a0, 56
                rsr.br a2
                s32i a2, a0, 60
                rsr.acclo a2
                s32i a2, a0, 64
                rsr.acchi a2
                s32i a2, a0, 68
                rsr.m0 a2
                s32i a2, a0, 72
                rsr.m1 a2
                s32i a2, a0, 76
                rsr.m2 a2
                s32i a2, a0, 80
                rsr.m3 a2
                s32i a2, a0, 84

            """);
        for (var f = 0; f < 16; f++)
        {
            text.Append(CultureInfo.InvariantCulture, $"    ssi f{f}, a0, {88 + 4 * f}\n");
        }

        text.Append($$"""
                rur.fcr a2
                s32i a2, a0, 152
                rur.fsr a2
                s32i a2, a0, 156
                rur.threadptr a2
                s32i a2, a0, 160
                rur.{{ur}} a2
                s32i a2, a0, 164
                rsr.scompare1 a2
                s32i a2, a0, 168
                rsr.misc0 a2
                s32i a2, a0, 172
                rsr.misc1 a0
                ret

                .global level1_vector
                .align 4
            level1_vector:
                wsr.excsave1 a2
                wsr.excsave2 a3
                rsr.exccause a2
                addi a2, a2, 1
                movi a3, exception
                s32i a2, a3, 0
                rsr.excvaddr a2
                s32i a2, a3, 4
                rsr.epc1 a2
                rsr.misc3 a3
                add a2, a2, a3
                wsr.epc1 a2
                rsr.excsave1 a2
                rsr.excsave2 a3
                rfe

                .global run_case
                .align 4
            run_case:
                entry a1, 32
                s32i a0, a1, 0
                callx0 a2
                l32i a0, a1, 0
                retw

            """);
        for (var i = 0; i < cases.Count; i++)
        {
            var c = cases[i];
            var bytes = string.Join(", ", Enumerable.Range(0, c.Length).Select(b => string.Create(CultureInfo.InvariantCulture,
                $"0x{(c.Word >> (8 * b)) & 0xFF:x2}")));
            text.Append(CultureInfo.InvariantCulture, $"""
                    .align 4
                case_{i}:
                    wsr.misc2 a0
                    movi a0, {c.Length}
                    wsr.misc3 a0
                    call0 load_state
                    movi a0, 0
                    .byte {bytes}

                """);
            if (c.Branch != 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"""
                        movi.n a0, 1
                        j 1f
                        movi.n a0, 2
                    1:

                    """);
            }

            text.Append("""
                    wsr.misc0 a0
                    call0 store_state
                    rsr.misc2 a0
                    ret

                """);
        }

        text.Append("    .section .rodata\n    .align 4\n    .global cases\ncases:\n");
        foreach (var (c, i) in cases.Select((c, i) => (c, i)))
        {
            text.Append(CultureInfo.InvariantCulture,
                $"    .word case_{i}, 0x{c.Word:x8}, {c.Kind | (c.S << 8) | (c.T << 16)}\n");
        }

        return text.ToString();
    }

    /// <summary>main.c: each case's state from its number (xorshift32), the case run, what it changed printed.</summary>
    private static string Driver(int count, string chip) => $$"""
        #include "xt.h"
        #define CASES {{count}}
        #define S3 {{(chip == "esp32s3" ? 1 : 0)}}
        struct entry { void (*code)(void); uint32_t word, info; };
        extern const struct entry cases[CASES];
        void run_case(void (*code)(void));
        volatile uint32_t state[48], result[48], exception[2];
        static uint32_t scratch[1024];
        static uint32_t rng;
        static uint32_t next(void) { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return rng; }
        static const uint32_t ints[] = { 0, 1, 2, 3, 7, 8, 15, 16, 31, 32, 0xFFFFFFFF, 0x80000000, 0x7FFFFFFF, 0xFFFF, 0xFFFF0000,
            0x8000, 0x7FFF, 0xFFFF8000, 0x55555555, 0xAAAAAAAA, 0xFF, 0x80, 0x7F, 0xFFFFFF80 };
        static const uint32_t floats[] = { 0, 0x80000000, 0x3F800000, 0xBF800000, 0x3F000000, 0x40000000, 0x40400000,
            0x7F800000, 0xFF800000, 0x7FC00000, 0x7FC12345, 0xFFC00001, 0x7F800001, 0xFFA00000, 0x00000001, 0x807FFFFF,
            0x007FFFFF, 0x00800000, 0x7F7FFFFF, 0xFF7FFFFF, 0x4B800000, 0x4F000000, 0xCF000000, 0x4F800000, 0x3EAAAAAB,
            0x40490FDB, 0x33800000, 0x5F000000, 0xDF000000, 0x3F7FFFFF, 0x4EFFFFFF, 0xCF000001 };
        static uint32_t any_int(void)
        {
            uint32_t r = next();
            switch (r & 3)
            {
            case 0: return ints[(r >> 2) % (sizeof ints / 4)];
            case 1: return next() & 0xFF;
            case 2: return (uint32_t)(int32_t)(int8_t)next();
            default: return next();
            }
        }
        static uint32_t any_float(void)
        {
            uint32_t r = next();
            switch (r & 3)
            {
            case 0: case 1: return floats[(r >> 2) % (sizeof floats / 4)];
            case 2: return (next() & 0x807FFFFF) | ((112 + next() % 32) << 23);
            default: return next();
            }
        }
        static void hex(uint32_t v, int digits) { for (int i = (digits - 1) * 4; i >= 0; i -= 4) putc0("0123456789abcdef"[(v >> i) & 15]); }
        int main(void)
        {
            for (int n = 0; n < CASES; n++)
            {
                rng = 0x9E3779B9u * (uint32_t)(n + 1) ^ 0x5DEECE66u;
                for (int i = 0; i < 1024; i++) scratch[i] = (uint32_t)i * 0x01000193u ^ 0xA5C3E1F7u;
                for (int r = 0; r < 14; r++) state[r] = any_int();
                state[14] = next() & 63; state[15] = next() & 0xFFFF; state[16] = next();
                state[17] = (uint32_t)(int32_t)(int8_t)next();
                for (int m = 0; m < 4; m++) state[18 + m] = next();
                for (int f = 0; f < 16; f++) state[22 + f] = any_float();
                state[38] = next() & 3; state[39] = 0; state[40] = next(); state[41] = S3 ? next() & 0xFF : next();
                state[42] = next();
                uint32_t info = cases[n].info, kind = info & 0xFF, s = (info >> 8) & 15, t = (info >> 16) & 15;
                uint32_t base = (uint32_t)scratch;
                if (kind == 1 || kind == 4) state[s - 2] = base + next() % 2048;
                if (kind == 2) { state[s - 2] = base + next() % 1024; if (t != s) state[t - 2] = next() % 256; }
                if (kind == 3) state[s - 2] = base + 64 + next() % 1900;
                if (kind == 4 && (next() & 1))
                    state[42] = *(volatile uint32_t *)((state[s - 2] + ((cases[n].word >> 14) & 0x3FC)) & ~3u);
                exception[0] = exception[1] = 0;
                run_case(cases[n].code);
                uint32_t hash = 0x811C9DC5u;
                for (int i = 0; i < 1024; i++) hash = (hash ^ scratch[i]) * 0x01000193u;
                hex(n, 4); putc0(':');
                for (int w = 0; w < 43; w++)
                {
                    if (result[w] != state[w]) { putc0(' '); hex(w, 2); putc0('='); hex(result[w], 8); }
                }
                puts0(" m="); hex(result[43], 1);
                if (exception[0]) { puts0(" c="); hex(exception[0] - 1, 2); puts0(" v="); hex(exception[1], 8); }
                puts0(" h="); hex(hash, 8); putc0('\n');
            }
            puts0("done\n");
            return 0;
        }
        """;
}

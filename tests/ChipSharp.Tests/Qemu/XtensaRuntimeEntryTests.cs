using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Qemu;

/// <summary>
/// The xtensa runtime's own assembly run, not read: the level-1 interrupt and exception entry (xtensa_vectors.S: the
/// registers saved, the windows spilled, the dispatch, RFE), its MOVSP alloca handler (chipsharp_alloca) and the spill the
/// garbage collector's scan calls (chipsharp_spill_registers, chipsharp_scan_stack), built with the board's own linker
/// script and start-up, on Espressif's QEMU and on chipsim. CCOMPARE0's level-1 interrupt comes every few hundred
/// cycles while the program recurses through CALL4, CALL8 and CALL12 frames, runs a zero-overhead loop, shifts by SAR,
/// computes with the FPU and allocas after calls deep enough to spill its caller (each alloca is then an alloca
/// exception, through the call4, call8 and call12 underflow paths); its handler does all of that too, in another FPU
/// rounding mode, and spills every window now and then. What the program computes must be what it computes with the
/// interrupts off, and the integers what C# computes; a scan of the stack must find a value each of 23 frames keeps in a
/// register across its call.
/// </summary>
public sealed class XtensaRuntimeEntryTests : IDisposable
{
    private const int Rounds = 120;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [QemuTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public async Task The_interrupt_entry_the_alloca_handler_and_the_spill_keep_every_register_on_QEMU_and_chipsim(string board)
    {
        if (XtensaBuild.MissingEspClang.Value is { } missing)
        {
            Assert.Fail(missing);
        }

        var machine = QemuMachine.All.Single(m => m.Target == board);
        var elf = Build(machine, Path.Combine(_scratch, board));

        var qemu = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(machine, elf) with { Milliseconds = 20000 });
        Assert.True(qemu.Stop == QemuStop.Finished, qemu.ToString());
        Check(qemu.Text, "QEMU");

        var sim = Simulation.Run(new SimulationOptions { Chip = machine.Name, Image = elf, Milliseconds = 20000 });
        Assert.True(sim.ExitCode == 0 && sim.Stopped.Contains("has finished", StringComparison.Ordinal), sim.Output);
        Check(Encoding.Latin1.GetString(sim.SerialOf("UART0")), "chipsim");
    }

    /// <summary>What the program printed, line by line, against what it must have.</summary>
    private static void Check(string text, string where)
    {
        var lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(line => line.Split(' ')[0] + (line.StartsWith("scan", StringComparison.Ordinal) ? line.Split(' ')[1] : ""),
                line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1..]);
        string Line(string key) => lines.TryGetValue(key, out var words) ? string.Join(' ', words) : $"(no line {key})";
        uint Hex(string key, int word) => uint.Parse(lines[key][word], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        Assert.True(lines.ContainsKey("done"), $"{where}: the program did not finish:\n{text}");
        // the interrupts came, the handler's own sums were right every time, and it spilled the windows
        Assert.True(Hex("ints", 0) >= 200, $"{where}: only {Line("ints")} interrupts:\n{text}");
        Assert.True(Hex("errors", 0) == 0, $"{where}: the handler computed wrong sums {Line("errors")} times:\n{text}");
        Assert.True(Hex("spills", 0) > 0, $"{where}: the handler never spilled:\n{text}");
        // the integers: C#'s, with the interrupts and without; the floats: the same with and without
        var expected = Expected().ToString("x8", CultureInfo.InvariantCulture);
        Assert.True(Line("work") == $"{expected} {expected}", $"{where}: work {Line("work")}, C# {expected}:\n{text}");
        Assert.True(lines["float"][0] == lines["float"][1], $"{where}: float {Line("float")} (with, without interrupts):\n{text}");
        for (var depth = 1; depth <= 22; depth += 3)
        {
            Assert.True(Line($"scan{depth:x8}").EndsWith("all", StringComparison.Ordinal),
                $"{where}: the scan from {depth} frames found {Line($"scan{depth:x8}")}:\n{text}");
        }
    }

    /// <summary>The integers main.c's workload computes.</summary>
    private static uint Expected()
    {
        static uint Sum(int n) => (uint)(n * (n + 1) / 2);
        static uint LoopSum(int n)
        {
            var s = 0u;
            for (var k = 0; k < n; k++)
            {
                s += (uint)((k << (k & 7)) ^ k);
            }

            return s;
        }

        static uint Alloca(int n)
        {
            var s = 0u;
            for (var k = 0; k < n + 40; k++)
            {
                s += (byte)((k * 7) + n);
            }

            return Sum(20 + (n & 3)) + s;
        }

        var acc = 0u;
        unchecked
        {
            for (var i = 0; i < Rounds; i++)
            {
                acc = (acc * 31) + Sum(30 + (i % 10));
                acc = (acc * 31) + Sum(i % 40) + Sum(i % 25);
                acc = (acc * 31) + LoopSum(i % 50);
                acc = (acc * 31) + Alloca(i % 23);
                acc = (acc * 31) + Alloca(i % 11);
                acc = (acc * 31) + Alloca(i % 13);
                acc ^= acc >> (i & 15);
            }
        }

        return acc;
    }

    /// <summary>
    /// The program for the board of <paramref name="machine"/>: the xtensa runtime's start-up, vectors, start, failures,
    /// heap glue (its spill and scan) and dispatch, with <see cref="Source"/> and <see cref="Calls"/>, built by the clang
    /// toolchain with the board's memory (a heap of 4 KB, for the scan's linker symbols).
    /// </summary>
    private static string Build(QemuMachine machine, string folder)
    {
        var target = XtensaBuild.WithConsole(machine.Target, heap: "4K");
        var defines = machine == QemuMachine.Esp32s3
            ? "#define UART0 0x60000000u\n#define TIMG0 0x6001F000u\n#define RTC_CNTL 0x60008000u\n#define RWDT_CONFIG 0x98u\n" +
              "#define RWDT_PROTECT 0xB0u\n#define S3 1\n"
            : "#define UART0 0x3FF40000u\n#define TIMG0 0x3FF5F000u\n#define RTC_CNTL 0x3FF48000u\n#define RWDT_CONFIG 0x8Cu\n" +
              "#define RWDT_PROTECT 0xA4u\n#define S3 0\n";
        var code = new GeneratedCode(
        [
            XtensaRuntime.Source(HardwareContract.HeaderFileName),
            XtensaRuntime.Source(XtensaRuntime.StartupFileName),
            XtensaRuntime.Source(XtensaRuntime.VectorsFileName),
            XtensaRuntime.Source(XtensaRuntime.RuntimeFileName),
            XtensaRuntime.Source(XtensaRuntime.FailuresFileName),
            XtensaRuntime.Source(XtensaRuntime.HeapChipFileName),
            .. new XtensaRuntime().InterruptEntry(target).Files,
            new GeneratedFile("entry_test.c", defines + Source.Replace("ROUNDS", Rounds.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal)),
            new GeneratedFile("entry_calls.S", Calls),
        ]);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = "entry" }).Build(code, target).Path;
    }

    /// <summary>Recursion through CALL4 (sum4), CALL12 (sum12) and all three (mixed), a zero-overhead loop, CALLX4 and CALLX12.</summary>
    private const string Calls = """
                .text
                .literal_position
                .align 4
                .global sum4
        sum4:   entry a1, 32                // n + sum4(n - 1), through CALL4
                beqz a2, 1f
                addi a6, a2, -1
                call4 sum4
                add a2, a2, a6
        1:      retw
                .align 4
                .global sum12
        sum12:  entry a1, 48                // the same through CALL12, n kept in a11
                beqz a2, 2f
                mov a11, a2
                addi a14, a2, -1
                call12 sum12
                add a2, a11, a14
        2:      retw
                .align 4
                .global mixed
        mixed:  entry a1, 48                // n + mixed(n - 1): CALL4, CALL8 or CALL12 by n mod 4, n kept in a3
                beqz a2, 5f
                mov a3, a2
                extui a4, a2, 0, 2
                beqi a4, 1, 3f
                beqi a4, 2, 4f
                addi a14, a2, -1
                call12 mixed
                add a2, a3, a14
                retw
        3:      addi a6, a2, -1
                call4 mixed
                add a2, a3, a6
                retw
        4:      addi a10, a2, -1
                call8 mixed
                add a2, a3, a10
        5:      retw
                .align 4
                .global loopsum
        loopsum: entry a1, 32               // the sum of (k << (k & 7)) ^ k for k < n: LOOP, SSL (SAR), SLL
                movi a3, 0
                movi a4, 0
                beqz a2, 7f
                loop a2, 6f
                extui a5, a4, 0, 3
                ssl a5
                sll a6, a4
                xor a6, a6, a4
                add a3, a3, a6
                addi a4, a4, 1
        6:
        7:      mov a2, a3
                retw
                .align 4
                .global via4
        via4:   entry a1, 32                // fn(x) through CALLX4
                mov a6, a3
                callx4 a2
                mov a2, a6
                retw
                .align 4
                .global via12
        via12:  entry a1, 48                // fn(x) through CALLX12
                mov a14, a3
                callx12 a2
                mov a2, a14
                retw
        """;

    /// <summary>The program: the chip's watchdogs off, CCOMPARE0's interrupt on, the workload with and without it, the scans.</summary>
    private const string Source = """
        #include <stdint.h>
        typedef __UINTPTR_TYPE__ uintptr_t;
        #define REG(a) (*(volatile uint32_t *)(a))
        static void putc0(char c) { while (((REG(UART0 + 0x1C) >> 16) & 0xFF) >= 120) {} REG(UART0) = (uint8_t)c; }
        static void puts0(const char *s) { while (*s) putc0(*s++); }
        static void hex32(uint32_t v) { putc0(' '); for (int i = 28; i >= 0; i -= 4) putc0("0123456789abcdef"[(v >> i) & 15]); }
        int sum4(int n); int sum12(int n); int mixed(int n); int loopsum(int n);
        int via4(int (*fn)(int), int x); int via12(int (*fn)(int), int x);
        void chipsharp_spill_registers(void);
        void chipsharp_scan_stack(void (*scan)(uintptr_t *from, uintptr_t *to));

        // the board's link.head: ESP-IDF's application description, 256 bytes, its magic word alone
        __attribute__((section(".esp_app_desc"), used, aligned(16))) const uint32_t app_desc[64] = { 0xABCD5432u };

        static inline uint32_t ccount(void) { uint32_t v; __asm__ volatile("rsr %0, ccount" : "=r"(v)); return v; }
        static inline void set_compare(uint32_t v) { __asm__ volatile("wsr %0, ccompare0\n\tesync" :: "r"(v)); }
        static inline void intenable(uint32_t v) { __asm__ volatile("wsr %0, intenable\n\trsync" :: "r"(v)); }
        static inline void set_fcr(uint32_t v) { __asm__ volatile("wur.fcr %0" :: "r"(v)); }

        // the watchdogs a boot leaves running (the RTC's, timer group 0's; the S3's super watchdog feeds itself)
        void chipsharp_chip_boot(void)
        {
            REG(RTC_CNTL + RWDT_PROTECT) = 0x50D83AA1u; REG(RTC_CNTL + RWDT_CONFIG) = 0; REG(RTC_CNTL + RWDT_PROTECT) = 0;
            REG(TIMG0 + 0x64) = 0x50D83AA1u; REG(TIMG0 + 0x48) = 0; REG(TIMG0 + 0x64) = 0;
            if (S3) { REG(RTC_CNTL + 0xB8) = 0x8F1D312Au; REG(RTC_CNTL + 0xB4) |= 1u << 31; REG(RTC_CNTL + 0xB8) = 0; }
        }

        static volatile uint32_t ints, errors, spills, period = 150;
        static volatile float scale = 1.25f;

        // CCOMPARE0 (interrupt 6, level 1) every period cycles of the program's own
        void chipsharp_chip_init(void)
        {
            set_compare(ccount() + period);
            intenable(1u << 6);
            uint32_t ps; __asm__ volatile("rsil %0, 0" : "=r"(ps)); (void)ps;
        }

        static int sum(int n) { return n * (n + 1) / 2; }

        // sum4 spills every older frame, this one's caller among them, so MOVSP raises the alloca exception
        __attribute__((noinline)) static int alloca_after_deep(int n)
        {
            int deep = sum4(20 + (n & 3));
            volatile unsigned char *bytes = __builtin_alloca(n + 40);
            for (int k = 0; k < n + 40; k++) bytes[k] = (unsigned char)(k * 7 + n);
            int total = 0;
            for (int k = 0; k < n + 40; k++) total += bytes[k];
            return deep + total;
        }

        __attribute__((noinline)) static uint32_t fwork(uint32_t i)
        {
            float a = (float)i * 1.5f + 0.1f, b = scale;
            for (int k = 0; k < 6; k++) { a = a * b - (float)k; if (a > 1000.0f) a = a * 0.001f; }
            union { float f; uint32_t u; } u = { a };
            return u.u;
        }

        // the handler: the same kinds of work, checked, in another rounding mode; the next interrupt period cycles after it
        void chipsharp_isr_irq6(void)
        {
            uint32_t t = ++ints;
            set_fcr(t & 3);
            float x = scale * (float)(t & 15) + 0.3f;
            int n = (int)(t % 13);
            errors += mixed(n) != sum(n);
            errors += sum12((int)(t % 7)) != sum((int)(t % 7));
            errors += via4(alloca_after_deep, (int)(t & 7)) != alloca_after_deep((int)(t & 7));
            errors += loopsum(3) != 13 || (x > 3.0f) != ((t & 15) >= 3);
            if ((t & 7) == 0) { chipsharp_spill_registers(); spills++; }
            set_fcr(0);
            period = 150 + (t * 37) % 211;
            set_compare(ccount() + period);
        }

        static uint32_t floats;
        __attribute__((noinline)) static uint32_t workload(void)
        {
            uint32_t acc = 0;
            floats = 0;
            for (int i = 0; i < ROUNDS; i++)
            {
                acc = acc * 31 + (uint32_t)mixed(30 + i % 10);
                acc = acc * 31 + (uint32_t)sum4(i % 40) + (uint32_t)sum12(i % 25);
                acc = acc * 31 + (uint32_t)loopsum(i % 50);
                acc = acc * 31 + (uint32_t)alloca_after_deep(i % 23);
                acc = acc * 31 + (uint32_t)via4(alloca_after_deep, i % 11);
                acc = acc * 31 + (uint32_t)via12(alloca_after_deep, i % 13);
                acc ^= acc >> (i & 15);
                floats = floats * 33 + fwork((uint32_t)i);
            }
            return acc;
        }

        // frames that each keep a distinct value (0xC0DEA5nn) in a register across their call; the deepest scans the stack
        static uint32_t found;
        static void scan(uintptr_t *from, uintptr_t *to)
        {
            for (uintptr_t *p = from; p < to; p++)
            {
                uint32_t v = (uint32_t)*p;
                if ((v & 0xFFFFFF00u) == 0xC0DEA500u && (v & 0xFF) < 32) found |= 1u << (v & 31);
            }
        }
        __attribute__((noinline)) static int holder(int depth, uint32_t magic)
        {
            int r = depth > 0 ? holder(depth - 1, magic + 1) : (chipsharp_scan_stack(scan), 7);
            return r + (int)(magic & 0x1F);
        }

        int chipsharp_entry(void)
        {
            uint32_t live = workload(), live_floats = floats;
            intenable(0);
            uint32_t quiet = workload();
            puts0("ints"); hex32(ints); puts0("\nerrors"); hex32(errors); puts0("\nspills"); hex32(spills);
            puts0("\nwork"); hex32(live); hex32(quiet); puts0("\nfloat"); hex32(live_floats); hex32(floats); putc0('\n');
            for (int depth = 1; depth <= 22; depth += 3)
            {
                found = 0;
                holder(depth, 0xC0DEA500u);
                uint32_t want = (1u << (depth + 1)) - 1;
                puts0("scan"); hex32((uint32_t)depth); hex32(found); puts0((found & want) == want ? " all\n" : " missing\n");
            }
            puts0("done\n");
            return 0;
        }
        """;
}

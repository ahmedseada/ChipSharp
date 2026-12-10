using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.Xtensa;

/// <summary>
/// The runtime parts every Xtensa chip with the windowed register option (the ESP32's LX6 and the ESP32-S3's LX7) shares,
/// as freestanding C and assembly that the toolchain compiles with the program:
/// <list type="bullet">
/// <item><see cref="HardwareContract.HeaderFileName"/>: the hardware contract (src/ChipSharp.Runtime.Shared), the
/// functions every chip's runtime provides, which every chip runtime's C file includes.</item>
/// <item><see cref="StartupFileName"/>: the reset handler <c>chipsharp_reset</c>, the program's entry point (the
/// interrupts masked, VECBASE at the vectors, one register window, the stack, the FPU on, the program's PS, the chip's
/// first steps, <c>chipsharp_chip_boot</c>, weak: the ESP32s stop their watchdogs there, then <c>chipsharp_start</c>);
/// <c>chipsharp_spill_registers</c>, which puts every register window on the stack (the heap's scan calls it); and
/// <c>chipsharp_stack_overflow</c>, for the code generator's stack checks.</item>
/// <item><see cref="VectorsFileName"/>: the vectors VECBASE points at, with the window overflow and underflow handlers
/// the windowed ABI needs, and the level-1 interrupt and exception entry (registers saved, the register windows spilled,
/// then the dispatch in C, or the failure stop for an exception).</item>
/// <item><see cref="RuntimeFileName"/>: <c>chipsharp_start</c>, which copies .data (unless it was loaded where it is),
/// zeroes .bss, runs <c>chipsharp_chip_init</c> (weak, empty), the program (<c>chipsharp_entry</c>) and
/// <c>chipsharp_halt</c> (WAITI forever); and the contract's weak <c>chipsharp_before_halt</c>.</item>
/// <item><see cref="HelpersFileName"/>: what LLVM calls for what the core has no instruction for: 64-bit division and
/// remainder (<c>__udivdi3</c> and friends), and memcpy, memmove, memset and memcmp; the RISC-V runtime's own file,
/// portable C with 32-bit division alone, which the core's DIV32 has.</item>
/// <item>Float math in software where the core has no instruction: <see cref="CompilerRt"/> (the compiler-rt files the
/// armv6m runtime ships, which define the plain names LLVM calls here: <c>__divsf3</c>, as the FPU has division steps but
/// no division; every double operation, <c>__adddf3</c>, <c>__muldf3</c>, <c>__extendsfdf2</c>, ..., as it has no double;
/// the 64-bit conversions), and the shared fmod and Math methods (<see cref="FloatMathFileName"/>,
/// <see cref="MathFileNames"/>).</item>
/// <item><see cref="FailuresFileName"/>: what an index outside an array (and the other failures .NET throws an exception
/// for) does on a chip whose runtime says nothing: the failure stop, <c>chipsharp_halt_failure</c> (BREAK 1, 15). Weak,
/// so a chip runtime with a console replaces them.</item>
/// <item><see cref="DispatchFileName"/> (<see cref="InterruptEntry"/>): the level-1 interrupt dispatch, written for the
/// target (<see cref="Dispatch"/>): each pending, enabled level-1 interrupt runs <c>chipsharp_isr_irq&lt;n&gt;</c>, weak,
/// for the chip's 32 (its "vectors"); an exception is <c>chipsharp_exception</c>, weak, the failure stop.</item>
/// <item>For a target with a heap: objects, the allocator and the garbage collector, shared with the other runtimes, and
/// what they need from the chip (<see cref="HeapChipFileName"/>: the heap region, the stack scanned from its stack
/// pointer to <c>__chipsharp_stack_top</c> once <c>chipsharp_spill_registers</c> has put the register windows there,
/// interrupts masked around an event's add and remove, no allocation in an interrupt handler).</item>
/// </list>
/// The sources use the symbols of the linker script the clang toolchain writes for chips (__chipsharp_data_start,
/// __chipsharp_stack_top, ...). A chip's runtime adds its own files to these (the esp32 and esp32s3 runtimes); on its
/// own, this runtime runs a program that only computes. The linker keeps only the functions a program uses. A target of
/// this runtime must give its "cpu" (clang's -mcpu: esp32, esp32s3), which picks the core and with it the windowed ABI
/// these files are written for.
/// </summary>
public sealed class XtensaRuntime : IArchRuntime
{
    public const string StartupFileName = "xtensa_startup.S";

    /// <summary>The assembly file with the vectors and the level-1 interrupt and exception entry.</summary>
    public const string VectorsFileName = "xtensa_vectors.S";

    /// <summary>The C file with chipsharp_start and the program's end.</summary>
    public const string RuntimeFileName = "xtensa_runtime.c";

    /// <summary>The RISC-V runtime's helpers (64-bit division, memcpy and friends), portable C this runtime shares.</summary>
    public const string HelpersFileName = "riscv32_helpers.c";

    /// <summary>The C file with the weak failure functions (ChipSharp_Runtime_IndexOutOfRange and friends).</summary>
    public const string FailuresFileName = "xtensa_failures.c";

    /// <summary>The C file with the level-1 interrupt dispatch, which <see cref="InterruptEntry"/> writes for the target.</summary>
    public const string DispatchFileName = "xtensa_dispatch.c";

    /// <summary>The C file with fmod and the Math methods (src/ChipSharp.Runtime.Shared).</summary>
    public const string FloatMathFileName = "chipsharp_float_math.c";

    /// <summary>
    /// The C files with the transcendental functions of Math and MathF (src/ChipSharp.Runtime.Shared, shared with the
    /// other runtimes): ChipSharp's entry points, and the functions they call from musl and from AMD's math library.
    /// </summary>
    public static IReadOnlyList<string> MathFileNames { get; } =
        ["chipsharp_math.c", "chipsharp_math_musl.c", "chipsharp_math_amd.c"];

    /// <summary>Strings (src/ChipSharp.Runtime.Shared): their descriptors, and what reads them and chars.</summary>
    public const string StringFileName = "chipsharp_string.c";

    /// <summary>The text of C#'s throw (src/ChipSharp.Runtime.Shared).</summary>
    public const string ExceptionsFileName = "chipsharp_exceptions.c";

    /// <summary>Objects, the allocator and the garbage collector (src/ChipSharp.Runtime.Shared), for a target with a heap.</summary>
    public const string HeapFileName = "chipsharp_heap.c";

    /// <summary>What the heap needs from an Xtensa chip.</summary>
    public const string HeapChipFileName = "xtensa_heap.c";

    /// <summary>
    /// The header a chip runtime adds to a build when it gives <c>chipsharp_heap_memory</c> itself (the ESP32's, for a heap
    /// in the board's PSRAM, which it brings up first): <see cref="HeapChipFileName"/> then leaves its own out
    /// (<c>__has_include</c>). <see cref="HeapMemoryHeader"/> is the file.
    /// </summary>
    public const string HeapMemoryHeaderFileName = "xtensa_heap_memory.h";

    /// <summary>The file <see cref="HeapMemoryHeaderFileName"/>: a comment that says why it is there; nothing includes it.</summary>
    public static GeneratedFile HeapMemoryHeader { get; } = new(HeapMemoryHeaderFileName,
        "// ChipSharp runtime for Xtensa chips: this build's chip runtime gives chipsharp_heap_memory itself (the ESP32's\n" +
        "// esp32_psram.c, for a heap in the board's PSRAM), so xtensa_heap.c, which looks for this header, leaves its own out.\n");

    /// <summary>
    /// The header a chip runtime adds to a build whose heap has a region the board may not have (a PSRAM that some of the
    /// board's modules carry: "link.heap" lists it after the first), with the chip's file that brings it up: that file
    /// includes it and gives <c>chipsharp_heap_optional_region</c> (the region's place) and <c>chipsharp_heap_optional</c>;
    /// src/ChipSharp.Runtime.Shared/chipsharp_heap.c looks for it (<c>__has_include</c>, no include) and takes the region
    /// only when found. <see cref="HeapOptionalHeader"/> writes it.
    /// </summary>
    public const string HeapOptionalHeaderFileName = "chipsharp_heap_optional.h";

    /// <summary>
    /// <see cref="HeapOptionalHeaderFileName"/> for the region <paramref name="region"/> of "link.heap" (1 or more: its place
    /// in the list), CHIPSHARP_HEAP_OPTIONAL; with <paramref name="defines"/> after it, the chip runtime's own (name, value).
    /// </summary>
    public static GeneratedFile HeapOptionalHeader(int region, params (string Name, int Value)[] defines)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(region, 1);
        ArgumentNullException.ThrowIfNull(defines);
        var text = new System.Text.StringBuilder()
            .Append("// ChipSharp runtime: this build's heap has a region the board may not have, \"link.heap\"'s region ")
            .Append(region.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(" (from 0): the chip's runtime\n")
            .Append("// brings it up (chipsharp_heap_optional) and chipsharp_heap.c takes it only when it is found.\n")
            .Append("#ifndef CHIPSHARP_HEAP_OPTIONAL_H\n#define CHIPSHARP_HEAP_OPTIONAL_H\n\n")
            .Append("#define CHIPSHARP_HEAP_OPTIONAL ").Append(region.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        foreach (var (name, value) in defines)
        {
            text.Append("#define ").Append(name).Append(' ').Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        }

        return new GeneratedFile(HeapOptionalHeaderFileName, text.Append("\n#endif\n").ToString());
    }

    /// <summary>What makes strings (src/ChipSharp.Runtime.Shared), for a target with a heap.</summary>
    public const string StringHeapFileName = "chipsharp_string_heap.c";

    /// <summary>The text of floats and doubles (src/ChipSharp.Runtime.Shared), which strings on the heap need.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The target setting with the number of the core's interrupts: 32 on the ESP32 and the ESP32-S3.</summary>
    public const string VectorsSetting = "vectors";

    /// <summary>
    /// The target setting with the core's level-1 interrupts, a bit each (core-isa.h's XCHAL_INTLEVEL1_MASK): the ones the
    /// level-1 entry dispatches.
    /// </summary>
    public const string Level1Setting = "xtensa.level1Interrupts";

    /// <summary>The most interrupts an Xtensa core has (XCHAL_NUM_INTERRUPTS at most 32: INTERRUPT is one word).</summary>
    public const int MostVectors = 32;

    public string Name => "xtensa";

    /// <summary>
    /// The reset handler and the vectors, the start and the stops, the compiler's helper functions and float math,
    /// strings, the failures; the heap for a target with one.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckCpu(target);
        return new RuntimeSources(
        [
            Source(HardwareContract.HeaderFileName),
            Source(StartupFileName), Source(VectorsFileName), Source(RuntimeFileName), Source(HelpersFileName),
            .. CompilerRt.Sources(),
            Source(FloatMathFileName), .. MathFileNames.Select(Source), Source(StringFileName), Source(ExceptionsFileName),
            Source(FailuresFileName),
            .. target.HasHeap
                ? [Source(HeapFileName), Source(HeapChipFileName), Source(StringHeapFileName), Source(FloatTextFileName)]
                : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>The level-1 interrupt dispatch, for the target's interrupts ("vectors") and level-1 ones.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([new GeneratedFile(DispatchFileName, Dispatch(target.Name, VectorCount(target), Level1Mask(target)))]);
    }

    /// <summary>Nothing: ChipSharp's few atomic steps mask the interrupts around them (the heap's lock).</summary>
    public RuntimeSources Atomics(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([]);
    }

    /// <summary>
    /// Stops the build unless <paramref name="target"/> names its core ("cpu", clang's -mcpu): without one clang builds
    /// for a generic Xtensa with the CALL0 ABI, which this runtime's windowed code does not call.
    /// </summary>
    public static void CheckCpu(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(target.Cpu))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'cpu' is missing: the Xtensa core, as clang's -mcpu names it " +
                "(esp32, esp32s3), which picks its options and the windowed ABI the xtensa runtime is written for.");
        }
    }

    /// <summary>The number of the core's interrupts, from the target's <see cref="VectorsSetting"/>.</summary>
    public static int VectorCount(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var setting = target.Setting(VectorsSetting) ?? throw new ChipSharpException(
            $"Target '{target.Name}': '{VectorsSetting}' is missing: the number of the core's interrupts (32 on the ESP32).");
        return int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && count is >= 1 and <= MostVectors
            ? count
            : throw new ChipSharpException(
                $"Target '{target.Name}': '{VectorsSetting}' is \"{setting}\"; it must be the number of the core's " +
                $"interrupts, from 1 to {MostVectors} (32 on the ESP32).");
    }

    /// <summary>The core's level-1 interrupts, a bit each, from the target's <see cref="Level1Setting"/>.</summary>
    public static uint Level1Mask(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var setting = target.Setting(Level1Setting) ?? throw new ChipSharpException(
            $"Target '{target.Name}': '{Level1Setting}' is missing: the core's level-1 interrupts, a bit each " +
            "(core-isa.h's XCHAL_INTLEVEL1_MASK: \"0x000637ff\" on the ESP32).");
        return setting.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(setting.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var mask)
            ? mask
            : throw new ChipSharpException($"Target '{target.Name}': '{Level1Setting}' is \"{setting}\"; it must be a hex " +
                "number, the core's level-1 interrupts a bit each, e.g. \"0x000637ff\".");
    }

    /// <summary>
    /// The C of the level-1 dispatch for <paramref name="count"/> interrupts, of which <paramref name="level1"/>'s are
    /// level 1: <c>chipsharp_level1_interrupt</c>, which the interrupt entry (xtensa_vectors.S) calls with the registers
    /// saved and the windows spilled, runs the handler of each level-1 interrupt that is pending and enabled (INTERRUPT
    /// and INTENABLE), lowest first: <c>chipsharp_isr_irq&lt;n&gt;</c>, weak, <c>chipsharp_unhandled_interrupt</c> (the
    /// failure stop) unless a chip runtime or a program's [Interrupt] method defines it; while it runs,
    /// <c>chipsharp_in_interrupt</c> is 1. An exception is <c>chipsharp_exception</c> (weak): the failure stop.
    /// </summary>
    public static string Dispatch(string target, int count, uint level1)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostVectors);
        var number = count.ToString(CultureInfo.InvariantCulture);
        var mask = count == 32 ? level1 : level1 & ((1u << count) - 1);
        var text = new StringBuilder()
            .Append("// ChipSharp runtime for Xtensa chips: the level-1 interrupt dispatch of target '").Append(target).Append("', ")
            .Append(number).Append(" interrupts (its \"").Append(VectorsSetting).Append("\"), level 1 those of 0x")
            .Append(mask.ToString("x8", CultureInfo.InvariantCulture)).Append(" (its \"").Append(Level1Setting)
            .Append("\"), written by the xtensa runtime.\n")
            .Append("""
                //
                // The level-1 interrupt entry (xtensa_vectors.S) calls chipsharp_level1_interrupt with the registers saved,
                // the register windows spilled and PS.INTLEVEL 1, so that no other level-1 interrupt comes: it runs the
                // handler of each pending, enabled level-1 interrupt (INTERRUPT and INTENABLE), lowest first,
                // chipsharp_isr_irq<n>, which a chip runtime, or a program's [Interrupt] method, defines (the target's
                // "interrupts" table names each event's interrupt). Every one nobody defines is
                // chipsharp_unhandled_interrupt, which stops the program as a failure does: an interrupt was turned on
                // with nothing to handle it, and the core would come back to it again and again. A handler clears its
                // interrupt's request (at its source, or INTCLEAR for an edge-triggered or software interrupt), or it
                // comes again. An exception is the program gone wrong (an instruction the core does not have, an address
                // nothing is at, a division by zero): chipsharp_exception, the failure stop.

                __attribute__((noreturn)) void chipsharp_halt_failure(void);

                // How many interrupt handlers run now: 0, or 1 in one (they do not nest), for the heap's check
                volatile unsigned int chipsharp_in_interrupt;

                void chipsharp_unhandled_interrupt(void)
                {
                    chipsharp_halt_failure();
                }

                // An exception: its EXCCAUSE, where it was (EPC1) and the address it was about (EXCVADDR)
                __attribute__((weak, noreturn)) void chipsharp_exception(unsigned int cause, unsigned int pc, unsigned int address)
                {
                    (void)cause;
                    (void)pc;
                    (void)address;
                    chipsharp_halt_failure();
                }

                #define CHIPSHARP_HANDLER(name) void name(void) __attribute__((weak, alias("chipsharp_unhandled_interrupt")))


                """);
        for (var id = 0; id < count; id++)
        {
            text.Append("CHIPSHARP_HANDLER(").Append(Handler(id)).Append(");\n");
        }

        text.Append("\nstatic void (*const chipsharp_isr_handlers[").Append(number).Append("])(void) =\n{\n");
        for (var id = 0; id < count; id++)
        {
            text.Append("    ").Append(Handler(id)).Append(",\n");
        }

        return text.Append("};\n").Append($$"""

            void chipsharp_level1_interrupt(void)
            {
                unsigned int pending, enabled;
                __asm__ volatile("rsr %0, INTERRUPT" : "=r"(pending));
                __asm__ volatile("rsr %0, INTENABLE" : "=r"(enabled));
                pending &= enabled & 0x{{mask.ToString("x8", CultureInfo.InvariantCulture)}}u;
                chipsharp_in_interrupt = 1;
                while (pending != 0)
                {
                    unsigned int id = (unsigned int)__builtin_ctz(pending);
                    pending &= pending - 1;
                    chipsharp_isr_handlers[id]();
                }

                chipsharp_in_interrupt = 0;
            }

            """).ToString().ReplaceLineEndings("\n");
    }

    /// <summary>The handler of interrupt <paramref name="id"/>: the name the code generator exports an [Interrupt] method's entry by.</summary>
    public static string Handler(int id) => "chipsharp_isr_irq" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="StartupFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(XtensaRuntime), fileName));
}

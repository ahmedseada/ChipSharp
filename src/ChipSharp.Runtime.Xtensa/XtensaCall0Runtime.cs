using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.Xtensa;

/// <summary>
/// The runtime parts every Xtensa chip without the windowed register option shares (the call0 ABI: the ESP8266's LX106,
/// QEMU's core-lx106/core-isa.h XCHAL_HAVE_WINDOWED 0), as freestanding C and assembly that the toolchain compiles with the
/// program; beside the windowed runtime (<see cref="XtensaRuntime"/>), whose C it shares where nothing differs:
/// <list type="bullet">
/// <item><see cref="StartupFileName"/>: the reset handler <c>chipsharp_reset</c>, in .iram.text (the interrupts masked,
/// VECBASE at the vectors, the stack, the program's PS, the chip's first steps, <c>chipsharp_chip_boot</c>, weak: the
/// ESP8266 stops its watchdog and turns its flash cache on there, then <c>chipsharp_start</c>); and
/// <c>chipsharp_stack_overflow</c>, for the code generator's stack checks. No register windows, so nothing to spill.</item>
/// <item><see cref="VectorsFileName"/>: the vectors at the LX106's offsets (no window vectors), and the level-1 interrupt
/// and exception entry, which saves the 16 address registers, PS, EPC1 and SAR, then runs the dispatch in C or the failure
/// stop for an exception.</item>
/// <item>The windowed runtime's <see cref="XtensaRuntime.RuntimeFileName"/> (<c>chipsharp_start</c>, <c>chipsharp_halt</c>)
/// and its level-1 dispatch (<see cref="XtensaRuntime.Dispatch"/>: the core's INTERRUPT and INTENABLE are the same), the
/// RISC-V runtime's helpers (64-bit division, memcpy and friends), and <see cref="HelpersFileName"/>: the 32-bit division
/// and the 64-bit product a core without DIV32 and MUL32_HIGH calls for (__divsi3, __udivsi3, __modsi3, __umodsi3,
/// __muldi3).</item>
/// <item>Float arithmetic in software (<see cref="CompilerRt"/>, as the core has no FPU), and the shared fmod, Math
/// methods, strings and C#'s throw.</item>
/// <item><see cref="FailuresFileName"/>: the weak failure functions and the failure stop (BREAK 1, 15 with the level-1
/// interrupts masked, below the LX106's debug level 2).</item>
/// <item>For a target with a heap: objects, the allocator and the garbage collector, shared with the other runtimes, and
/// what they need from the chip (<see cref="HeapChipFileName"/>: the stack scanned with a0 and a12-a15 stored first).</item>
/// </list>
/// A target of this runtime gives its "cpu" (clang's -mcpu: esp8266), which picks the core and with it the call0 ABI, its
/// "vectors" and "xtensa.level1Interrupts" (the dispatch's), and the "link.ramCode" region the reset handler, the vectors
/// and the exception entry run from (the ESP8266's IRAM: they run before its code region, the flash, can be read).
/// </summary>
public sealed class XtensaCall0Runtime : IArchRuntime
{
    /// <summary>The assembly file with the reset handler and the stack check's end.</summary>
    public const string StartupFileName = "xtensa_call0_startup.S";

    /// <summary>The assembly file with the vectors and the level-1 interrupt and exception entry.</summary>
    public const string VectorsFileName = "xtensa_call0_vectors.S";

    /// <summary>The C file with the 32-bit division and the 64-bit product.</summary>
    public const string HelpersFileName = "xtensa_call0_helpers.c";

    /// <summary>The C file with the weak failure functions and the failure stop.</summary>
    public const string FailuresFileName = "xtensa_call0_failures.c";

    /// <summary>What the heap needs from a call0 Xtensa chip.</summary>
    public const string HeapChipFileName = "xtensa_call0_heap.c";

    public string Name => "xtensa-call0";

    /// <summary>
    /// The reset handler and the vectors, the start and the stops, the compiler's helper functions and float math, strings,
    /// the failures; the heap for a target with one.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckCpu(target);
        return new RuntimeSources(
        [
            XtensaRuntime.Source(HardwareContract.HeaderFileName),
            XtensaRuntime.Source(StartupFileName), XtensaRuntime.Source(VectorsFileName),
            XtensaRuntime.Source(XtensaRuntime.RuntimeFileName), XtensaRuntime.Source(XtensaRuntime.HelpersFileName),
            XtensaRuntime.Source(HelpersFileName),
            .. CompilerRt.Sources(),
            XtensaRuntime.Source(XtensaRuntime.FloatMathFileName), .. XtensaRuntime.MathFileNames.Select(XtensaRuntime.Source),
            XtensaRuntime.Source(XtensaRuntime.StringFileName), XtensaRuntime.Source(XtensaRuntime.ExceptionsFileName),
            XtensaRuntime.Source(FailuresFileName),
            .. target.HasHeap
                ? [XtensaRuntime.Source(XtensaRuntime.HeapFileName), XtensaRuntime.Source(HeapChipFileName),
                    XtensaRuntime.Source(XtensaRuntime.StringHeapFileName), XtensaRuntime.Source(XtensaRuntime.FloatTextFileName)]
                : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>The level-1 interrupt dispatch, for the target's interrupts ("vectors") and level-1 ones: the windowed runtime's.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([new GeneratedFile(XtensaRuntime.DispatchFileName, XtensaRuntime.Dispatch(target.Name,
            XtensaRuntime.VectorCount(target), XtensaRuntime.Level1Mask(target)))]);
    }

    /// <summary>Nothing: ChipSharp's few atomic steps mask the interrupts around them (the heap's lock); the core has no S32C1I.</summary>
    public RuntimeSources Atomics(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([]);
    }

    /// <summary>
    /// Stops the build unless <paramref name="target"/> names its core ("cpu", clang's -mcpu): without one clang builds for a
    /// generic Xtensa, whose instructions (and so the helpers' calls) are not the core's.
    /// </summary>
    public static void CheckCpu(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(target.Cpu))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'cpu' is missing: the Xtensa core, as clang's -mcpu names it " +
                "(esp8266), which picks its options and the call0 ABI the xtensa-call0 runtime is written for.");
        }
    }
}

using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.ArmV7M;

/// <summary>
/// The runtime parts every ARMv7-M chip (Cortex-M3, M4 and M7: STM32F1/F4/H7, nRF52, ...; and ARMv8-M Mainline's M33,
/// whose code is the same) shares, as freestanding C that the toolchain compiles with the program. Everything that
/// differs from one chip to another is data in its target file: the processor ("triple", "cpu"), the FPU and how floats
/// are passed ("mfpu", "mfloatAbi"), the chip's interrupts ("vectors") and its NVIC's bits of priority
/// ("nvicPriorityBits"), which <see cref="ConfigHeader"/> gives the C as armv7m_config.h:
/// <list type="bullet">
/// <item><see cref="StartupFileName"/>: the reset handler <c>chipsharp_reset</c>, which turns the FPU on first when the
/// code is built for one (CPACR), then copies .data, zeroes .bss, points VTOR at the vector table, gives every interrupt
/// the lowest priority, calls <c>chipsharp_chip_init</c> (empty unless the chip's runtime defines it), runs
/// <c>chipsharp_entry</c> and stops (<c>chipsharp_halt</c>: every interrupt off, WFI).</item>
/// <item><see cref="VectorsFileName"/> (<see cref="InterruptEntry"/>): the vector table for the target, the core's 16
/// entries and <c>chipsharp_isr_irq0</c> to <c>chipsharp_isr_irq&lt;vectors - 1&gt;</c>, each weak.</item>
/// <item><see cref="HeaderFileName"/>: what the base's and a chip runtime's C share: the SCB, SysTick and NVIC, BASEPRI's
/// masking, the wait for an interrupt, the time's functions.</item>
/// <item><see cref="SysTickFileName"/> and <see cref="TimeFileName"/>: the microseconds since start-up on SysTick, and on
/// them and the chip's alarm (<c>chipsharp_alarm_set</c>) the delays, the clock, the timer event, Interrupts.Off and the
/// registers.</item>
/// <item><see cref="HelpersFileName"/>: what LLVM calls for what ARMv7-M has no instruction for: the 64-bit division (on
/// UDIV) and the memory functions. ARMv6-M's 32-bit division, 64-bit multiply and shifts are not needed.</item>
/// <item>Float math: compiler-rt (<see cref="CompilerRt"/>, the armv6m runtime's copy) for what the chip's FPU does not do,
/// all of it on a Cortex-M3 (<see cref="FloatHardwareOf"/>), ARMv6-M's comparisons (armv6m_float_compare.c) and the
/// shared fmod and Math methods.</item>
/// <item>ARMv6-M's failures (armv6m_failures.c: the failure stop, a breakpoint; the stack overflow's stop), weak, and for
/// a chip with a console, <see cref="ConsoleFailuresFileName"/>: .NET's messages, said where Console.WriteLine
/// writes.</item>
/// <item>For a target with a heap: objects, the allocator and the garbage collector, shared with the other runtimes, and
/// what they need from the chip (<see cref="HeapChipFileName"/>).</item>
/// <item>For a chip runtime whose console is the chip's own USB port, which adds them to its USB files:
/// <see cref="UsbFileName"/> and <see cref="UsbConsoleFileName"/>, what every such chip's USB file shares, compiled in
/// its object.</item>
/// </list>
/// A chip's runtime adds its own files to these (the stm32f103 runtime: the clock, its alarm on a timer, the pins and
/// peripherals); on its own, this runtime runs a program that only computes. The linker keeps only what a program uses.
/// </summary>

public sealed class ArmV7MRuntime : IArchRuntime
{
    public const string HeaderFileName = "armv7m.h";
    public const string ConfigFileName = "armv7m_config.h";

    /// <summary>The "cpu" of a target whose core reorders memory accesses (armv7m_time.c, "Registers", has the sources).</summary>
    private const string ReorderingCpu = "cortex-m7";
    public const string StartupFileName = "armv7m_startup.c";
    public const string VectorsFileName = "armv7m_vectors.c";
    public const string SysTickFileName = "armv7m_systick.c";
    public const string TimeFileName = "armv7m_time.c";
    public const string HelpersFileName = "armv7m_helpers.c";
    public const string HeapChipFileName = "armv7m_heap.c";

    /// <summary>
    /// The header a chip runtime adds to a build when it gives <c>chipsharp_heap_memory</c> itself (the RP2350's, for a heap
    /// in the board's PSRAM, which it brings up first): <see cref="HeapChipFileName"/> then leaves its own out
    /// (<c>__has_include</c>). <see cref="HeapMemoryHeader"/> is the file.
    /// </summary>
    public const string HeapMemoryHeaderFileName = "armv7m_heap_memory.h";

    /// <summary>The file <see cref="HeapMemoryHeaderFileName"/>: a comment that says why it is there; nothing includes it.</summary>
    public static GeneratedFile HeapMemoryHeader { get; } = new(HeapMemoryHeaderFileName,
        "// ChipSharp runtime for ARMv7-M chips: this build's chip runtime gives chipsharp_heap_memory itself (the RP2350's\n" +
        "// rp2350_psram.c, for a heap in the board's PSRAM), so armv7m_heap.c, which looks for this header, leaves its own out.\n");

    /// <summary>The failures said on the console (.NET's messages), for a chip runtime whose target has one.</summary>
    public const string ConsoleFailuresFileName = "armv7m_console_failures.c";

    /// <summary>
    /// The header with what chipsharp_usb_cdc.c asks of a chip whose console is its own USB port that is this base's (the
    /// masks, the console's waits, the time) and the system reset of the 1200-baud touch: the STM32F103's, STM32F411's,
    /// STM32H743's, nRF52840's and RP2350's USB files include it, so it is compiled in their objects (each program the
    /// same, to the byte, as when they had it themselves). Those runtimes add it to their USB files.
    /// </summary>
    public const string UsbFileName = "armv7m_usb.h";

    /// <summary>
    /// The header with the USB console's functions of the hardware contract (Console.Write, the failures' messages,
    /// Console.Read) and the program's end (answering the PC for ever, the HardFault's handler), for the same chips, which
    /// name their USB interrupt and their controller's poll before they include it (<see cref="UsbFileName"/>).
    /// </summary>
    public const string UsbConsoleFileName = "armv7m_usb_console.h";

    /// <summary>The target setting with the chip's interrupts: IRQ 0 to vectors - 1 (43 on the STM32F103C8).</summary>
    public const string VectorsSetting = "vectors";

    /// <summary>The target setting with the bits of priority the chip's NVIC implements (4 on STM32 chips, 3 on nRF52).</summary>
    public const string PriorityBitsSetting = "nvicPriorityBits";

    /// <summary>The most interrupts ARMv7-M's NVIC has (ARMv7-M ARM B3.4.1): 496.</summary>
    public const int MostVectors = 496;

    public string Name => "armv7m";

    /// <summary>
    /// The configuration, the reset handler, the time, the compiler's helpers and float math, strings, the failures (with
    /// .NET's messages on a target with a console); the heap for a target with one.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var hardware = FloatHardwareOf(target);
        return new RuntimeSources(
        [
            Source(HardwareContract.HeaderFileName), new GeneratedFile(ConfigFileName, ConfigHeader(target)), Source(HeaderFileName),
            Source(StartupFileName), Source(SysTickFileName), Source(TimeFileName), Source(HelpersFileName),
            Source(ArmV6MRuntime.FloatCompareFileName), Source(ArmV6MRuntime.FloatMathFileName),
            .. ArmV6MRuntime.MathFileNames.Select(Source),
            .. CompilerRt.Sources(hardware, IsHardFloatAbi(target)),
            Source(ArmV6MRuntime.FailuresFileName), Source(ArmV6MRuntime.StringFileName), Source(ArmV6MRuntime.ExceptionsFileName),
            .. target.HasConsole ? [Source(ConsoleFailuresFileName)] : Array.Empty<GeneratedFile>(),
            .. target.HasHeap
                ? [Source(ArmV6MRuntime.HeapFileName), Source(HeapChipFileName), Source(ArmV6MRuntime.StringHeapFileName),
                    Source(ArmV6MRuntime.FloatTextFileName)]
                : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>The vector table, for as many interrupts as the target's <see cref="VectorsSetting"/> says.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([new GeneratedFile(VectorsFileName, Vectors(target.Name, VectorCount(target)))]);
    }

    /// <summary>Nothing: ChipSharp's few atomic steps mask the interrupts around them (the heap's lock).</summary>
    public RuntimeSources Atomics(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([]);
    }

    /// <summary>
    /// The number of the chip's interrupts, from the target's <see cref="VectorsSetting"/>; and the vector table's
    /// alignment, "link.vectorAlign", checked against it: VTOR needs the table aligned to its size rounded up to a power
    /// of two, 128 bytes at least (ARMv7-M ARM B3.2.5).
    /// </summary>
    public static int VectorCount(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var count = Number(target, VectorsSetting, 1, MostVectors,
            "the chip's interrupts, IRQ 0 to vectors - 1, from its reference manual's vector table (43 on the STM32F103C8)");
        var needed = Math.Max(128, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(16 + count) * 4u));
        if (target.Setting("link.vectorAlign") is { } align
            && (!int.TryParse(align, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) || bytes < needed))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'link.vectorAlign' is {align}; the vector table of " +
                $"{16 + count} entries (the core's 16 and its {count} interrupts) needs {needed}: VTOR takes a table " +
                "aligned to its size rounded up to a power of two (ARMv7-M ARM B3.2.5).");
        }

        return count;
    }

    /// <summary>The bits of priority the chip's NVIC implements, the target's <see cref="PriorityBitsSetting"/>: 3 to 8.</summary>
    public static int PriorityBits(TargetDescription target) =>
        Number(target, PriorityBitsSetting, 3, 8,
            "the bits of priority its NVIC implements, from its reference manual (4 on STM32 chips, 3 on the nRF52840)");

    /// <summary>
    /// What the target's FPU does (its "mfpu", as clang names it), when its float ABI uses it ("mfloatAbi" not "soft"):
    /// none, floats (fpv4-sp-d16, fpv5-sp-d16), or floats and doubles (fpv5-d16). An FPU the runtime does not know is an
    /// error, naming those it does.
    /// </summary>
    public static FloatHardware FloatHardwareOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var fpu = target.Setting("mfpu") ?? "none";
        var abi = target.Setting("mfloatAbi") ?? "soft";
        if (abi is not ("soft" or "softfp" or "hard"))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'mfloatAbi' is \"{abi}\"; it is \"soft\" (no FPU, or " +
                "floats passed in the integer registers and computed in software), \"softfp\" or \"hard\" (passed in the " +
                "FPU's registers), as clang's -mfloat-abi.");
        }

        var hardware = fpu switch
        {
            "none" => FloatHardware.None,
            "fpv4-sp-d16" or "fpv5-sp-d16" => FloatHardware.Single,
            "fpv5-d16" => FloatHardware.Double,
            _ => throw new ChipSharpException($"Target '{target.Name}': 'mfpu' is \"{fpu}\", which the armv7m runtime does " +
                "not know: it is \"none\" (Cortex-M3), \"fpv4-sp-d16\" (Cortex-M4F), \"fpv5-sp-d16\" (Cortex-M7 and M33 " +
                "with the single-precision FPU) or \"fpv5-d16\" (Cortex-M7 with the double-precision FPU), as clang's -mfpu."),
        };
        if (hardware != FloatHardware.None && abi == "soft")
        {
            // the FPU is there, but the code is built not to use it: compiler-rt does everything
            return FloatHardware.None;
        }

        return hardware;
    }

    /// <summary>True when floats are passed in the FPU's registers ("mfloatAbi" "hard").</summary>
    public static bool IsHardFloatAbi(TargetDescription target) => target.Setting("mfloatAbi") == "hard";

    /// <summary>
    /// armv7m_config.h for <paramref name="target"/>: the chip's interrupts, its NVIC's bits of priority, the entry of
    /// the timer event's method (the target's "interrupts.timer.irq"), which armv7m_time.c calls, and on a Cortex-M7 (the
    /// target's "cpu") that the core reorders memory accesses, for armv7m_time.c's barriers of <c>Registers</c>.
    /// </summary>
    public static string ConfigHeader(TargetDescription target) => ConfigHeader(target, null);

    /// <summary>
    /// armv7m_config.h for <paramref name="target"/> under a resident supervisor (<paramref name="supervisor"/>: Nordic's MBR
    /// and SoftDevice, below a program the nRF52840 links for them): what <see cref="ConfigHeader(TargetDescription)"/>
    /// writes, then <c>CHIPSHARP_ARMV7M_VECTORS_FORWARDED</c> (the start-up leaves VTOR at the reset's 0, the supervisor's
    /// table, which forwards the program's interrupts to its table) and <c>CHIPSHARP_ARMV7M_SVCALL_PRIORITY</c> (SVCall at
    /// the supervisor's priority level, not the runtime's lowest). Null: the plain header, as every other build has it.
    /// </summary>
    public static string ConfigHeader(TargetDescription target, ResidentSupervisor? supervisor)
    {
        ArgumentNullException.ThrowIfNull(target);
        var count = VectorCount(target).ToString(CultureInfo.InvariantCulture);
        var bits = PriorityBits(target).ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder()
            .Append("// ChipSharp runtime for ARMv7-M chips: the facts of target '").Append(target.Name)
            .Append("' the base's C uses, written by the armv7m runtime from its target files.\n\n")
            .Append("#ifndef ARMV7M_CONFIG_H\n#define ARMV7M_CONFIG_H\n\n")
            .Append("// the chip's interrupts, IRQ 0 to ").Append(VectorCount(target) - 1).Append(" (its \"").Append(VectorsSetting)
            .Append("\")\n#define CHIPSHARP_ARMV7M_VECTORS ").Append(count).Append("u\n\n")
            .Append("// the bits of priority its NVIC implements (its \"").Append(PriorityBitsSetting).Append("\")\n")
            .Append("#define CHIPSHARP_ARMV7M_PRIORITY_BITS ").Append(bits).Append("u\n");
        if (target.Setting("interrupts.timer.irq") is { } timer)
        {
            text.Append("\n// the entry of the program's [Interrupt(Event.Timer)] method (its \"interrupts.timer.irq\")\n")
                .Append("#define CHIPSHARP_ARMV7M_TIMER_EVENT chipsharp_isr_irq").Append(timer).Append('\n');
        }

        if (target.Setting("cpu") == ReorderingCpu)
        {
            text.Append("\n// a ").Append(ReorderingCpu).Append(" (its \"cpu\") may reorder an access to memory and one to a register\n")
                .Append("#define CHIPSHARP_ARMV7M_REORDERS_MEMORY 1\n");
        }

        if (target.Setting(ThreadBuild.EventPrioritySetting) is { } level)
        {
            if (!int.TryParse(level, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number >= 1 << PriorityBits(target))
            {
                throw new ChipSharpException($"Target '{target.Name}': '{ThreadBuild.EventPrioritySetting}' is \"{level}\"; its NVIC " +
                    $"has the levels 0 to {(1 << PriorityBits(target)) - 1}.");
            }

            text.Append("\n// the priority level of the runtime's interrupts, above what runs at the lowest (its \"")
                .Append(ThreadBuild.EventPrioritySetting).Append("\": OpenThread's\n// loop, in a program that uses ThreadNetwork)\n")
                .Append("#define CHIPSHARP_ARMV7M_EVENT_LEVEL ").Append(number.ToString(CultureInfo.InvariantCulture)).Append("u\n");
        }

        if (supervisor is not null)
        {
            var priority = supervisor.SvcallPriority;
            if (priority < 0 || priority >= 1 << PriorityBits(target))
            {
                throw new ArgumentOutOfRangeException(nameof(supervisor), priority, $"SVCall's priority level is 0 to " +
                    $"{(1 << PriorityBits(target)) - 1} on target '{target.Name}'.");
            }

            text.Append("\n// under ").Append(supervisor.Name).Append(", resident below the program: it forwards the program's\n")
                .Append("// interrupts to the program's table (VTOR stays at its own, the reset's 0) and answers the SVCs at its\n")
                .Append("// priority level\n#define CHIPSHARP_ARMV7M_VECTORS_FORWARDED 1\n#define CHIPSHARP_ARMV7M_SVCALL_PRIORITY ")
                .Append(priority.ToString(CultureInfo.InvariantCulture)).Append("u\n");
        }

        return text.Append("\n#endif\n").ToString();
    }

    /// <summary>
    /// The C of the vector table for <paramref name="count"/> interrupts (section .vectors, which the linker script puts
    /// first in the code region): the initial stack pointer, the reset handler, the core's exceptions (NMI, HardFault,
    /// MemManage, BusFault, UsageFault, SVCall, DebugMonitor, PendSV, SysTick: ARMv7-M ARM B1.5.2), then
    /// <c>chipsharp_isr_irq0</c> to <c>chipsharp_isr_irq&lt;count - 1&gt;</c>. Each handler is weak: a chip runtime, or a
    /// program's [Interrupt] method, defines it; every one nobody defines sleeps forever with nothing masked, so that a
    /// debugger (or the simulator) finds the core stopped in that exception (in a program with PWM or DAC outputs, whose
    /// build has chipsharp_outputs_off.h, after it masked interrupts and turned the outputs off).
    /// </summary>
    public static string Vectors(string target, int count)
    {
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var number = count.ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder()
            .Append("// ChipSharp runtime for ARMv7-M chips: the vector table of target '").Append(target).Append("', the core's 16 ")
            .Append("entries and ").Append(number).Append(" interrupts (its \"").Append(VectorsSetting)
            .Append("\"), written by the armv7m runtime.\n")
            .Append("""
                //
                // The table lives in the section .vectors, which the linker script puts at the start of the code region,
                // aligned as VTOR needs (link.vectorAlign); the start-up points VTOR at it. A chip runtime handles an
                // interrupt by defining its handler, e.g. chipsharp_isr_irq30, and so does a program's [Interrupt] method
                // whose event is a vector of the chip's. Every handler nobody defines sleeps forever: a debugger (or the
                // simulator) finds the core stopped in that exception.

                void chipsharp_reset(void);

                // The top of the stack: the end of RAM, from the linker script.
                extern unsigned int __chipsharp_stack_top[];

                #if __has_include("chipsharp_outputs_off.h")
                // A program that drives PWM or DAC outputs (only its build has chipsharp_outputs_off.h): a fault, or an
                // interrupt nobody handles, stops it for good, so its outputs go off first (the chip runtime's: PWM low,
                // DAC at 0 V and off)
                #define CHIPSHARP_OUTPUTS_OFF 1
                void chipsharp_outputs_off(void);
                #endif

                void chipsharp_unhandled_exception(void)
                {
                #if defined(CHIPSHARP_OUTPUTS_OFF)
                    __asm__ volatile("cpsid i" ::: "memory");
                    chipsharp_outputs_off();
                #endif
                    for (;;)
                    {
                        __asm__ volatile("wfi");
                    }
                }

                #define CHIPSHARP_HANDLER(name) void name(void) __attribute__((weak, alias("chipsharp_unhandled_exception")))

                CHIPSHARP_HANDLER(chipsharp_isr_nmi);
                CHIPSHARP_HANDLER(chipsharp_isr_hardfault);
                CHIPSHARP_HANDLER(chipsharp_isr_memmanage);
                CHIPSHARP_HANDLER(chipsharp_isr_busfault);
                CHIPSHARP_HANDLER(chipsharp_isr_usagefault);
                CHIPSHARP_HANDLER(chipsharp_isr_svcall);
                CHIPSHARP_HANDLER(chipsharp_isr_debugmonitor);
                CHIPSHARP_HANDLER(chipsharp_isr_pendsv);
                CHIPSHARP_HANDLER(chipsharp_isr_systick);

                """);
        for (var irq = 0; irq < count; irq++)
        {
            text.Append("CHIPSHARP_HANDLER(").Append(Handler(irq)).Append(");\n");
        }

        text.Append("\ntypedef void (*chipsharp_vector)(void);\n\n")
            .Append("__attribute__((section(\".vectors\"), used)) const chipsharp_vector chipsharp_vectors[")
            .Append(16 + count).Append("] = {\n")
            .Append("""
                    (chipsharp_vector)__chipsharp_stack_top, // 0: the initial stack pointer
                    chipsharp_reset,                         // 1: reset
                    chipsharp_isr_nmi,                       // 2
                    chipsharp_isr_hardfault,                 // 3
                    chipsharp_isr_memmanage,                 // 4
                    chipsharp_isr_busfault,                  // 5
                    chipsharp_isr_usagefault,                // 6
                    0, 0, 0, 0,                              // 7-10: reserved
                    chipsharp_isr_svcall,                    // 11
                    chipsharp_isr_debugmonitor,              // 12
                    0,                                       // 13: reserved
                    chipsharp_isr_pendsv,                    // 14
                    chipsharp_isr_systick,                   // 15

                """);
        for (var irq = 0; irq < count; irq++)
        {
            text.Append("    ").Append(Handler(irq)).Append(", // ").Append(16 + irq).Append('\n');
        }

        return text.Append("};\n").ToString().ReplaceLineEndings("\n");
    }

    /// <summary>The handler of interrupt <paramref name="irq"/>: the name the code generator exports an [Interrupt] method's entry by.</summary>
    public static string Handler(int irq) => "chipsharp_isr_irq" + irq.ToString(CultureInfo.InvariantCulture);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="HelpersFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(ArmV7MRuntime), fileName));

    private static int Number(TargetDescription target, string setting, int least, int most, string what)
    {
        var text = target.Setting(setting) ?? throw new ChipSharpException(
            $"Target '{target.Name}': '{setting}' is missing: {what}.");
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= least
            && number <= most
            ? number
            : throw new ChipSharpException($"Target '{target.Name}': '{setting}' is \"{text}\"; it is {what}, from " +
                $"{least} to {most}.");
    }
}

/// <summary>
/// A supervisor resident below an ARMv7-M program, which forwards its interrupts and answers its SVCs: Nordic's MBR and
/// SoftDevice under a program the nRF52840 links for them (<see cref="ArmV7MRuntime.ConfigHeader(TargetDescription,
/// ResidentSupervisor?)"/>).
/// </summary>
/// <param name="Name">What armv7m_config.h's comment calls it, e.g. "Nordic's SoftDevice S140 6.1.1".</param>
/// <param name="SvcallPriority">SVCall's priority level under it (the SoftDevice's 4), 0 to 2^nvicPriorityBits - 1.</param>
public sealed record ResidentSupervisor(string Name, int SvcallPriority);

using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.EspIdf;

/// <summary>
/// The runtime "espidf-xtensa": an ESP-IDF build's (<see cref="EspIdfBuild"/>) on the Xtensa chips with register windows
/// (the ESP32-S3 in Wi-Fi wave 1, the ESP32 in wave 2): what the freestanding esp32s3 runtime gives a program, on
/// ESP-IDF, which owns the chip (the handoff of 2026-12-20, section 4 B; the Wi-Fi study, section 2).
/// <list type="bullet">
/// <item><see cref="Startup"/>: the portable files esp-clang compiles with the program (the Wi-Fi prototype's probe's
/// objects): the hardware contract's header, the console's text, C#'s throw, fmod and the Math methods, floats as text,
/// strings, the heap and its collector (for a target with a heap), the failures' messages (the Espressif layer's
/// espressif_failures.c, which also has the stack overflow's, the heap's, chipsharp_hardware_failure and
/// chipsharp_fatal).</item>
/// <item><see cref="Glue"/>, built by ESP-IDF's GCC in the generated component: <see cref="TargetHeaderFileName"/>, written
/// for the target (the program's task's core, priority and stack, the heap, the events' entries: <see cref="TargetHeader"/>);
/// <see cref="GlueFileName"/> (the program's task, the stack checks' limit and overflow, the heap's memory and stack
/// scan, the console both ways on UART0, delays and the clock on esp_timer, the timer event on core 1's CCOMPARE0, the
/// pin event, pins, registers, Interrupts.Off, the stops: <see cref="EspIdfBuild.GlueSymbols"/> and the rest of
/// <see cref="HardwareContract.For"/>(target) but the features' sections); and, for a program that uses Wi-Fi,
/// <see cref="WifiFileName"/> (the contract's Wi-Fi section on esp_wifi, QEMU's OpenCores MAC or no network).</item>
/// <item><see cref="Sdkconfig"/>: the runtime's lines (<see cref="RuntimeSdkconfigFileName"/>: FreeRTOS at 1 kHz, the
/// watchdogs off core 1, floats in handlers, stdout's "\n" as it is), the chip's own (<see cref="ChipSdkconfigFileName"/>:
/// the ESP32's FreeRTOS tick on core timer 1), then Wi-Fi's (<see cref="WifiSdkconfigFileName"/>)
/// for a program that uses it, and the network "openeth"'s (<see cref="OpenethFileName"/>).</item>
/// </list>
/// The program's own handlers of the target's events are its objects' (chipsharp_isr_irq&lt;n&gt;, with n the target's
/// "interrupts" table's "irq"); the glue calls them from the interrupts it allocates on the program's core.
/// </summary>
public sealed class EspIdfXtensaRuntime : IEspIdfRuntime
{
    /// <summary>The glue's C file: the program's task and the contract's chip half.</summary>
    public const string GlueFileName = "espidf_xtensa.c";

    /// <summary>The glue's header written for the target (<see cref="TargetHeader"/>), which <see cref="GlueFileName"/> includes.</summary>
    public const string TargetHeaderFileName = "espidf_xtensa_target.h";

    /// <summary>The Wi-Fi contract's C file.</summary>
    public const string WifiFileName = "espidf_wifi.c";

    /// <summary>The sdkconfig lines every ESP-IDF build of this runtime has.</summary>
    public const string RuntimeSdkconfigFileName = "sdkconfig.runtime";

    /// <summary>The sdkconfig lines of a program that uses Wi-Fi (on any network).</summary>
    public const string WifiSdkconfigFileName = "sdkconfig.wifi";

    /// <summary>The sdkconfig lines of the network "openeth".</summary>
    public const string OpenethFileName = "sdkconfig.openeth";

    /// <summary>
    /// The sdkconfig lines of one chip alone, after <see cref="RuntimeSdkconfigFileName"/>'s: "sdkconfig." and the chip
    /// file's <c>"espIdf.target"</c>, when the runtime has such a file (the ESP32's, sdkconfig.esp32: FreeRTOS's tick on
    /// core timer 1, so that core 1's timer 0 is the timer event's as on the S3); none for the S3.
    /// </summary>
    public static string ChipSdkconfigFileName(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return "sdkconfig." + (target.Setting("espIdf.target") ?? "");
    }

    /// <summary>
    /// The clear functions of the events the glue defines, by event (the target's "interrupts" table names one for each
    /// event it has: esp32s3.json's): the timer's and the pin's run before their handlers; the uart's never does (no UART
    /// is a program's in an ESP-IDF build yet).
    /// </summary>
    public static IReadOnlyDictionary<string, string> ClearFunctions { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["timer"] = "chipsharp_clear_timer_event",
        ["pin"] = "chipsharp_clear_pin_event",
        ["uart"] = "chipsharp_clear_uart_event",
    };

    /// <summary>The portable files every program has (the probe's objects but the heap's).</summary>
    private static readonly string[] Portable =
    [
        "chipsharp_console.c", "chipsharp_exceptions.c", "chipsharp_float_math.c", "chipsharp_float_text.c",
        "chipsharp_math.c", "chipsharp_math_amd.c", "chipsharp_math_musl.c", "chipsharp_string.c", "espressif_failures.c",
    ];

    /// <summary>The heap's portable files, for a target with a heap.</summary>
    private static readonly string[] Heap = ["chipsharp_heap.c", "chipsharp_string_heap.c"];

    public string Name => "espidf-xtensa";

    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            Source(HardwareContract.HeaderFileName), .. Portable.Select(Source), .. target.HasHeap ? Heap.Select(Source) : [],
        ]);
    }

    /// <summary>None: ESP-IDF's interrupt entry and the glue's handlers.</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => new([]);

    /// <summary>None.</summary>
    public RuntimeSources Atomics(TargetDescription target) => new([]);

    public RuntimeSources Glue(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        return new RuntimeSources(
        [
            TargetHeader(target), Source(GlueFileName),
            .. features.Contains(EspIdfBuild.Wifi) ? new[] { Source(WifiFileName) } : [],
        ]);
    }

    public IReadOnlyList<string> Sdkconfig(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        var chip = ChipSdkconfigFileName(target);
        return
        [
            .. Lines(RuntimeSdkconfigFileName),
            .. EmbeddedText.Exists(typeof(EspIdfXtensaRuntime), chip) ? Lines(chip) : [],
            .. features.Contains(EspIdfBuild.Wifi) ? Lines(WifiSdkconfigFileName) : [],
            .. EspIdfBuild.Network(target) == "openeth" ? Lines(OpenethFileName) : [],
        ];
    }

    /// <summary>
    /// <see cref="TargetHeaderFileName"/> for <paramref name="target"/> (an <see cref="EspIdfBuild.On"/> copy): from its
    /// "espIdf" block, the program's task's core (<c>"core"</c>), priority (<c>"priority"</c>) and stack
    /// (<c>"stack"</c>, bytes); the heap's bytes (the target's heap, 0 for a program that makes no object); and the
    /// entries of the timer and pin events' handlers (chipsharp_isr_irq&lt;n&gt; with n the "interrupts" table's
    /// "irq"; a name nothing defines for an event the table does not have).
    /// </summary>
    /// <exception cref="ChipSharpException">The block lacks a value, or the table names a clear function the glue does not define.</exception>
    public static GeneratedFile TargetHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var core = Number(target, "espIdf.core", 0, 1);
        var priority = Number(target, "espIdf.priority", 1, 24);
        var stack = Bytes(target, "espIdf.stack");
        if (stack < 4096 || stack % 16 != 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'espIdf.stack' is {stack} bytes; the program's task's stack " +
                "is at least 4K and a multiple of 16 bytes, e.g. \"16K\".");
        }

        var text = new StringBuilder()
            .Append("// The espidf-xtensa runtime's numbers for ").Append(target.Name)
            .Append(" (written by src/ChipSharp.Runtime.EspIdf/EspIdfXtensaRuntime.cs from its \"espIdf\" block, its heap\n")
            .Append("// and its \"interrupts\" table): espidf_xtensa.c includes it.\n")
            .Append("#ifndef ESPIDF_XTENSA_TARGET_H\n#define ESPIDF_XTENSA_TARGET_H\n\n")
            .Append("#define CHIPSHARP_TASK_CORE ").Append(Invariant(core)).Append('\n')
            .Append("#define CHIPSHARP_TASK_PRIORITY ").Append(Invariant(priority)).Append('\n')
            .Append("#define CHIPSHARP_STACK_BYTES ").Append(Invariant(stack)).Append('\n')
            .Append("#define CHIPSHARP_HEAP_BYTES ").Append(Invariant(target.HeapSize ?? 0)).Append('\n')
            .Append("#define CHIPSHARP_TIMER_EVENT ").Append(EventEntry(target, "timer")).Append('\n')
            .Append("#define CHIPSHARP_PIN_EVENT ").Append(EventEntry(target, "pin")).Append('\n')
            .Append("\n#endif\n");
        return new GeneratedFile(TargetHeaderFileName, text.ToString());
    }

    /// <summary>The entry the code generator writes for the handler of <paramref name="name"/>, or one nothing defines.</summary>
    private static string EventEntry(TargetDescription target, string name)
    {
        var irq = target.Setting($"interrupts.{name}.irq");
        if (irq is null)
        {
            return $"chipsharp_no_{name}_event";
        }

        var clear = target.Setting($"interrupts.{name}.clear");
        if (clear != ClearFunctions[name])
        {
            throw new ChipSharpException($"Target '{target.Name}': the {name} event's clear function is \"{clear}\"; an " +
                $"ESP-IDF build's runtime (espidf_xtensa.c) has {ClearFunctions[name]}.");
        }

        return int.TryParse(irq, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? "chipsharp_isr_irq" + Invariant(number)
            : throw new ChipSharpException($"Target '{target.Name}': 'interrupts.{name}.irq' is \"{irq}\"; it is a number.");
    }

    private static int Number(TargetDescription target, string key, int least, int most)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException($"Target '{target.Name}': '{key}' is missing, which " +
            "an ESP-IDF build's runtime needs (targets/chip/esp32s3.json's block has it).");
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= least && value <= most
            ? value
            : throw new ChipSharpException($"Target '{target.Name}': '{key}' is \"{text}\"; it is a number from {least} to {most}.");
    }

    private static ulong Bytes(TargetDescription target, string key)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException($"Target '{target.Name}': '{key}' is missing, which " +
            "an ESP-IDF build's runtime needs (targets/chip/esp32s3.json's block has it).");
        var t = text.Trim();
        var multiplier = t.Length > 0 ? char.ToUpperInvariant(t[^1]) switch { 'K' => 1UL << 10, 'M' => 1UL << 20, _ => 1UL } : 1UL;
        var digits = multiplier == 1 ? t : t[..^1];
        return ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value * multiplier
            : throw new ChipSharpException($"Target '{target.Name}': '{key}' is \"{text}\"; it is a size, e.g. \"16K\".");
    }

    private static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Invariant(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The lines of one of this runtime's sdkconfig files, without the empty ones.</summary>
    private static IReadOnlyList<string> Lines(string fileName) =>
        [.. EmbeddedText.Read(typeof(EspIdfXtensaRuntime), fileName).ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.Trim().Length > 0)];

    /// <summary>One of this runtime's files by name, e.g. <see cref="GlueFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(EspIdfXtensaRuntime), fileName));
}

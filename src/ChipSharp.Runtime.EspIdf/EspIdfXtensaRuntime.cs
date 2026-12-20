using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.EspIdf;

/// <summary>
/// The runtime "espidf-xtensa": an ESP-IDF build's (<see cref="EspIdfBuild"/>) on the Xtensa chips with register windows
/// (the ESP32-S3 in wave 1, the ESP32 in wave 2). Version 0, the Wi-Fi wave 1 interface: the files of the Wi-Fi
/// prototype's probe as main 9288525 built it (the handoff of 2026-12-20, sections 0 and 3).
/// <list type="bullet">
/// <item><see cref="Startup"/>: the portable files esp-clang compiles with the program (the probe's objects): the hardware
/// contract's header, the console's text, C#'s throw, fmod and the Math methods, floats as text, strings, the heap and its
/// collector (for a target with a heap), the failures' messages (the Espressif layer's espressif_failures.c).</item>
/// <item><see cref="Glue"/>: <see cref="GlueFileName"/> (the program's task, its stack limit, the heap's memory, the stack
/// scan, the console, the failures' stop: <see cref="EspIdfBuild.GlueSymbols"/>) and, for a program that uses Wi-Fi,
/// <see cref="WifiFileName"/> (the contract's Wi-Fi section on esp_wifi, QEMU's OpenCores MAC or no network).</item>
/// <item><see cref="Sdkconfig"/>: Wi-Fi's lines (<see cref="WifiSdkconfigFileName"/>) for a program that uses it, and the
/// network "openeth"'s (<see cref="OpenethFileName"/>).</item>
/// </list>
/// </summary>
public sealed class EspIdfXtensaRuntime : IEspIdfRuntime
{
    /// <summary>The glue's C file: the program's task and the contract's chip half.</summary>
    public const string GlueFileName = "espidf_xtensa.c";

    /// <summary>The Wi-Fi contract's C file.</summary>
    public const string WifiFileName = "espidf_wifi.c";

    /// <summary>The sdkconfig lines of a program that uses Wi-Fi (on any network).</summary>
    public const string WifiSdkconfigFileName = "sdkconfig.wifi";

    /// <summary>The sdkconfig lines of the network "openeth".</summary>
    public const string OpenethFileName = "sdkconfig.openeth";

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
            Source(GlueFileName), .. features.Contains(EspIdfBuild.Wifi) ? new[] { Source(WifiFileName) } : [],
        ]);
    }

    public IReadOnlyList<string> Sdkconfig(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(features);
        return
        [
            .. features.Contains(EspIdfBuild.Wifi) ? Lines(WifiSdkconfigFileName) : [],
            .. EspIdfBuild.Network(target) == "openeth" ? Lines(OpenethFileName) : [],
        ];
    }

    /// <summary>The lines of one of this runtime's sdkconfig files, without the empty ones.</summary>
    private static IReadOnlyList<string> Lines(string fileName) =>
        [.. EmbeddedText.Read(typeof(EspIdfXtensaRuntime), fileName).ReplaceLineEndings("\n").Split('\n')
            .Where(line => line.Trim().Length > 0)];

    /// <summary>One of this runtime's files by name, e.g. <see cref="GlueFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(EspIdfXtensaRuntime), fileName));
}

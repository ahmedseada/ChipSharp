using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.EspIdf;

/// <summary>
/// What a program that uses ThreadNetwork (<see cref="EspIdfBuild.Thread"/>) adds to an ESP-IDF build's runtime
/// (<see cref="EspIdfRiscvRuntime"/>: the ESP32-C6's IEEE 802.15.4 radio); nothing in any other program:
/// <list type="bullet">
/// <item><see cref="Glue"/>: the core every Thread radio shares (<see cref="CoreFileName"/>), its port over OpenThread
/// (<see cref="PortFileName"/>), which ESP-IDF's component openthread is, and what that needs of ESP-IDF
/// (<see cref="FileName"/>);</item>
/// <item><see cref="Sdkconfig"/>: OpenThread's lines (<see cref="SdkconfigFileName"/>), then one file for each choice of
/// <see cref="EspIdfThread"/> (a router's OpenThread or the smaller one of end devices; joining by code; adding boards by code) and one for the
/// radio, shared with Wi-Fi or Bluetooth LE or Thread's alone.</item>
/// </list>
/// </summary>
internal static class EspIdfThreadRuntime
{
    /// <summary>The core of ThreadNetwork that every radio shares (src/ChipSharp.Runtime.Shared), the PC's stand-in too.</summary>
    public const string CoreFileName = "chipsharp_thread.c";

    /// <summary>The core's port over OpenThread's public functions (src/ChipSharp.Runtime.Shared).</summary>
    public const string PortFileName = "chipsharp_thread_openthread.c";

    /// <summary>What the port needs of ESP-IDF: OpenThread started on the chip's radio, its lock, a wait.</summary>
    public const string FileName = "espidf_thread.c";

    /// <summary>The sdkconfig lines of every program that uses Thread; the others' names start with it.</summary>
    public const string SdkconfigFileName = "sdkconfig.thread";

    /// <summary>What <see cref="PortFileName"/> starts with in a program without joining codes, whose OpenThread has no joiner.</summary>
    internal const string WithoutCodes = "#define CHIPSHARP_THREAD_CODES 0 // no JoinWithCode in this program (EspIdfThreadRuntime.cs)\n";

    /// <summary>What <see cref="PortFileName"/> starts with in a program that adds no boards, whose OpenThread has no commissioner.</summary>
    internal const string WithoutAdds = "#define CHIPSHARP_THREAD_ADDS 0 // no AddWithCode in this program (EspIdfThreadRuntime.cs)\n";

    /// <summary>
    /// What <see cref="FileName"/> starts with in a program that uses Wi-Fi too: it tells ESP-IDF's sharing of the radio that
    /// IEEE 802.15.4 is there beside Wi-Fi, as ESP-IDF's two examples of the pair do, and only they. Beside Bluetooth LE
    /// alone the setting is enough: its controller starts the sharing itself.
    /// </summary>
    internal const string WithWifi = "#define CHIPSHARP_THREAD_WIFI 1 // this program uses Wi-Fi too (EspIdfThreadRuntime.cs)\n";

    /// <summary>The files a program of <paramref name="features"/> on <paramref name="target"/> has for Thread; none without it.</summary>
    public static IEnumerable<GeneratedFile> Glue(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        if (!features.Contains(EspIdfBuild.Thread))
        {
            return [];
        }

        var parts = EspIdfThread.Of(target);
        var port = EspIdfRiscvRuntime.Source(PortFileName);
        var without = (parts.Codes ? "" : WithoutCodes) + (parts.Adds ? "" : WithoutAdds);
        var chip = EspIdfRiscvRuntime.Source(FileName);
        return
        [
            EspIdfRiscvRuntime.Source(CoreFileName),
            without.Length == 0 ? port : new GeneratedFile(PortFileName, without + port.Content),
            UsesWifi(features) ? new GeneratedFile(FileName, WithWifi + chip.Content) : chip,
        ];
    }

    /// <summary>The names of the sdkconfig files such a program has, in their order; none without Thread.</summary>
    public static IEnumerable<string> Sdkconfig(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        if (!features.Contains(EspIdfBuild.Thread))
        {
            return [];
        }

        var parts = EspIdfThread.Of(target);
        var shared = UsesWifi(features) || features.Contains(EspIdfBuild.Ble);
        return
        [
            SdkconfigFileName, SdkconfigFileName + (parts.Router ? ".router" : ".end"),
            .. parts.Codes ? new[] { SdkconfigFileName + ".codes" } : [],
            .. parts.Adds ? new[] { SdkconfigFileName + ".adds" } : [],
            SdkconfigFileName + (shared ? ".shared" : ".alone"),
        ];
    }

    /// <summary>Whether the program may have Wi-Fi on: Net alone never starts it, but only runs over it.</summary>
    internal static bool UsesWifi(IReadOnlyList<EspIdfFeature> features) =>
        features.Any(feature => feature.UsesWifiRadio) || features.Contains(EspIdfBuild.Net);
}

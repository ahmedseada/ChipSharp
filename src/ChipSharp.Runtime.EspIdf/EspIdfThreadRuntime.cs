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
/// <see cref="EspIdfThread"/> (a router's OpenThread or the smaller one of end devices; the joining codes) and one for the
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

    /// <summary>The files a program of <paramref name="features"/> on <paramref name="target"/> has for Thread; none without it.</summary>
    public static IEnumerable<GeneratedFile> Glue(TargetDescription target, IReadOnlyList<EspIdfFeature> features)
    {
        if (!features.Contains(EspIdfBuild.Thread))
        {
            return [];
        }

        var port = EspIdfRiscvRuntime.Source(PortFileName);
        return
        [
            EspIdfRiscvRuntime.Source(CoreFileName),
            EspIdfThread.Of(target).Codes ? port : new GeneratedFile(PortFileName, WithoutCodes + port.Content),
            EspIdfRiscvRuntime.Source(FileName),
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
        var shared = features.Any(feature => feature.UsesWifiRadio) || features.Contains(EspIdfBuild.Net)
            || features.Contains(EspIdfBuild.Ble);
        return
        [
            SdkconfigFileName, SdkconfigFileName + (parts.Router ? ".router" : ".end"),
            .. parts.Codes ? new[] { SdkconfigFileName + ".codes" } : [],
            SdkconfigFileName + (shared ? ".shared" : ".alone"),
        ];
    }
}

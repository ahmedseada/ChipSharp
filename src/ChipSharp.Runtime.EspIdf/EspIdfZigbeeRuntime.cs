using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.EspIdf;

/// <summary>
/// What a program that uses Zigbee (<see cref="EspIdfBuild.Zigbee"/>) adds to an ESP-IDF build's runtime
/// (<see cref="EspIdfRiscvRuntime"/>: the ESP32-C6's IEEE 802.15.4 radio); nothing in any other program:
/// <list type="bullet">
/// <item><see cref="Glue"/>: the core every Zigbee radio shares (<see cref="CoreFileName"/>) and its port over Espressif's
/// Zigbee stack (<see cref="FileName"/>), which the project links beside ESP-IDF's components
/// (src/ChipSharp.Toolchain.EspIdf/EspIdfProject.cs, by <see cref="EspIdfZigbee"/> the router's or the smaller one);</item>
/// <item><see cref="Sdkconfig"/>: what the stack needs of ESP-IDF (<see cref="SdkconfigFileName"/>), and one file for the
/// radio, shared with Wi-Fi or Bluetooth LE or Zigbee's alone.</item>
/// </list>
/// </summary>
internal static class EspIdfZigbeeRuntime
{
    /// <summary>The core of Zigbee that every radio shares (src/ChipSharp.Runtime.Shared), the PC's stand-in too.</summary>
    public const string CoreFileName = "chipsharp_zigbee.c";

    /// <summary>The core's port over Espressif's Zigbee stack.</summary>
    public const string FileName = "espidf_zigbee.c";

    /// <summary>The sdkconfig lines of every program that uses Zigbee; the others' names start with it.</summary>
    public const string SdkconfigFileName = "sdkconfig.zigbee";

    /// <summary>
    /// What <see cref="FileName"/> starts with in a program that uses Wi-Fi too: it tells ESP-IDF's sharing of the radio that
    /// IEEE 802.15.4 is there beside Wi-Fi (as <see cref="EspIdfThreadRuntime.WithWifi"/>).
    /// </summary>
    internal const string WithWifi = "#define CHIPSHARP_ZIGBEE_WIFI 1 // this program uses Wi-Fi too (EspIdfZigbeeRuntime.cs)\n";

    /// <summary>The files a program of <paramref name="features"/> has for Zigbee; none without it.</summary>
    public static IEnumerable<GeneratedFile> Glue(IReadOnlyList<EspIdfFeature> features)
    {
        if (!features.Contains(EspIdfBuild.Zigbee))
        {
            return [];
        }

        var port = EspIdfRiscvRuntime.Source(FileName);
        return
        [
            EspIdfRiscvRuntime.Source(CoreFileName),
            EspIdfThreadRuntime.UsesWifi(features) ? new GeneratedFile(FileName, WithWifi + port.Content) : port,
        ];
    }

    /// <summary>The names of the sdkconfig files such a program has, in their order; none without Zigbee.</summary>
    public static IEnumerable<string> Sdkconfig(IReadOnlyList<EspIdfFeature> features) =>
        !features.Contains(EspIdfBuild.Zigbee) ? []
        :
        [
            SdkconfigFileName,
            SdkconfigFileName + (EspIdfThreadRuntime.UsesWifi(features) || features.Contains(EspIdfBuild.Ble) ? ".shared" : ".alone"),
        ];
}

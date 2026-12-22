namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of the Wi-Fi access point (see <see cref="AccessPointRules"/>), in C# words: the heading
/// says what the program needs and why the target does not give it, the hint where it runs and what comes.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// Where the access point runs and where docs/hardware/wifi-access-point.md says it comes (the networking handoff of
    /// 2026-12-22, sections 7.1 and 9: a stand-in on the PC, then ESP-IDF on the ESP32-S3 and the ESP32).
    /// </summary>
    private const string AccessPointPlan = "The PC has a stand-in of it now (-t host), which checks the arguments, with " +
        "the program's servers on the PC itself; the ESP32-S3 and ESP32 boards come next (-t esp32s3-devkitc, " +
        "-t esp32-devkitc), through ESP-IDF, beside Wifi's station (docs/hardware/wifi-access-point.md).";

    /// <summary>A call of ChipSharp.Hardware.WifiAccessPoint on a target with no radio: "the target 'uno' has none".</summary>
    public static Unsupported NoAccessPoint(string target) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target '{target}' has none",
        AccessPointPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.WifiAccessPoint on a target whose radio ChipSharp does not drive yet (the target
    /// file's <c>"wifi": { "radio": ... }</c>, where Wifi does not run either): the ESP32-C3's, C5's and C6's, the Pico W's.
    /// </summary>
    public static Unsupported AccessPointRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target '{target}' has a radio ({radio}), which " +
        "ChipSharp does not drive yet",
        AccessPointPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.WifiAccessPoint on a target where Wifi runs (the ESP32-S3 and ESP32 boards) as a
    /// station, but not yet as an access point: no capability "wifiAccessPoint".
    /// </summary>
    public static Unsupported AccessPointNotYet(string target) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint needs the radio as an access point, and ChipSharp has Wifi on the target " +
        $"'{target}' as a station only, not yet as an access point",
        AccessPointPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.WifiAccessPoint in a build of the PC's target for Linux (host.json's "linux" part,
    /// runtime linux-x64), whose runtime has no stand-in of it yet.
    /// </summary>
    public static Unsupported AccessPointOnLinux(string target) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint runs on the PC under Windows so far, and this build of the target '{target}' " +
        "is a Linux program",
        "Build the program on Windows, where -t host has a stand-in of it; the stand-in in a Linux build comes later " +
        "(docs/hardware/wifi-access-point.md).");

    /// <summary>
    /// WifiAccessPoint.Start or Stop in what an interrupt handler runs: they wait for the radio (Interrupts.Waits). One
    /// problem a place.
    /// </summary>
    public static readonly Unsupported AccessPointInHandler = Rule(
        "an interrupt handler cannot wait for the Wi-Fi access point (WifiAccessPoint.Start, WifiAccessPoint.Stop)",
        "Start waits for the radio to come up as an access point and Stop until it is down, and the radio's events " +
        "cannot come while a handler runs: set a static volatile field in the handler and call them in Main. " +
        "WifiAccessPoint.IsStarted, Address and Stations do not wait, and a handler may read them.");
}

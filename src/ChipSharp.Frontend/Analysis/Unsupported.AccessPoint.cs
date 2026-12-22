namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of the Wi-Fi access point (see <see cref="AccessPointRules"/>), in C# words: the heading
/// says what the program needs and why the target does not give it, the hint where it runs.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// Where the access point runs, as docs/hardware/wifi-access-point.md says it: the ESP32-S3 and ESP32 boards, through
    /// ESP-IDF, and the PC's stand-in.
    /// </summary>
    private const string AccessPointPlan = "The access point runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, " +
        "-t esp32s3-n16r8, -t esp32-devkitc, -t esp32-cam), where a program that uses WifiAccessPoint is built with " +
        "ESP-IDF, beside Wifi's station. The PC (-t host) has a stand-in of it, which checks the arguments, with the " +
        "program's servers on the PC itself (docs/hardware/wifi-access-point.md).";

    /// <summary>What is planned for the radios ChipSharp does not drive yet, as <see cref="NetRadioNotSupported"/> says it.</summary>
    private const string AccessPointRadios = "Planned: the Pico W's CYW43439, after the ESP32 chips. ";

    /// <summary>A call of ChipSharp.Hardware.WifiAccessPoint on a target with no radio: "the target 'uno' has none".</summary>
    public static Unsupported NoAccessPoint(string target) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target '{target}' has none",
        AccessPointPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.WifiAccessPoint on a target whose radio ChipSharp does not drive yet (the target
    /// file's <c>"wifi": { "radio": ... }</c>, where Wifi does not run either): the Pico W's (the ESP32-C3's, C5's and C6's
    /// run Wifi since Wi-Fi wave 2's D2: <see cref="AccessPointNotYet"/>).
    /// </summary>
    public static Unsupported AccessPointRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target '{target}' has a radio ({radio}), which " +
        "ChipSharp does not drive yet",
        AccessPointRadios + AccessPointPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.WifiAccessPoint on a target whose radio ChipSharp does not drive, with no plan to (the
    /// target file's <c>"wifi": { "radio": ..., "planned": false }</c>): the ESP8266's. No "yet", as nothing is decided,
    /// and no modem in the hint: ChipSharp.Components.EspAt joins a network, it does not make one.
    /// </summary>
    public static Unsupported AccessPointRadioNotPlanned(string target, string radio) => Rule(
        $"ChipSharp.Hardware.WifiAccessPoint needs Wi-Fi, and the target '{target}' has a radio ({radio}), which " +
        "ChipSharp does not drive",
        AccessPointPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.WifiAccessPoint on a target where Wifi runs as a station, but not as an access point:
    /// no capability "wifiAccessPoint", and no ESP-IDF build that has it: the ESP32-C3, C6 and C5 boards, whose ESP-IDF
    /// build has the station since Wi-Fi wave 2's D2 (the PC and the ESP32-S3 and ESP32 boards have both).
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

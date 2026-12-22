namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of ESP-NOW (see <see cref="EspNowRules"/>), in C# words: the heading says what the
/// program needs and why the target does not give it, the hint where it runs.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// Where ESP-NOW runs, as docs/hardware/esp-now.md says it: the ESP32-S3 and ESP32 boards, through ESP-IDF, and the PC's
    /// stand-in.
    /// </summary>
    private const string EspNowPlan = "ESP-NOW runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32s3-n16r8, " +
        "-t esp32-devkitc, -t esp32-cam), where a program that uses EspNow is built with ESP-IDF. The PC (-t host) has a " +
        "stand-in of it, whose peers a script plays (docs/hardware/esp-now.md).";

    /// <summary>
    /// A call of ChipSharp.Hardware.EspNow on a target without an ESP32's radio: no radio, or another maker's (the Pico
    /// W's CYW43439), which does not speak ESP-NOW, Espressif's own protocol; or the ESP8266's, which ChipSharp does not
    /// drive at all.
    /// </summary>
    public static Unsupported NoEspNow(string target) => Rule(
        $"ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target '{target}' has none",
        "ESP-NOW is Espressif's own protocol, for its own chips' radios, and an ESP-AT modem does not offer it. " +
        EspNowPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.EspNow on an ESP32 whose radio ChipSharp does not drive yet (the target file's
    /// <c>"wifi": { "radio": ... }</c>, where Wifi does not run either): none of the shipped chips since Wi-Fi wave 2's D2
    /// gave the ESP32-C3, C5 and C6 Wifi (<see cref="EspNowNotYet"/> is theirs).
    /// </summary>
    public static Unsupported EspNowRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.EspNow needs an ESP32's Wi-Fi radio, and the target '{target}' has one ({radio}), which " +
        "ChipSharp does not drive yet",
        "Planned, through ESP-IDF as on the ESP32 chips that have it. " + EspNowPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.EspNow on a target where Wifi runs but ESP-NOW does not: no capability "espNow", and no
    /// ESP-IDF build that has it: the ESP32-C3, C6 and C5 boards, whose ESP-IDF build has the station since Wi-Fi wave 2's
    /// D2 (the PC and the ESP32-S3 and ESP32 boards have both).
    /// </summary>
    public static Unsupported EspNowNotYet(string target) => Rule(
        $"ChipSharp.Hardware.EspNow needs the radio for ESP-NOW, and ChipSharp has Wifi on the target '{target}' but not " +
        "ESP-NOW yet",
        EspNowPlan);

    /// <summary>
    /// A call of ChipSharp.Hardware.EspNow in a build of the PC's target for Linux (host.json's "linux" part, runtime
    /// linux-x64), whose runtime has no stand-in of it yet.
    /// </summary>
    public static Unsupported EspNowOnLinux(string target) => Rule(
        $"ChipSharp.Hardware.EspNow runs on the PC under Windows so far, and this build of the target '{target}' is a " +
        "Linux program",
        "Build the program on Windows, where -t host has a stand-in of it; the stand-in in a Linux build comes later " +
        "(docs/hardware/esp-now.md).");

    /// <summary>
    /// EspNow.Start, Stop or Send in what an interrupt handler runs: they wait for the radio, Send for the peer's
    /// acknowledgement (Interrupts.Waits). One problem a place.
    /// </summary>
    public static readonly Unsupported EspNowInHandler = Rule(
        "an interrupt handler cannot wait for ESP-NOW (EspNow.Start, EspNow.Stop, EspNow.Send)",
        "Start and Stop wait for the radio, and Send for the peer's acknowledgement, up to its timeout, and the radio's " +
        "events cannot come while a handler runs: set a static volatile field in the handler and call them in Main. " +
        "EspNow.Receive, Available and Address do not wait, and a handler may call them.");
}

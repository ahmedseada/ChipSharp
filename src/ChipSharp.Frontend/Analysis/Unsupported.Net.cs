namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of the network's sockets (see <see cref="NetRules"/>), in C# words: the heading says what
/// the program needs and why the target does not give it, the hint where Net runs and what comes.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// The ESP-AT modem, which any board with a serial port gets Net's members through next (the networking handoff of
    /// 2026-12-22, section 4.3).
    /// </summary>
    private const string NetModem = "An ESP-AT modem on a serial port gets Net's members next, on any board: " +
        "ChipSharp.Components.EspAt (and EspAtNet, an INetwork) (docs/hardware/net.md).";

    /// <summary>A call of ChipSharp.Hardware.Net on a target with no radio: "the target 'uno' has none".</summary>
    public static Unsupported NoNet(string target) => Rule(
        $"ChipSharp.Hardware.Net needs a network, and the target '{target}' has none",
        "Build the program for a target that has one: the PC (-t host), whose Net is the PC's own sockets, or an " +
        "ESP32-S3 or ESP32 board (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses Net is built with " +
        $"ESP-IDF. {NetModem}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Net on a target whose radio ChipSharp does not drive yet (the target file's
    /// <c>"wifi": { "radio": ... }</c>, where Wifi does not run either): the ESP32-C3's, C5's and C6's, the Pico W's. It
    /// says what is planned (as <see cref="WifiRadioNotSupported"/> does), where Net runs now, and the modem.
    /// </summary>
    public static Unsupported NetRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.Net needs a network, and the target '{target}' has a radio ({radio}), which ChipSharp does " +
        "not drive yet",
        "Planned, through ESP-IDF as on the ESP32-S3 and the ESP32: the ESP32-C3's, C6's and C5's radios after them; the " +
        "Pico W's CYW43439 later. Net runs now on the PC (-t host, the PC's own sockets) and on the ESP32-S3 and ESP32 " +
        $"boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses Net is built with ESP-IDF. {NetModem}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Net on a target whose radio ChipSharp does not drive, with no plan to: the ESP8266's
    /// (as <see cref="WifiRadioNotPlanned"/>). A modem needs firmware that keeps what it receives until it is asked for
    /// (docs/components/radio-parts.md, "Which firmware").
    /// </summary>
    public static Unsupported NetRadioNotPlanned(string target, string radio) => Rule(
        $"ChipSharp.Hardware.Net needs a network, and the target '{target}' has a radio ({radio}), which ChipSharp does " +
        "not drive",
        "Net runs on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, -t esp32-devkitc), where a program that uses it is " +
        "built with ESP-IDF, and on the PC (-t host, the PC's own sockets). On this board, an ESP-01S or another ESP-AT " +
        "modem on the serial port, with AT firmware 1.7 or later, has Net's members: ChipSharp.Components.EspAtNet (an " +
        $"INetwork). {ModemOnConsolePort}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Net on a target where Wifi runs but Net does not: no capability "net", and no ESP-IDF
    /// build that has it. None so far: the PC and the ESP32-S3 and ESP32 boards have both.
    /// </summary>
    public static Unsupported NetNotYet(string target) => Rule(
        $"ChipSharp.Hardware.Net needs the network's sockets, and ChipSharp has Wifi on the target '{target}' but not " +
        "Net yet",
        "Net runs on the PC (-t host, the PC's own sockets) and on the ESP32-S3 and ESP32 boards (-t esp32s3-devkitc, " +
        "-t esp32-devkitc) so far (docs/hardware/net.md).");

    /// <summary>
    /// A call of ChipSharp.Hardware.Net in a build of the PC's target for Linux (host.json's "linux" part, runtime
    /// linux-x64), whose runtime has no sockets yet.
    /// </summary>
    public static Unsupported NetOnLinux(string target) => Rule(
        $"ChipSharp.Hardware.Net runs on the PC under Windows so far, and this build of the target '{target}' is a " +
        "Linux program",
        "Build the program on Windows, where -t host's Net is Windows' own sockets; Net in a Linux build, over the " +
        "kernel's own sockets, comes later (docs/hardware/net.md).");

    /// <summary>
    /// A call of a member of Net in what an interrupt handler runs: every one waits for the network's stack or reads its
    /// state under the stack's lock (Interrupts.Waits). One problem a place, whichever of its functions the member runs.
    /// </summary>
    public static readonly Unsupported NetInHandler = Rule(
        "an interrupt handler cannot use the network (ChipSharp.Hardware.Net)",
        "Every member of Net waits for the network's stack or reads its state under the stack's lock, which a handler " +
        "cannot do: set a static volatile field in the handler and call Net in Main.");
}

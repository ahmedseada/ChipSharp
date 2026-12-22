namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of the network's sockets (see <see cref="NetRules"/>), in C# words: the heading says what
/// the program needs and why the target does not give it, the hint where Net runs and what comes.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// Where docs/hardware/net.md says Net is coming (the networking handoff of 2026-12-22, section 9: the PC's sockets
    /// first, then ESP-IDF's lwIP on the ESP32-S3 and the ESP32, and ESP-AT modems).
    /// </summary>
    private const string NetPlan = "ChipSharp's Net is its API and these checks today: the PC's own sockets come next " +
        "(-t host), then the ESP32-S3 and ESP32 boards through ESP-IDF's lwIP, in the same ESP-IDF build as Wifi " +
        "(-t esp32s3-devkitc, -t esp32-devkitc), and an ESP-AT modem on any board's serial port, whose " +
        "ChipSharp.Components.EspAt gets Net's members (EspAtNet, an INetwork) (docs/hardware/net.md).";

    /// <summary>A call of ChipSharp.Hardware.Net on a target with no radio: "the target 'uno' has none".</summary>
    public static Unsupported NoNet(string target) => Rule(
        $"ChipSharp.Hardware.Net needs a network, and the target '{target}' has none",
        $"No target runs it yet. {NetPlan}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Net on a target whose radio ChipSharp does not drive yet (the target file's
    /// <c>"wifi": { "radio": ... }</c>, where Wifi does not run either): the ESP32-C3's, C5's and C6's, the Pico W's.
    /// </summary>
    public static Unsupported NetRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.Net needs a network, and the target '{target}' has a radio ({radio}), which ChipSharp does " +
        "not drive yet",
        $"No target runs it yet. {NetPlan}");

    /// <summary>
    /// A call of ChipSharp.Hardware.Net on a target where Wifi runs (the PC, the ESP32-S3 and ESP32 boards) but Net does
    /// not yet: no capability "net", and no ESP-IDF feature for it.
    /// </summary>
    public static Unsupported NetNotYet(string target) => Rule(
        $"ChipSharp.Hardware.Net needs the network's sockets, and ChipSharp has Wifi on the target '{target}' but not " +
        "Net yet",
        NetPlan);

    /// <summary>
    /// A call of a member of Net in what an interrupt handler runs: every one waits for the network's stack or reads its
    /// state under the stack's lock (Interrupts.Waits). One problem a place, whichever of its functions the member runs.
    /// </summary>
    public static readonly Unsupported NetInHandler = Rule(
        "an interrupt handler cannot use the network (ChipSharp.Hardware.Net)",
        "Every member of Net waits for the network's stack or reads its state under the stack's lock, which a handler " +
        "cannot do: set a static volatile field in the handler and call Net in Main.");
}

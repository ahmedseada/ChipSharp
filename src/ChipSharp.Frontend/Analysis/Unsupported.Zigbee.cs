namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of Zigbee (see <see cref="ZigbeeRules"/>), in C# words: the heading says what the program needs
/// and why the target does not give it, the hint where it runs.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.Zigbee on a target whose file does not say <c>"zigbee": true</c>: it has no IEEE 802.15.4
    /// radio, or one ChipSharp does not drive.
    /// </summary>
    public static Unsupported NoZigbee(string target) => Rule(
        $"ChipSharp.Hardware.Zigbee needs an IEEE 802.15.4 radio that ChipSharp drives, and the target '{target}' has none",
        "Zigbee runs on the ESP32-C6 (-t esp32c6-supermini), and on the PC (-t host) as a stand-in whose network a script " +
        "plays (docs/hardware/zigbee.md).");

    /// <summary>
    /// A call of ChipSharp.Hardware.Zigbee in a program that uses ChipSharp.Hardware.ThreadNetwork too, on a chip.
    /// </summary>
    public static Unsupported ZigbeeBesideThread(string target) => Rule(
        $"ChipSharp.Hardware.Zigbee and ThreadNetwork need the same radio, and '{target}' has one, which is in one network",
        "Use one of the two in a program. A home whose devices speak both has a board for each.");

    /// <summary>
    /// A call of ChipSharp.Hardware.Zigbee in a build for the interpreter, which keeps the hardware functions it had (the
    /// contract's Zigbee entries say <c>Interpreter = false</c>).
    /// </summary>
    public static Unsupported ZigbeeInterpreted(string target) => Rule(
        $"ChipSharp.Hardware.Zigbee is the native code's only, and this build of the target '{target}' is for the interpreter",
        "Build the program to native code (--engine native): the interpreter keeps the hardware functions it had, and Zigbee " +
        "came after them.");

    /// <summary>
    /// A call of a member of Zigbee in what an interrupt handler runs: every one waits for Zigbee's software or takes its lock
    /// (Interrupts.Waits). One problem a place, whichever of its functions the member runs.
    /// </summary>
    public static readonly Unsupported ZigbeeInHandler = Rule(
        "an interrupt handler cannot use the Zigbee network (ChipSharp.Hardware.Zigbee)",
        "Every member of Zigbee waits for Zigbee's software, which runs beside the program and cannot while a handler does: set " +
        "a static volatile field in the handler and call Zigbee in Main.");
}

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of Thread (see <see cref="ThreadRules"/>), in C# words: the heading says what the program
/// needs and why the target does not give it, the hint where it runs.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.ThreadNetwork on a target whose file does not say <c>"thread": true</c>: it has no IEEE
    /// 802.15.4 radio, or one ChipSharp does not drive yet (the nRF52840's, the ESP32-C5's).
    /// </summary>
    public static Unsupported NoThread(string target) => Rule(
        "ChipSharp.Hardware.ThreadNetwork needs an IEEE 802.15.4 radio that ChipSharp drives, and the target " +
        $"'{target}' has none",
        "Thread runs on the ESP32-C6 (-t esp32c6-supermini), and on the PC (-t host) as a stand-in whose network a script " +
        "plays (docs/hardware/thread.md).");

    /// <summary>
    /// A call of ChipSharp.Hardware.ThreadNetwork in a build for the interpreter, which keeps the hardware functions it had
    /// (the contract's Thread entries say <c>Interpreter = false</c>).
    /// </summary>
    public static Unsupported ThreadInterpreted(string target) => Rule(
        $"ChipSharp.Hardware.ThreadNetwork is the native code's only, and this build of the target '{target}' is for the " +
        "interpreter",
        "Build the program to native code (--engine native): the interpreter keeps the hardware functions it had, and Thread " +
        "came after them.");

    /// <summary>
    /// A call of a member of ThreadNetwork in what an interrupt handler runs: every one waits for Thread's software or takes
    /// its lock (Interrupts.Waits). One problem a place, whichever of its functions the member runs.
    /// </summary>
    public static readonly Unsupported ThreadInHandler = Rule(
        "an interrupt handler cannot use the Thread network (ChipSharp.Hardware.ThreadNetwork)",
        "Every member of ThreadNetwork waits for Thread's software, which runs beside the program and cannot while a handler " +
        "does: set a static volatile field in the handler and call ThreadNetwork in Main.");
}

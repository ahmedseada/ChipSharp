using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Zigbee in a program, as <see cref="ThreadRules"/> has ThreadNetwork:
/// <list type="bullet">
/// <item>on a target: a call needs a target whose file says <c>"zigbee": true</c> among its capabilities (the PC, host.json: a
/// stand-in with a scripted network, on Windows and on Linux). On any other target each call is a problem that says so, and in
/// a build for the interpreter (the contract's Zigbee entries say <c>Interpreter = false</c>) each is a problem that says they
/// are the native code's only. Checked without a target, a program may use them. ZigbeeAddress alone is no problem
/// anywhere;</item>
/// <item>on any target, and without one: a warning where JoinWithCode gets a text written in the program
/// (<see cref="WrittenCodes"/>): an install code does not belong in a program's source.</item>
/// </list>
/// The rule that a handler does not wait covers every member (<see cref="Unsupported.ZigbeeInHandler"/>). The whole-program pass
/// applies them.
/// </summary>
internal static class ZigbeeRules
{
    private const string Zigbee = "ChipSharp.Hardware.Zigbee";

    /// <summary>The capability of a target whose runtime has the contract's Zigbee functions.</summary>
    private const string Capability = "zigbee";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Zigbee, on a target without the
    /// capability "zigbee" or in a build for the interpreter (<paramref name="engine"/>, or the target's own). True when there
    /// is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        if (!target.HasCapability(Capability))
        {
            return NetRules.Refuse(methods, Zigbee, problems, () => Unsupported.NoZigbee(target.Name));
        }

        return !ExceptionFrames.Compiles(target, engine)
            && NetRules.Refuse(methods, Zigbee, problems, () => Unsupported.ZigbeeInterpreted(target.Name));
    }

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that gives Zigbee.JoinWithCode a text written in
    /// the program (<see cref="WrittenTexts"/>).
    /// </summary>
    public static IReadOnlyList<Note> WrittenCodes(IReadOnlyList<IlMethod> methods) =>
        WrittenTexts.Find(methods, Zigbee, member => member == "JoinWithCode" ? Code : null);

    private static readonly Difference Code = new("Zigbee.JoinWithCode",
        "Zigbee.JoinWithCode gets an install code written in the program",
        "Every board with this program then has the same code, and whoever has the program knows it and can read the network's " +
        "key when the board joins. Make each board its own with Zigbee.CreateCode, or type its label's in once at the console " +
        "(after that the board keeps the network: Zigbee.HasNetwork).");
}

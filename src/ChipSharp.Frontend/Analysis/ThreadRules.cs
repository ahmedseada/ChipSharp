using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's ThreadNetwork in a program:
/// <list type="bullet">
/// <item>on a target: a call needs a target whose file says <c>"thread": true</c> among its capabilities (the PC, host.json: a
/// stand-in with a scripted network, on Windows and on Linux). On any other target each call is a problem that says so, and in
/// a build for the interpreter (<c>host-vm</c>, or <c>--engine interpreter</c>), which keeps the hardware functions it had (the
/// contract's Thread entries say <c>Interpreter = false</c>), each is a problem that says they are the native code's only.
/// Checked without a target, a program may use them. ChipSharp.Hardware's Ipv6Address alone is no problem anywhere;</item>
/// <item>on any target, and without one: a warning where Import or JoinWithCode gets a text written in the program
/// (<see cref="WrittenKeys"/>): a network's key and a joining code do not belong in a program's source.</item>
/// </list>
/// The rule that a handler does not wait covers every member (<see cref="Unsupported.ThreadInHandler"/>). The whole-program pass
/// applies them.
/// </summary>
internal static class ThreadRules
{
    private const string ThreadNetwork = "ChipSharp.Hardware.ThreadNetwork";

    /// <summary>The capability of a target whose runtime has the contract's Thread functions.</summary>
    private const string Capability = "thread";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls ThreadNetwork, on a target
    /// without the capability "thread" or in a build for the interpreter (<paramref name="engine"/>, or the target's own). True
    /// when there is one.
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
            return NetRules.Refuse(methods, ThreadNetwork, problems, () => Unsupported.NoThread(target.Name));
        }

        return !ExceptionFrames.Compiles(target, engine)
            && NetRules.Refuse(methods, ThreadNetwork, problems, () => Unsupported.ThreadInterpreted(target.Name));
    }

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that gives ThreadNetwork.Import or
    /// JoinWithCode a text written in the program (<see cref="WrittenTexts"/>).
    /// </summary>
    public static IReadOnlyList<Note> WrittenKeys(IReadOnlyList<IlMethod> methods) => WrittenTexts.Find(methods, ThreadNetwork,
        member => member switch { "Import" => Credentials, "JoinWithCode" => Code, _ => null });

    private static readonly Difference Credentials = new("ThreadNetwork.Import",
        "ThreadNetwork.Import gets a network's credentials written in the program",
        "Whoever has the program, its source or a copy of the board's flash then has the network's key. Type or paste them in " +
        "once at the console instead (the board keeps them: ThreadNetwork.HasNetwork), or make the network on the board " +
        "with ThreadNetwork.Create.");

    private static readonly Difference Code = new("ThreadNetwork.JoinWithCode",
        "ThreadNetwork.JoinWithCode gets a joining code written in the program",
        "Every board with this program then has the same code, and whoever has the program knows it. Give each board its own, " +
        "typed in once at the console (after that the board keeps the network: ThreadNetwork.HasNetwork).");
}

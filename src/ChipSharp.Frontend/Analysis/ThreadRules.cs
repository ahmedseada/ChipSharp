using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's ThreadNetwork in a program:
/// <list type="bullet">
/// <item>on a target: a call needs a target whose file says <c>"thread": true</c> among its capabilities (the PC, host.json: a
/// stand-in with a scripted network, on Windows and on Linux), or one whose chip file has an <c>"espIdf"</c> block that turns
/// it on (the ESP32-C6's boards: such a program is built with ESP-IDF and its OpenThread, <see cref="EspIdfRules.Lets"/> with
/// <see cref="EspIdfBuild.Thread"/>), or one whose chip's radio ChipSharp drives under OpenThread itself, on a board with the
/// crystal it needs (the nRF52840 SuperMini, <see cref="ThreadBuild.Available"/>). On any other target each call is a problem that says so, and in
/// a build for the interpreter (<c>host-vm</c>, or <c>--engine interpreter</c>), which keeps the hardware functions it had (the
/// contract's Thread entries say <c>Interpreter = false</c>), each is a problem that says they are the native code's only.
/// Checked without a target, a program may use them. ChipSharp.Hardware's Ipv6Address alone is no problem anywhere;</item>
/// <item>on a chip ChipSharp drives itself: a problem for each call in a program that uses Ble or BleSerial too, whose
/// SoftDevice has the one radio to itself;</item>
/// <item>on any target, and without one: a warning where Import or JoinWithCode gets a text written in the program
/// (<see cref="WrittenKeys"/>): a network's key and a joining code do not belong in a program's source;</item>
/// <item>on a chip whose one radio Thread shares with Wi-Fi: a warning where a program that uses Wi-Fi makes the board a router
/// (<see cref="RoutersBesideWifi"/>). Of the other pairs of ESP-IDF v6.1.1's table (docs/en/api-guides/coexist.rst) that do not
/// work well, none can be written: a router beside an access point (no access point on the ESP32-C6), and Thread beside a
/// Bluetooth LE scan (Ble advertises and connects; a scan, should it get one, needs a warning here). Beside advertising and a
/// connection every role is fine.</item>
/// </list>
/// The rule that a handler does not wait covers every member (<see cref="Unsupported.ThreadInHandler"/>). The whole-program pass
/// applies them.
/// </summary>
internal static class ThreadRules
{
    internal const string ThreadNetwork = "ChipSharp.Hardware.ThreadNetwork";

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

        var own = ThreadBuild.Available(target);
        if (!target.HasCapability(Capability) && !own && !EspIdfRules.Lets(target, EspIdfBuild.Thread))
        {
            return NetRules.Refuse(methods, ThreadNetwork, problems, () => ThreadBuild.HasPort(target)
                ? Unsupported.NoThreadCrystal(target.Name)
                : Unsupported.NoThread(target.Name));
        }

        if (!ExceptionFrames.Compiles(target, engine))
        {
            return NetRules.Refuse(methods, ThreadNetwork, problems, () => Unsupported.ThreadInterpreted(target.Name));
        }

        return own && (RouterRules.Uses(methods, "ChipSharp.Hardware.Ble") || RouterRules.Uses(methods, "ChipSharp.Hardware.BleSerial"))
            && NetRules.Refuse(methods, ThreadNetwork, problems, () => Unsupported.ThreadBesideBle(target.Name));
    }

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that gives ThreadNetwork.Import, JoinWithCode or
    /// AddWithCode a text written in the program (<see cref="WrittenTexts"/>).
    /// </summary>
    public static IReadOnlyList<Note> WrittenKeys(IReadOnlyList<IlMethod> methods) => WrittenTexts.Find(methods, ThreadNetwork,
        member => member switch { "Import" => Credentials, "JoinWithCode" => Code, "AddWithCode" => OthersCode, _ => null });

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that makes the board a router of a Thread
    /// network (ThreadNetwork.Create, or a Join or JoinWithCode with ThreadRole.Router written there), in a program that uses the
    /// Wi-Fi radio too, on a chip where the two share one (an <c>"espIdf"</c> block that has Thread). ESP-IDF v6.1.1's
    /// docs/en/api-guides/coexist.rst has a Wi-Fi station beside a Thread router as "supported but the performance is unstable",
    /// a Wi-Fi access point beside one as not supported, and an end device beside a station as stable.
    /// </summary>
    public static IReadOnlyList<Note> RoutersBesideWifi(TargetDescription? target, IReadOnlyList<IlMethod> methods) =>
        RouterRules.BesideWifi(target, methods, EspIdfBuild.Thread, ThreadNetwork, "Create", RouterBesideWifi);

    private static readonly Difference RouterBesideWifi = new("ThreadNetwork as a router",
        "this board is a router of its Thread network in a program that uses Wi-Fi too, and loses the network's messages while " +
        "Wi-Fi has the one radio they share",
        "A router must hear its neighbors at any time. Join as an end device beside Wi-Fi (ThreadRole.EndDevice, which " +
        "ThreadNetwork.Join is without a role), and let a board without Wi-Fi make and carry the network.");

    private static readonly Difference Credentials = new("ThreadNetwork.Import",
        "ThreadNetwork.Import gets a network's credentials written in the program",
        "Whoever has the program, its source or a copy of the board's flash then has the network's key. Type or paste them in " +
        "once at the console instead (the board keeps them: ThreadNetwork.HasNetwork), or make the network on the board " +
        "with ThreadNetwork.Create.");

    private static readonly Difference Code = new("ThreadNetwork.JoinWithCode",
        "ThreadNetwork.JoinWithCode gets a joining code written in the program",
        "Every board with this program then has the same code, and whoever has the program knows it. Give each board its own, " +
        "typed in once at the console (after that the board keeps the network: ThreadNetwork.HasNetwork).");

    private static readonly Difference OthersCode = new("ThreadNetwork.AddWithCode",
        "ThreadNetwork.AddWithCode gets a joining code written in the program",
        "Whoever has the program then knows a code that gets a board into the network whenever this call runs. Type in the " +
        "new board's own code at the console instead, once for each board.");
}

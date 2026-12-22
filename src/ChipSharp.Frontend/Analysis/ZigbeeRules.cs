using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Zigbee in a program, as <see cref="ThreadRules"/> has ThreadNetwork:
/// <list type="bullet">
/// <item>on a target: a call needs a target whose file says <c>"zigbee": true</c> among its capabilities (the PC, host.json: a
/// stand-in with a scripted network, on Windows and on Linux), or one whose chip file has an <c>"espIdf"</c> block that turns
/// it on (the ESP32-C6's boards: such a program is built with ESP-IDF and Espressif's Zigbee stack,
/// <see cref="EspIdfRules.Lets"/> with <see cref="EspIdfBuild.Zigbee"/>). On any other target each call is a problem that says
/// so, and in a build for the interpreter (the contract's Zigbee entries say <c>Interpreter = false</c>) each is a problem that
/// says they are the native code's only. Checked without a target, a program may use them. ZigbeeAddress alone is no problem
/// anywhere;</item>
/// <item>on a chip, in a program that uses ThreadNetwork too: each call is a problem, as the chip's one IEEE 802.15.4 radio is
/// in one network. The program would link and the radio stay silent for one of the two: ESP-IDF v6.1.1's driver gives each
/// message to one of them only (components/ieee802154/driver/esp_ieee802154_event.c, ieee802154_inner_receive_done);</item>
/// <item>on any target, and without one: a warning where JoinWithCode gets a text written in the program
/// (<see cref="WrittenCodes"/>): an install code does not belong in a program's source;</item>
/// <item>on a chip whose one radio Zigbee shares with Wi-Fi: a warning where a program that uses Wi-Fi makes the board a router
/// (<see cref="RoutersBesideWifi"/>), as <see cref="ThreadRules"/> has it for Thread.</item>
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
    /// capability "zigbee", in a build for the interpreter (<paramref name="engine"/>, or the target's own), or beside
    /// ThreadNetwork on a chip. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, string? engine, IReadOnlyList<IlMethod> methods,
        List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        if (!target.HasCapability(Capability) && !EspIdfRules.Lets(target, EspIdfBuild.Zigbee))
        {
            return NetRules.Refuse(methods, Zigbee, problems, () => Unsupported.NoZigbee(target.Name));
        }

        if (!ExceptionFrames.Compiles(target, engine))
        {
            return NetRules.Refuse(methods, Zigbee, problems, () => Unsupported.ZigbeeInterpreted(target.Name));
        }

        return EspIdfBuild.Available(target) && RouterRules.Uses(methods, ThreadRules.ThreadNetwork)
            && NetRules.Refuse(methods, Zigbee, problems, () => Unsupported.ZigbeeBesideThread(target.Name));
    }

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that gives Zigbee.JoinWithCode a text written in
    /// the program (<see cref="WrittenTexts"/>).
    /// </summary>
    public static IReadOnlyList<Note> WrittenCodes(IReadOnlyList<IlMethod> methods) =>
        WrittenTexts.Find(methods, Zigbee, member => member == "JoinWithCode" ? Code : null);

    /// <summary>
    /// A warning for each place in the program's own <paramref name="methods"/> that makes the board a router of a Zigbee
    /// network (a Join or JoinWithCode with ZigbeeRole.Router written there), in a program that uses the Wi-Fi radio too, on a
    /// chip where the two share one: the same table of ESP-IDF's as <see cref="ThreadRules.RoutersBesideWifi"/>, which is for
    /// Thread and Zigbee alike.
    /// </summary>
    public static IReadOnlyList<Note> RoutersBesideWifi(TargetDescription? target, IReadOnlyList<IlMethod> methods) =>
        RouterRules.BesideWifi(target, methods, EspIdfBuild.Zigbee, Zigbee, always: null, RouterBesideWifi);

    private static readonly Difference RouterBesideWifi = new("Zigbee as a router",
        "this board is a router of its Zigbee network in a program that uses Wi-Fi too, and loses the network's messages while " +
        "Wi-Fi has the one radio they share",
        "A router must hear its neighbors at any time. Join as an end device beside Wi-Fi (ZigbeeRole.EndDevice, which " +
        "Zigbee.Join is without a role).");

    private static readonly Difference Code = new("Zigbee.JoinWithCode",
        "Zigbee.JoinWithCode gets an install code written in the program",
        "Every board with this program then has the same code, and whoever has the program knows it and can read the network's " +
        "key when the board joins. Make each board its own with Zigbee.CreateCode, or type its label's in once at the console " +
        "(after that the board keeps the network: Zigbee.HasNetwork).");
}

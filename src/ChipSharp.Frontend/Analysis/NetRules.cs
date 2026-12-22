using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Net on a target: a program that calls it needs a target whose file says <c>"net": true</c>
/// among its capabilities (the PC, host.json: Windows' own sockets; not its Linux build, whose "linux" part turns it
/// off), or one whose chip file has an <c>"espIdf"</c> block that turns it on (every ESP32-S3 board and every ESP32
/// board: such a program is built with ESP-IDF and its lwIP, <see cref="EspIdfRules.Lets"/> with
/// <see cref="EspIdfBuild.Net"/>; what that build lacks is <see cref="EspIdfRules"/>' to say). On any other target a call
/// is a problem, which says why: the target has no radio, or it has one ChipSharp does not drive yet (its file's
/// <c>"wifi": { "radio": "..." }</c>: the ESP32-C3's, C5's and C6's, the Pico W's) or has no plan for
/// (<see cref="WifiRules.UnplannedRadio"/>: the ESP8266's), or ChipSharp runs Wifi there but not
/// Net (none so far), or it is the PC's Linux build (runtime linux-x64); each names where Net runs and the ESP-AT modem.
/// ChipSharp.Hardware's IpEndPoint, NetError and
/// IpAddress alone are no problem anywhere (a modem's values, say). The whole-program pass applies it when it checks a
/// program for a target; checked without one, a program may use Net.
/// </summary>
internal static class NetRules
{
    private const string Net = "ChipSharp.Hardware.Net";

    /// <summary>The runtime of the PC's target built on Linux (host.json's "linux" part), which has no sockets yet.</summary>
    private const string LinuxRuntime = "linux-x64";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Net, on a target without
    /// the capability "net" whose ESP-IDF build does not have it either. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("net") || EspIdfRules.Lets(target, EspIdfBuild.Net))
        {
            return false;
        }

        return Refuse(methods, Net, problems, () => target.Runtime == LinuxRuntime
            ? Unsupported.NetOnLinux(target.Name)
            : WifiRules.Runs(target)
                ? Unsupported.NetNotYet(target.Name)
                : WifiRules.Radio(target) is { } radio
                    ? Unsupported.NetRadioNotSupported(target.Name, radio)
                    : WifiRules.UnplannedRadio(target) is { } unplanned
                        ? Unsupported.NetRadioNotPlanned(target.Name, unplanned)
                        : Unsupported.NoNet(target.Name));
    }

    /// <summary>
    /// Adds a problem, <paramref name="unsupported"/>'s (made once, at the first), for each place in the program's own
    /// <paramref name="methods"/> that calls a member of <paramref name="type"/> (its full name). True when there is one.
    /// The rules of Net, WifiAccessPoint and EspNow share it.
    /// </summary>
    internal static bool Refuse(IReadOnlyList<IlMethod> methods, string type, List<Problem> problems,
        Func<Unsupported> unsupported)
    {
        Unsupported? problem = null;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                if (instruction is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: var name } },
                    }
                    && name == type)
                {
                    problem ??= unsupported();
                    problems.Add(Problem.At(method, instruction, problem));
                }
            }
        }

        return problem is not null;
    }
}

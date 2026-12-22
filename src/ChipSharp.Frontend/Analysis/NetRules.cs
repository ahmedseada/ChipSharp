using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Net on a target: a program that calls it needs a target whose file says <c>"net": true</c>
/// among its capabilities. No target says so yet (networking's step 0 is the API and its checks): the PC's sockets come
/// next, then the ESP32-S3 and ESP32 boards, whose ESP-IDF build gets a Net feature beside Wifi's (then this rule asks
/// <see cref="EspIdfRules.Lets"/> as <see cref="WifiRules"/> does). On any other target a call is a problem, which says
/// why: the target has no radio, or it has one ChipSharp does not drive yet (its file's <c>"wifi": { "radio": "..." }</c>:
/// the ESP32-C3's, C5's and C6's, the Pico W's), or ChipSharp runs Wifi there but not Net yet (the PC, the ESP32-S3 and
/// ESP32 boards); each names where Net is coming and the ESP-AT modem. ChipSharp.Hardware's IpEndPoint, NetError and
/// IpAddress alone are no problem anywhere (a modem's values, say). The whole-program pass applies it when it checks a
/// program for a target; checked without one, a program may use Net.
/// </summary>
internal static class NetRules
{
    private const string Net = "ChipSharp.Hardware.Net";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Net, on a target without
    /// the capability "net". True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("net"))
        {
            return false;
        }

        return Refuse(methods, Net, problems, () => WifiRules.Runs(target)
            ? Unsupported.NetNotYet(target.Name)
            : WifiRules.Radio(target) is { } radio
                ? Unsupported.NetRadioNotSupported(target.Name, radio)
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

using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Ethernet on a target: a program that calls it needs a board whose file names its Ethernet port,
/// in the chip's <c>"espIdf"</c> block (<c>"espIdf.ethernet"</c>: the WT32-ETH01's, the Olimex ESP32-POE's; native
/// Ethernet A), where it is built with ESP-IDF (<see cref="EspIdfRules.Lets"/>; what that build lacks is
/// <see cref="EspIdfRules"/>' to say), or as a capability of its own (<c>"ethernet": true</c>: the NUCLEO-H743ZI2's, the
/// WeAct H743 with a LAN8720 module's, under lwIP; native Ethernet B). On any other target a call is a problem that says where Ethernet runs and names
/// the W5500 module. On a board whose ESP32 makes the Ethernet's clock, a program that uses Ethernet may not use the
/// radio too (Wifi, WifiAccessPoint, EspNow, Ble, BleSerial): each call of those is a problem, after Espressif's errata
/// (<see cref="Unsupported.EthernetClockBesideRadio"/>). The whole-program pass applies it when it checks a program for a
/// target; checked without one, a program may use Ethernet.
/// </summary>
internal static class EthernetRules
{
    private const string Ethernet = "ChipSharp.Hardware.Ethernet";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Ethernet on a target whose
    /// ESP-IDF build does not have it, or that calls the radio beside Ethernet where the ESP32 makes the clock. True when
    /// there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null)
        {
            return false;
        }

        if (target.HasCapability(EspIdfBuild.Ethernet.Capability) || EspIdfRules.Lets(target, EspIdfBuild.Ethernet))
        {
            return EspIdfBuild.EthernetOf(target) is { ClockOut: true } ethernet && Calls(methods, Ethernet)
                && RefuseRadio(target.Name, ethernet.ClockPin, methods, problems);
        }

        return NetRules.Refuse(methods, Ethernet, problems, () => Unsupported.NoEthernet(target.Name));
    }

    /// <summary>The C# classes whose calls run the radio: the features' that use Wi-Fi's radio, and Bluetooth LE's.</summary>
    private static readonly HashSet<string> RadioClasses =
    [
        .. EspIdfBuild.Features.Where(feature => feature.UsesWifiRadio || feature == EspIdfBuild.Ble)
            .SelectMany(feature => feature.HardwareClasses),
    ];

    private static bool RefuseRadio(string target, int clockPin, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        Unsupported? problem = null;
        foreach (var (method, instruction) in CallsOf(methods, RadioClasses.Contains))
        {
            problem ??= Unsupported.EthernetClockBesideRadio(target, clockPin);
            problems.Add(Problem.At(method, instruction, problem));
        }

        return problem is not null;
    }

    private static bool Calls(IReadOnlyList<IlMethod> methods, string type) => CallsOf(methods, name => name == type).Any();

    private static IEnumerable<(IlMethod Method, IlInstruction Instruction)> CallsOf(IReadOnlyList<IlMethod> methods,
        Func<string, bool> type)
    {
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                if (instruction is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: var name } },
                    }
                    && type(name))
                {
                    yield return (method, instruction);
                }
            }
        }
    }
}

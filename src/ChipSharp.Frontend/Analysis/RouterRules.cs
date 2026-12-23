using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The rule <see cref="ThreadRules"/> and <see cref="ZigbeeRules"/> share: a router of a network over the IEEE 802.15.4 radio,
/// in a program that uses the Wi-Fi radio too, on a chip where the two share one.
/// </summary>
internal static class RouterRules
{
    /// <summary>ThreadRole.Router's and ZigbeeRole.Router's number.</summary>
    private const int Router = 2;

    /// <summary>The classes that run the Wi-Fi radio.</summary>
    private static readonly HashSet<string> WifiClasses =
        [.. EspIdfBuild.Features.Where(feature => feature.UsesWifiRadio).SelectMany(feature => feature.HardwareClasses)];

    /// <summary>
    /// <paramref name="warning"/> for each place in the program's own <paramref name="methods"/> that makes the board a router:
    /// a call of <paramref name="network"/>'s Join or JoinWithCode with the router's role written there, or of its
    /// <paramref name="always"/>, which makes one without a role. Only where <paramref name="target"/> has
    /// <paramref name="feature"/> through an <c>"espIdf"</c> block, and in a program that uses Wi-Fi.
    /// </summary>
    public static IReadOnlyList<Note> BesideWifi(TargetDescription? target, IReadOnlyList<IlMethod> methods,
        EspIdfFeature feature, string network, string? always, Difference warning)
    {
        var own = methods.Where(method => !LibrarySubstitutes.Defines(method)).ToList();
        if (target is null || !EspIdfBuild.Available(target) || !EspIdfRules.Lets(target, feature)
            || !own.Any(method => Calls(method).Any(call => WifiClasses.Contains(call.Type))))
        {
            return [];
        }

        var warnings = new List<Note>();
        foreach (var method in own)
        {
            var instructions = method.Body?.Instructions ?? [];
            HashSet<int>? branches = null;
            foreach (var (at, type, member) in Calls(method))
            {
                var role = member switch { "Join" => 0, "JoinWithCode" => 1, _ => -1 };
                if (type == network && (member == always || (role >= 0 && SerialAnalogRules.ConstantArgument(method,
                        instructions, at, role, branches ??= SerialAnalogRules.BranchTargets(instructions)) == Router)))
                {
                    warnings.Add(new Note(method, instructions[at], warning));
                }
            }
        }

        return warnings;
    }

    /// <summary>Whether one of the program's own <paramref name="methods"/> calls a member of the class <paramref name="type"/>.</summary>
    public static bool Uses(IReadOnlyList<IlMethod> methods, string type) =>
        methods.Any(method => !LibrarySubstitutes.Defines(method) && Calls(method).Any(call => call.Type == type));

    /// <summary>The methods <paramref name="method"/> calls: each call's place, the callee's class and its name.</summary>
    private static IEnumerable<(int At, string Type, string Member)> Calls(IlMethod method) =>
        (method.Body?.Instructions ?? []).Select((instruction, at) => (instruction, at)).Where(place => place.instruction is
        {
            OpCode: IlOpCode.Call, Operand: IlMethodOperand { Method.DeclaringType: IlNamedType },
        }).Select(place =>
        {
            var callee = ((IlMethodOperand)place.instruction.Operand!).Method;
            return (place.at, ((IlNamedType)callee.DeclaringType!).FullName, callee.Name);
        });
}

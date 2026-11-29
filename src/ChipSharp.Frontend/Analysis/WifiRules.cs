using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Wifi on a target: a program that calls it needs a target whose file says <c>"wifi": true</c>
/// among its capabilities (today the PC's). On any other a call is a problem, which says why: the target has no radio,
/// or it has one (its file's <c>"wifi": { "radio": "..." }</c>: the ESP32's, the ESP32-S3's, the ESP32-C5's, the Pico
/// W's) that ChipSharp does not drive yet. ChipSharp.Hardware's IpAddress alone is no problem anywhere
/// (a modem's address, say). The whole-program pass applies it when it checks a program for a target; checked without
/// one, a program may use Wifi.
/// </summary>
internal static class WifiRules
{
    private const string Wifi = "ChipSharp.Hardware.Wifi";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Wifi, on a target
    /// without the capability "wifi". True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("wifi"))
        {
            return false;
        }

        Unsupported? unsupported = null;
        foreach (var method in methods.Where(method => !LibrarySubstitutes.Defines(method)))
        {
            foreach (var instruction in method.Body?.Instructions ?? [])
            {
                if (instruction is
                    {
                        OpCode: IlOpCode.Call,
                        Operand: IlMethodOperand { Method.DeclaringType: IlNamedType { FullName: Wifi } },
                    })
                {
                    unsupported ??= Radio(target) is { } radio
                        ? Unsupported.WifiRadioNotSupported(target.Name, radio)
                        : Unsupported.NoWifi(target.Name);
                    problems.Add(Problem.At(method, instruction, unsupported));
                }
            }
        }

        return unsupported is not null;
    }

    /// <summary>
    /// The radio the target's <c>"wifi"</c> setting names (<c>"radio": "the chip's own 2.4 GHz radio, 802.11
    /// b/g/n"</c>); null when it names none.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not an object with the radio as text.</exception>
    private static string? Radio(TargetDescription target) => target.Settings["wifi"] switch
    {
        null => null,
        JsonObject { Count: 1 } wifi when wifi["radio"] is JsonValue radio && radio.TryGetValue(out string? text)
            && text.Length > 0 => text,
        _ => throw new ChipSharpException($"Target '{target.Name}': 'wifi' must name the radio the target has, e.g. " +
            "{ \"radio\": \"the chip's own 2.4 GHz radio, 802.11 b/g/n\" }."),
    };
}

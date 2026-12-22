using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's Wifi on a target: a program that calls it needs a target whose file says <c>"wifi": true</c>
/// among its capabilities (the PC's), or one whose chip file has an <c>"espIdf"</c> block that turns it on (every
/// ESP32-S3 board and every ESP32 board: such a program is built with ESP-IDF, <see cref="EspIdfRules.Lets"/>; what that
/// build lacks is <see cref="EspIdfRules"/>' to say). On any other a call is a problem, which says why: the target has no
/// radio, or it has one (its file's <c>"wifi": { "radio": "..." }</c>: the ESP32-C3's, C5's and C6's, the Pico W's)
/// that ChipSharp does not drive yet, or one it does not drive and has no plan for (with <c>"planned": false</c> beside
/// the radio: the ESP8266's); each names where Wifi runs now and the ESP-AT modem
/// (ChipSharp.Components.EspAt), which any board with a serial port has meanwhile. ChipSharp.Hardware's IpAddress alone
/// is no problem anywhere (a modem's address, say). The whole-program pass applies it when it checks a program for a
/// target; checked without one, a program may use Wifi.
/// </summary>
internal static class WifiRules
{
    private const string Wifi = "ChipSharp.Hardware.Wifi";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls Wifi, on a target
    /// without the capability "wifi" whose ESP-IDF build does not have it either. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("wifi") || EspIdfRules.Lets(target, EspIdfBuild.Wifi))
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
                        : UnplannedRadio(target) is { } unplanned
                            ? Unsupported.WifiRadioNotPlanned(target.Name, unplanned)
                            : Unsupported.NoWifi(target.Name);
                    problems.Add(Problem.At(method, instruction, unsupported));
                }
            }
        }

        return unsupported is not null;
    }

    /// <summary>
    /// True when a program that calls Wifi runs on <paramref name="target"/>: it has the capability "wifi", or its ESP-IDF
    /// build has the feature (<see cref="NetRules"/>, <see cref="AccessPointRules"/> and <see cref="EspNowRules"/> ask,
    /// to tell a target whose radio ChipSharp drives from one whose radio it does not).
    /// </summary>
    internal static bool Runs(TargetDescription target) =>
        target.HasCapability("wifi") || EspIdfRules.Lets(target, EspIdfBuild.Wifi);

    /// <summary>
    /// The radio the target's <c>"wifi"</c> setting names (<c>"radio": "the chip's own 2.4 GHz radio, 802.11
    /// b/g/n"</c>), which ChipSharp drives or is to drive; null when it names none, or one that is
    /// <see cref="UnplannedRadio"/>'s.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not an object with the radio as text.</exception>
    internal static string? Radio(TargetDescription target) => Setting(target) is (var radio, true) ? radio : null;

    /// <summary>
    /// The radio of a target whose <c>"wifi"</c> setting says <c>"planned": false</c> beside it: one ChipSharp does not
    /// drive, with nothing decided about whether it will (the ESP8266's), so that no message says "yet" of it. Null for
    /// every other target.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is not an object with the radio as text.</exception>
    internal static string? UnplannedRadio(TargetDescription target) => Setting(target) is (var radio, false) ? radio : null;

    private static (string Radio, bool Planned)? Setting(TargetDescription target)
    {
        if (target.Settings["wifi"] is not { } setting)
        {
            return null;
        }

        var planned = true;
        return setting is JsonObject wifi && wifi["radio"] is JsonValue radio && radio.TryGetValue(out string? text)
            && text.Length > 0
            && (wifi.Count == 1 || (wifi.Count == 2 && wifi["planned"] is JsonValue plan && plan.TryGetValue(out planned)))
            ? (text, planned)
            : throw new ChipSharpException($"Target '{target.Name}': 'wifi' must name the radio the target has, e.g. " +
                "{ \"radio\": \"the chip's own 2.4 GHz radio, 802.11 b/g/n\" }, with \"planned\": false beside it when " +
                "ChipSharp has no plan to drive it.");
    }
}

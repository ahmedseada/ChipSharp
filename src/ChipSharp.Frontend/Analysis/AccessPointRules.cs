using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's WifiAccessPoint on a target: a program that calls it needs a target whose file says
/// <c>"wifiAccessPoint": true</c> among its capabilities (the PC, host.json: a stand-in; not its Linux build, whose
/// "linux" part turns it off), or one whose chip file has an <c>"espIdf"</c> block that turns it on (every ESP32-S3 board
/// and every ESP32 board: such a program is built with ESP-IDF, <see cref="EspIdfRules.Lets"/> with
/// <see cref="EspIdfBuild.AccessPoint"/>). On any other target a call is a problem, which says why: the target has no
/// radio, or one ChipSharp does not drive yet (its file's <c>"wifi": { "radio": "..." }</c>), or one it does not drive with
/// no plan to (<c>"planned": false</c> beside it, the ESP8266's), or ChipSharp runs its radio as a station only (the
/// ESP32-C3, C6 and C5 boards, whose ESP-IDF build has the station since Wi-Fi wave 2's D2), or it is the PC's Linux build
/// (<see cref="OnLinux"/>). The whole-program pass applies it when it checks a program for a target; checked without one,
/// a program may use WifiAccessPoint.
/// </summary>
internal static class AccessPointRules
{
    private const string WifiAccessPoint = "ChipSharp.Hardware.WifiAccessPoint";

    /// <summary>
    /// The runtime of the PC's target built on Linux (host.json's "linux" part), which has the stand-ins of neither the
    /// access point nor ESP-NOW yet.
    /// </summary>
    private const string LinuxRuntime = "linux-x64";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls WifiAccessPoint, on a
    /// target without the capability "wifiAccessPoint" whose ESP-IDF build does not have it either. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("wifiAccessPoint") || EspIdfRules.Lets(target, EspIdfBuild.AccessPoint))
        {
            return false;
        }

        return NetRules.Refuse(methods, WifiAccessPoint, problems, () => OnLinux(target)
            ? Unsupported.AccessPointOnLinux(target.Name)
            : WifiRules.Runs(target)
                ? Unsupported.AccessPointNotYet(target.Name)
                : WifiRules.Radio(target) is { } radio
                    ? Unsupported.AccessPointRadioNotSupported(target.Name, radio)
                    : WifiRules.UnplannedRadio(target) is { } unplanned
                        ? Unsupported.AccessPointRadioNotPlanned(target.Name, unplanned)
                        : Unsupported.NoAccessPoint(target.Name));
    }

    /// <summary>True for the PC's target built on Linux (<see cref="EspNowRules"/> asks too).</summary>
    internal static bool OnLinux(TargetDescription target) => target.Runtime == LinuxRuntime;
}

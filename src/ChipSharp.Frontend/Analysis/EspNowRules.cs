using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's EspNow on a target: a program that calls it needs a target whose file says <c>"espNow": true</c>
/// among its capabilities (the PC, host.json: a stand-in with scripted peers; not its Linux build, whose "linux" part
/// turns it off), or one whose chip file has an <c>"espIdf"</c> block that turns it on (every ESP32-S3 board and every
/// ESP32 board: such a program is built with ESP-IDF, <see cref="EspIdfRules.Lets"/> with
/// <see cref="EspIdfBuild.EspNow"/>). On any other target a call is a problem, which says why: the target has no ESP32
/// radio (none at all, or another one: the Pico W's, which does not speak ESP-NOW, the ESP8266's), or an ESP32 radio
/// ChipSharp does not drive yet (an ESP32 chip whose file says <c>"wifi": { "radio": "..." }</c> and has no
/// <c>"espIdf"</c> block that runs Wifi: none since Wi-Fi wave 2's D2), or ChipSharp runs Wifi there but not ESP-NOW yet
/// (the ESP32-C3, C6 and C5 boards, whose ESP-IDF build has the station since D2), or it is the PC's Linux build. ChipSharp.Hardware's MacAddress alone is no problem
/// anywhere. The whole-program pass applies it when it checks a program for a target; checked without one, a program may
/// use EspNow.
/// </summary>
internal static class EspNowRules
{
    private const string EspNow = "ChipSharp.Hardware.EspNow";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls EspNow, on a target
    /// without the capability "espNow" whose ESP-IDF build does not have it either. True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("espNow") || EspIdfRules.Lets(target, EspIdfBuild.EspNow))
        {
            return false;
        }

        return NetRules.Refuse(methods, EspNow, problems, () => AccessPointRules.OnLinux(target)
            ? Unsupported.EspNowOnLinux(target.Name)
            : WifiRules.Runs(target)
                ? Unsupported.EspNowNotYet(target.Name)
                : WifiRules.Radio(target) is { } radio && IsEsp32(target)
                    ? Unsupported.EspNowRadioNotSupported(target.Name, radio)
                    : Unsupported.NoEspNow(target.Name));
    }

    /// <summary>
    /// True for a target of the ESP32 family, whose radio speaks ESP-NOW: its chain of files names an ESP32 chip
    /// (targets/chip/esp32*.json).
    /// </summary>
    private static bool IsEsp32(TargetDescription target) =>
        target.InheritanceChain.Any(name => name.StartsWith("esp32", StringComparison.OrdinalIgnoreCase));
}

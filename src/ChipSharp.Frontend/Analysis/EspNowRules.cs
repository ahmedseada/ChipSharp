using ChipSharp.Abstractions;
using ChipSharp.Frontend.Il;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// ChipSharp.Hardware's EspNow on a target: a program that calls it needs a target whose file says <c>"espNow": true</c>
/// among its capabilities. No target says so yet (networking's step 0 is the API and its checks): a stand-in on the PC
/// comes next, then the ESP32-S3 and ESP32 boards, whose ESP-IDF build gets an ESP-NOW feature beside Wifi's (then this
/// rule asks <see cref="EspIdfRules.Lets"/> as <see cref="WifiRules"/> does). On any other target a call is a problem,
/// which says why: the target has no ESP32 radio (none at all, or another maker's, the Pico W's, which does not speak
/// ESP-NOW), or an ESP32 radio ChipSharp does not drive yet (the ESP32-C3's, C5's and C6's: an Espressif chip whose file
/// says <c>"wifi": { "radio": "..." }</c>), or ChipSharp runs Wifi there but not ESP-NOW yet (the PC, the ESP32-S3 and
/// ESP32 boards). ChipSharp.Hardware's MacAddress alone is no problem anywhere. The whole-program pass applies it when it
/// checks a program for a target; checked without one, a program may use EspNow.
/// </summary>
internal static class EspNowRules
{
    private const string EspNow = "ChipSharp.Hardware.EspNow";

    /// <summary>
    /// Adds a problem for each place in the program's own <paramref name="methods"/> that calls EspNow, on a target
    /// without the capability "espNow". True when there is one.
    /// </summary>
    public static bool Apply(TargetDescription? target, IReadOnlyList<IlMethod> methods, List<Problem> problems)
    {
        if (target is null || target.HasCapability("espNow"))
        {
            return false;
        }

        return NetRules.Refuse(methods, EspNow, problems, () => WifiRules.Runs(target)
            ? Unsupported.EspNowNotYet(target.Name)
            : WifiRules.Radio(target) is { } radio && IsEspressif(target)
                ? Unsupported.EspNowRadioNotSupported(target.Name, radio)
                : Unsupported.NoEspNow(target.Name));
    }

    /// <summary>
    /// True for a target of the ESP32 family, whose radio speaks ESP-NOW: its chain of files names an ESP32 chip
    /// (targets/chip/esp32*.json).
    /// </summary>
    private static bool IsEspressif(TargetDescription target) =>
        target.InheritanceChain.Any(name => name.StartsWith("esp32", StringComparison.OrdinalIgnoreCase));
}

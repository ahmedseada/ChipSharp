namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// What a target does not have of Wi-Fi (see <see cref="WifiRules"/>), in C# words: the heading says what the program
/// needs and why the target does not give it.
/// </summary>
internal sealed partial record Unsupported
{
    /// <summary>A call of ChipSharp.Hardware.Wifi on a target with no radio: "the target 'uno' has none".</summary>
    public static Unsupported NoWifi(string target) => Rule(
        $"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has none",
        "Build the program for a target that has it: its target file says \"wifi\": true among its capabilities, as " +
        "the PC's does (-t host).");

    /// <summary>
    /// A call of ChipSharp.Hardware.Wifi on a target whose radio ChipSharp does not drive yet (the target file's
    /// <c>"wifi": { "radio": ... }</c>, with <c>"wifi": false</c> among its capabilities): the ESP32's, the Pico W's.
    /// </summary>
    public static Unsupported WifiRadioNotSupported(string target, string radio) => Rule(
        $"ChipSharp.Hardware.Wifi needs Wi-Fi, and the target '{target}' has a radio ({radio}), but its radio is not " +
        "supported yet",
        "ChipSharp joins no Wi-Fi network from a chip yet: for now Wifi runs on the PC (-t host), as the PC's own " +
        "network connection.");
}

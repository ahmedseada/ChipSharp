using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// The pins a target's chip has, from its file's <c>"ports"</c>: each port by its letter, with the bits of it that are
/// pins (<c>"ports": { "A": { ..., "pins": [0, 3, 4, 5, 6, 7] }, "B": { ..., "pins": [0, 1, 2, 3, 4, 5, 6, 7] } }</c>,
/// the PFS154's; the PMS150C's has no "B"), numbered as ChipSharp numbers the pins of 8-bit ports, port * 8 + bit (port
/// A 0, B 1, ...): PA0 is 0, PB0 is 8. The Padauk chips' files and the STM8S103's say their ports so.
/// <see cref="SerialAnalogRules"/> holds a pin a program gives as a constant to these, where the target lists no pins for
/// what the program does with it ("pinFunctions"): <c>Pin.Output(8)</c> on the PMS150C is a pin its chip does not have.
/// A target whose file says no "ports" (the Pico's, the ESP32's, the PC's) has nothing to hold it to.
/// </summary>
internal static class ChipPins
{
    /// <summary>
    /// The pins of <paramref name="target"/>'s chip in order, by ChipSharp's numbers (port * 8 + bit); null when its file
    /// says no "ports".
    /// </summary>
    /// <exception cref="ChipSharpException">"ports" is not an object of ports by letter, each with its pins' bits.</exception>
    public static IReadOnlyList<int>? Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings["ports"] is not { } node)
        {
            return null;
        }

        var pins = new List<int>();
        foreach (var (letter, port) in node as JsonObject ?? throw Malformed(target, "ports"))
        {
            if (port is null)
            {
                continue; // a board's way to take a port of its chip away
            }

            if (letter is not [>= 'A' and <= 'Z'] || port["pins"] is not JsonArray bits
                || !bits.All(bit => bit is JsonValue value && value.TryGetValue(out int number) && number is >= 0 and <= 7))
            {
                throw Malformed(target, $"ports.{letter}");
            }

            pins.AddRange(bits.Select(bit => (letter[0] - 'A') * 8 + bit!.GetValue<int>()));
        }

        return [.. pins.Distinct().Order()];
    }

    private static ChipSharpException Malformed(TargetDescription target, string key) =>
        new($"Target '{target.Name}': '{key}' must give each port of the chip by its letter with the bits of it that are " +
            "pins, 0 to 7, e.g. \"ports\": { \"A\": { \"pins\": [0, 3, 4, 5, 6, 7] } } (pin numbers are port * 8 + bit).");
}

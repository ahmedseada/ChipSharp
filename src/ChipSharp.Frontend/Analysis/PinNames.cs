using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Frontend.Analysis;

/// <summary>
/// How the target rules' messages name a target's pins: by number as "GPIO 6" (the Pico's), or, on a target whose file
/// names them (<c>"pinNames": ["D0", ..., "A5"]</c>, the Uno's, by the numbers programs use: the labels the board prints),
/// as "pin 18 (A4)"; and what a pin is on the board, where its file says (<c>"pinUses": { "26": "the camera's SIOD" }</c>,
/// the ESP32-CAM's), which a refusal adds as its reason: "GPIO 26 is the camera's SIOD."
/// </summary>
internal static class PinNames
{
    /// <summary>"GPIO 6", or "pin 18 (A4)".</summary>
    public static string Of(TargetDescription target, int pin) =>
        Name(Names(target), pin) is { } name ? $"pin {Text(pin)} ({name})" : $"GPIO {Text(pin)}";

    /// <summary>
    /// What <paramref name="pin"/> is on the board, as a sentence a refusal's hint starts with ("GPIO 26 is the camera's
    /// SIOD. "), from the target's "pinUses"; empty when the file says nothing of the pin.
    /// </summary>
    public static string Why(TargetDescription target, int pin) =>
        Use(target, pin) is { } use ? $"{Of(target, pin)} is {use}. " : "";

    /// <summary>
    /// What <paramref name="pin"/> is on the board (the text that completes "GPIO 26 is ...": "the camera's SIOD"), from
    /// the target's <c>"pinUses"</c>, an object of texts by pin number; null when it says nothing of the pin (or the
    /// file of a board that inherits it takes it back with null or "").
    /// </summary>
    /// <exception cref="ChipSharpException">"pinUses" is not an object of texts by pin number.</exception>
    public static string? Use(TargetDescription target, int pin) =>
        PinText(target, "pinUses", "\"26\": \"the camera's SIOD\"", pin);

    /// <summary>
    /// What to mind when a program uses <paramref name="pin"/>, a pin it may use (the text that completes "GPIO 2 is
    /// ...": "a strapping pin: ..."), from the target's <c>"pinWarnings"</c>, shaped as "pinUses"; null when it says
    /// nothing of the pin (or a board that inherits the file takes it back with null or "").
    /// </summary>
    /// <exception cref="ChipSharpException">"pinWarnings" is not an object of texts by pin number.</exception>
    public static string? Warning(TargetDescription target, int pin) =>
        PinText(target, "pinWarnings", "\"2\": \"a strapping pin: ...\"", pin);

    /// <summary>The text the target's "<paramref name="key"/>" gives <paramref name="pin"/>; null when none.</summary>
    private static string? PinText(TargetDescription target, string key, string example, int pin)
    {
        if (target.Settings[key] is not { } node)
        {
            return null;
        }

        if (node is not JsonObject texts || texts.Any(entry => !int.TryParse(entry.Key, NumberStyles.None,
                CultureInfo.InvariantCulture, out _)
            || entry.Value is not (null or JsonValue) || (entry.Value is JsonValue value && !value.TryGetValue(out string? _))))
        {
            throw new ChipSharpException($"Target '{target.Name}': '{key}' must be an object of texts by pin number, " +
                $"each completing \"GPIO 26 is ...\", e.g. {{ {example} }}.");
        }

        return texts[Text(pin)] is JsonValue text && text.TryGetValue(out string? said) && said.Length > 0 ? said : null;
    }

    /// <summary>
    /// The pins, in order, a run of three or more as one, and <paramref name="last"/> ("or", "and") before the last
    /// part: "GPIO 4, 8, 20 or 24", "GPIO 0 to 29"; "pin 1 (D1)", "pins 3 (D3), 5 (D5) or 6 (D6)", "pins 14 to 19 (A0
    /// to A5)".
    /// </summary>
    public static string List(TargetDescription target, IReadOnlyList<int> pins, string last)
    {
        var names = Names(target);
        var parts = new List<string>();
        for (var i = 0; i < pins.Count;)
        {
            var end = i;
            while (end + 1 < pins.Count && pins[end + 1] == pins[end] + 1)
            {
                end++;
            }

            if (end - i >= 2)
            {
                parts.Add(Name(names, pins[i]) is { } first && Name(names, pins[end]) is { } final
                    ? $"{Text(pins[i])} to {Text(pins[end])} ({first} to {final})"
                    : $"{Text(pins[i])} to {Text(pins[end])}");
            }
            else
            {
                parts.AddRange(pins.Skip(i).Take(end - i + 1).Select(pin =>
                    Name(names, pin) is { } name ? $"{Text(pin)} ({name})" : Text(pin)));
            }

            i = end + 1;
        }

        var text = parts.Count switch
        {
            0 => "none",
            1 => parts[0],
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} {last} {parts[^1]}",
        };
        return names is null ? $"GPIO {text}" : pins.Count == 1 ? $"pin {text}" : $"pins {text}";
    }

    /// <summary>The target's "pinNames", by pin number; null when it gives none.</summary>
    private static IReadOnlyList<string>? Names(TargetDescription target) =>
        target.Settings["pinNames"] is JsonArray list
            ? [.. list.Select(item => item is JsonValue value && value.TryGetValue(out string? name) ? name : "")]
            : null;

    private static string? Name(IReadOnlyList<string>? names, int pin) =>
        names is not null && pin >= 0 && pin < names.Count && names[pin].Length > 0 ? names[pin] : null;

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Simulators.Devices;

/// <summary>
/// Values that change with the simulated time, as the SPI parts' options write them (SpiParts: 25,open@500ms,30@1.2ms):
/// tools/rp2040-sim/devices/timeline.mjs in C#.
/// </summary>
public static partial class Timeline
{
    /// <summary>
    /// "25,open@500ms": each value, as <paramref name="parse"/> gives it, and the time it is from, in nanoseconds; null
    /// when one is not valid (<paramref name="parse"/> gives null for it).
    /// </summary>
    public static IReadOnlyList<(double At, T Value)>? Parse<T>(string text, Func<string, T?> parse)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(parse);
        var changes = new List<(double, T)>();
        foreach (var item in text.Split(','))
        {
            var match = ItemPattern().Match(item);
            var value = match.Success ? parse(match.Groups[1].Value) : null;
            if (value is null)
            {
                return null;
            }

            changes.Add((match.Groups[2].Success ? double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) * 1e6 : 0,
                value));
        }

        return changes;
    }

    /// <summary>The value at a time in nanoseconds: the last whose time has come (the first before any has).</summary>
    public static T ValueAt<T>(IReadOnlyList<(double At, T Value)> changes, double nanoseconds)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var value = changes[0].Value;
        foreach (var (at, changed) in changes)
        {
            if (at <= nanoseconds)
            {
                value = changed;
            }
        }

        return value;
    }

    /// <summary>A number as an option writes it (-0.25); NaN for anything else.</summary>
    public static double ParseNumber(string text) =>
        NumberPattern().IsMatch(text) ? double.Parse(text, CultureInfo.InvariantCulture) : double.NaN;

    // timeline.mjs's patterns: JavaScript's \d is an ASCII digit only (.NET's takes any Unicode digit, which double.Parse
    // would then refuse)
    [GeneratedRegex(@"^([^@]+)(?:@([0-9]+(?:\.[0-9]+)?)ms)?\z")]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"^-?[0-9]+(?:\.[0-9]+)?\z")]
    private static partial Regex NumberPattern();
}

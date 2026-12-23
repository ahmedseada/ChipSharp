using System.Globalization;

namespace ChipSharp.Abstractions;

/// <summary>
/// The runtime functions that give the same number for as long as a program runs, because the chip says it, with the
/// number the target's file has: native code has the number where the program calls the function, so that a check against
/// it, or a division by it, is worked out when the program is built.
/// <list type="bullet">
/// <item>Storage.EraseSize and Storage.WriteSize: <c>"storage": { "erase": 4096, "write": 1 }</c>, a chip's.</item>
/// <item>Stopwatch.Frequency: <c>"clockFrequency": 1000000</c>, an architecture's; the PC's has none, as Windows gives it
/// while the program runs.</item>
/// </list>
/// The runtimes' C keeps the functions (the interpreter's programs call them), and the numbers must be the same.
/// </summary>
public static class TargetConstants
{
    private static readonly (string Function, string Setting)[] Settings =
    [
        ("StorageEraseSize", "storage.erase"),
        ("StorageWriteSize", "storage.write"),
        ("ClockFrequency", "clockFrequency"),
    ];

    /// <summary>
    /// The functions with their numbers on <paramref name="target"/>, by the names the program calls them by, e.g.
    /// "ChipSharp.Runtime.StorageEraseSize". One whose number the file does not have, or does not write as plain digits
    /// (4K), is left out: the program calls it then.
    /// </summary>
    public static IReadOnlyDictionary<string, long> Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var constants = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (function, setting) in Settings)
        {
            if (long.TryParse(target.Setting(setting), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0)
            {
                constants.Add("ChipSharp.Runtime." + function, number);
            }
        }

        return constants;
    }
}

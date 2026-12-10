using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.Clang;

/// <summary>
/// A chip program that does not fit in the target's memory, in ChipSharp's words rather than ld.lld's ("section
/// '.text' will not fit in region 'flash': overflowed by 136 bytes"): how much of each region the program needs, how
/// much the target has, and the target.
/// </summary>
/// <remarks>
/// ld.lld names each section that ends past its region, with how far past; the last one says by how much the region
/// as a whole overflowed. The data region of the linker script is the target's less the heap and the stack (see
/// <see cref="LinkerScript"/>), so the program needs its variables, the heap and the stack: the region's size and the
/// overflow.
/// </remarks>
internal static partial class MemoryOverflow
{
    /// <summary>
    /// The message for a link that failed because the program does not fit, from what the linker wrote
    /// (<paramref name="output"/>), e.g. "Blink does not fit in target 'tiny': its code, constants and the starting
    /// values of its variables need 1.1 KB of flash, 152 bytes more than the target's 1 KB. ..."; null when the link
    /// failed for another reason. When the code is too big and the map's <paramref name="functions"/> are known, the
    /// message names the biggest ones ("The biggest functions: Program__Main__ (3.3 KB), ..."), as the SDCC chips' does.
    /// </summary>
    public static string? Message(string output, string program, TargetDescription target, ChipSettings settings,
        IReadOnlyList<LinkedFunction>? functions = null)
    {
        var overflows = Overflow().Matches(output)
            .GroupBy(match => match.Groups["region"].Value, StringComparer.Ordinal)
            .ToDictionary(
                region => region.Key,
                region => region.Max(match => ulong.Parse(match.Groups["bytes"].Value, CultureInfo.InvariantCulture)),
                StringComparer.Ordinal);

        var needs = new List<string>();
        var (code, data) = (settings.Code, settings.Data);
        var codeNeeded = 0UL; // what the code, constants (and, in one region with them, the variables) need, when too much
        if (overflows.TryGetValue(code.Name, out var codeOver) && code.Name != data.Name)
        {
            codeNeeded = code.Region.Size + codeOver;
            needs.Add("its code, constants and the starting values of its variables need " +
                Needs(code, codeNeeded, codeOver));
        }

        if (overflows.TryGetValue(data.Name, out var dataOver))
        {
            var what = code.Name == data.Name ? "its code, constants and variables" : "its variables";
            codeNeeded = code.Name == data.Name ? data.Region.Size + dataOver : codeNeeded;
            var variables = data.Region.Size - settings.StackSize - settings.HeapInData + dataOver;
            var heap = settings.HeapInData == 0 ? "" : $"the heap ({MemorySize.Text(settings.HeapSize)}, capabilities.heap)";
            var stack = settings.StackSize == 0 ? "" : $"the stack ({MemorySize.Text(settings.StackSize)}, link.stack)";
            var kept = (heap, stack) switch
            {
                ("", "") => "",
                (_, "") => $" and {heap}",
                ("", _) => $" and {stack}",
                _ => $", {heap} and {stack}",
            };
            needs.Add(kept.Length == 0
                ? $"{what} need {Needs(data, variables, dataOver)}"
                : $"{what} ({MemorySize.Text(variables)}){kept} need {Needs(data, data.Region.Size + dataOver, dataOver)}");
        }

        // a program that runs its code from the flash (link.flash): its windows there
        if (settings.Flash is { } flash)
        {
            var windows = flash.Code.Name == flash.Constants.Name
                ? new[] { (flash.Code, "its code and constants in the flash") }
                : [(flash.Code, "its code in the flash"), (flash.Constants, "its constants in the flash")];
            foreach (var (window, what) in windows)
            {
                if (overflows.TryGetValue(window.Name, out var over))
                {
                    needs.Add($"{what} need {Needs(window, window.Region.Size + over, over)}");
                }
            }
        }

        return needs.Count == 0
            ? null
            : $"{program} does not fit in target '{target.Name}': {string.Join("; ", needs)}. " +
              Biggest(functions, codeNeeded) + "Make the program smaller, or build it for a chip with more memory.";
    }

    /// <summary>
    /// "The biggest functions: Program__Main__ (3.3 KB), Foo (300 bytes), Bar (120 bytes). "; empty without functions,
    /// when the code fits, and when they are less than half of what it needs (the constants or the variables are what
    /// make the program big, not the functions).
    /// </summary>
    private static string Biggest(IReadOnlyList<LinkedFunction>? functions, ulong codeNeeded) =>
        functions is not { Count: > 0 } || codeNeeded == 0
            || functions.Aggregate(0UL, (sum, function) => sum + function.Size) * 2 < codeNeeded ? ""
        : "The biggest functions: " + string.Join(", ",
            functions.Take(3).Select(function => $"{function.Name} ({MemorySize.Text(function.Size)})")) + ". ";

    /// <summary>"1.1 KB of flash, 152 bytes more than the target's 1 KB".</summary>
    private static string Needs(NamedRegion region, ulong needed, ulong over) =>
        $"{MemorySize.Text(needed)} of {MemorySize.RegionName(region.Name)}, {MemorySize.Text(over)} more than the " +
        $"target's {MemorySize.Text(region.Region.Size)}";

    [GeneratedRegex(@"section '[^']*' will not fit in region '(?<region>[^']+)': overflowed by (?<bytes>\d+) bytes")]
    private static partial Regex Overflow();
}

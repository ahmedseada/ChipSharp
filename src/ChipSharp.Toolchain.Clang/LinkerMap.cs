using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipSharp.Toolchain.Clang;

/// <summary>A function of a linked chip program, as ld.lld's map lists it: its symbol and its size in bytes.</summary>
internal sealed record LinkedFunction(string Name, ulong Size);

/// <summary>
/// The functions of the map ld.lld writes next to a chip program (&lt;name&gt;.map, from -Map), which it writes also
/// when the program does not fit. Its columns are VMA, LMA, Size, Align, Out, In and Symbol; an input section's line
/// names its object file and section, "...\cache\12058b...o:(.text.ChipSharp_Library_DateTime_Print)", and as the
/// chips' clang flags have -ffunction-sections, each function has a section of its own, .text.&lt;symbol&gt;.
/// </summary>
internal static partial class LinkerMap
{
    /// <summary>The functions of the map at <paramref name="path"/>, the biggest first; none when it cannot be read.</summary>
    public static IReadOnlyList<LinkedFunction> ReadFunctions(string path)
    {
        try
        {
            return File.Exists(path) ? Functions(File.ReadAllText(path)) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The functions of a map's text (its .text.&lt;symbol&gt; input sections), the biggest first; empty ones left out.</summary>
    public static IReadOnlyList<LinkedFunction> Functions(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. FunctionSection().Matches(text)
            .Select(match => new LinkedFunction(match.Groups["name"].Value,
                ulong.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)))
            .Where(function => function.Size > 0)
            .OrderByDescending(function => function.Size)];
    }

    [GeneratedRegex(@"^ *[0-9a-f]+ +[0-9a-f]+ +(?<size>[0-9a-f]+) +\d+ +\S.*:\(\.text\.(?<name>[^)\s]+)\)\r?$", RegexOptions.Multiline)]
    private static partial Regex FunctionSection();
}

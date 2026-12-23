using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>
/// How much of the target's memory a program the "padauk" toolchain linked takes, as the build reports it: the program
/// memory from word 0 to its last word (the vectors with it), the RAM from address 0 to the end of its variables (p with
/// them), and the RAM kept for the stack ("link.stack"). In bytes, as <c>MemoryReport</c>'s regions are, the program
/// memory's also in words (<see cref="CodeWordSize"/>, 2 bytes of the .ihx a word). The linker writes it into the map
/// beside the .ihx (<see cref="MapExtension"/>), from which <see cref="Read"/> takes it back.
/// </summary>
public sealed record PadaukMemoryUse(string CodeRegion, ulong CodeUsed, ulong CodeSize, ulong CodeWordSize, string DataRegion,
    ulong DataUsed, ulong DataSize, ulong Stack)
{
    /// <summary>
    /// The map's extension: not SDCC's ".map", which the build reads as SDCC's linker writes it.
    /// </summary>
    public const string MapExtension = ".pdkmap";

    /// <summary>
    /// "program 89 words of 2016 words (4.4%), RAM 14 bytes of 128 bytes (stack 48 bytes reserved)": the line
    /// <c>chipsharp build</c> gives an SDCC program (<c>MemoryReport</c> with SdccMap), word for word.
    /// </summary>
    public string Text => string.Create(CultureInfo.InvariantCulture,
        $"{MemorySize.RegionName(CodeRegion)} {MemorySize.Text(CodeUsed, CodeWordSize)} of " +
        $"{MemorySize.Text(CodeSize, CodeWordSize)} ({100.0 * CodeUsed / CodeSize:0.0}%), {MemorySize.RegionName(DataRegion)} " +
        $"{MemorySize.Text(DataUsed)} of {MemorySize.Text(DataSize)}") +
        (Stack > 0 ? $" (stack {MemorySize.Text(Stack)} reserved)" : "");

    public override string ToString() => Text;

    /// <summary>The map beside a program the "padauk" toolchain linked (&lt;name&gt;.pdkmap), or null when there is none.</summary>
    public static string? MapOf(LinkedBinary binary)
    {
        ArgumentNullException.ThrowIfNull(binary);
        var map = Path.ChangeExtension(binary.Path, MapExtension);
        return File.Exists(map) ? map : null;
    }

    /// <summary>The use of the program in <paramref name="binary"/>, from its map.</summary>
    /// <exception cref="ChipSharpException">There is no map, or it cannot be read.</exception>
    public static PadaukMemoryUse Read(LinkedBinary binary)
    {
        var map = MapOf(binary)
            ?? throw new ChipSharpException($"'{binary.Path}' is not a program the padauk toolchain linked: there is no " +
                $"{MapExtension} beside it.");
        try
        {
            return Parse(File.ReadAllText(map), map);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot read the map of the program '{map}': {e.Message}", e);
        }
    }

    /// <summary>The use a map's text gives (its "use" and "stack" lines).</summary>
    /// <exception cref="ChipSharpException">The map has no such lines.</exception>
    public static PadaukMemoryUse Parse(string text, string source)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[]? code = null, data = null;
        ulong stack = 0;
        foreach (var line in text.Split('\n').Select(line => line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)))
        {
            switch (line)
            {
                case ["use", _, _, _, _] when code is null:
                    code = line;
                    break;
                case ["use", _, _, _]:
                    data = line;
                    break;
                case ["stack", var bytes]:
                    stack = Number(bytes);
                    break;
            }
        }

        if (code is null || data is null)
        {
            throw new ChipSharpException($"'{source}' is not a map of the padauk toolchain: it has no 'use' lines.");
        }

        return new PadaukMemoryUse(code[1], Number(code[2]), Number(code[3]), Number(code[4]), data[1], Number(data[2]),
            Number(data[3]), stack);

        ulong Number(string value) => ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new ChipSharpException($"'{source}': '{value}' is not a number.");
    }

    /// <summary>
    /// The map of <paramref name="program"/>: the use (two "use" lines, code then RAM: region, bytes used, bytes, and the
    /// program memory's bytes a word; and "stack"), the files in link order, each file's section of each area, and the
    /// global symbols; for a person, and for <see cref="Parse"/>.
    /// </summary>
    public string Map(PdkLinkedProgram program, string name, string? target)
    {
        ArgumentNullException.ThrowIfNull(program);
        var text = new StringBuilder()
            .Append("; ").Append(name).Append(": linked by ChipSharp's Padauk linker (the toolchain \"padauk\")")
            .Append(target is null ? "" : $" for target '{target}'").Append(", ").Append(program.Core.Name).Append('\n')
            .Append("; ").Append(Text).Append("\n\n")
            .Append(CultureInfo.InvariantCulture, $"use {CodeRegion} {CodeUsed} {CodeSize} {CodeWordSize}\n")
            .Append(CultureInfo.InvariantCulture, $"use {DataRegion} {DataUsed} {DataSize}\n")
            .Append(CultureInfo.InvariantCulture, $"stack {Stack}\n\n")
            .Append("; the files, in link order\n");
        foreach (var file in program.Files)
        {
            text.Append("file ").Append(file).Append('\n');
        }

        text.Append("\n; each file's section of each area: program memory in words, RAM in bytes\n");
        foreach (var placement in program.Placements.Where(placement => placement.Size > 0))
        {
            text.Append(CultureInfo.InvariantCulture,
                $"area {placement.Area,-8} {(placement.IsCode ? "code" : "ram "),-4} 0x{placement.Start:x3} {placement.Size,5} {placement.File}\n");
        }

        text.Append("\n; the global symbols, by address\n");
        foreach (var symbol in program.Symbols.Values.OrderBy(symbol => symbol.Space).ThenBy(symbol => symbol.Address)
            .ThenBy(symbol => symbol.Name, StringComparer.Ordinal))
        {
            var space = symbol.Space switch
            {
                PdkSpace.Code => "code",
                PdkSpace.Ram => "ram ",
                _ => "abs ",
            };
            text.Append(CultureInfo.InvariantCulture, $"symbol {space} 0x{symbol.Address:x3} {symbol.Name} {symbol.File}\n");
        }

        return text.ToString();
    }
}

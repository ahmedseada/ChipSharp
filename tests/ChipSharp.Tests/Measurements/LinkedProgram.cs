using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Measurements;

/// <summary>A function of a linked program, from its first byte to the byte after its last; whether the code generator's output defines it.</summary>
internal sealed record MeasuredFunction(long Start, long End, string Name, bool DefinedByProgram);

/// <summary>
/// What a build linked, as the measurements read it from the files the build leaves in its work folder: the pieces (each
/// input section ld.lld's map lists, or each area of each module SDCC's map and objects give), the functions (from the
/// .elf's symbol table, or SDCC's map), and the symbols' addresses.
/// </summary>
internal sealed partial class LinkedProgram
{
    private readonly MeasuredFunction[] _functions;
    private readonly long[] _starts;

    private LinkedProgram(IReadOnlyList<LinkedPiece> pieces, IEnumerable<MeasuredFunction> functions,
        IReadOnlyDictionary<string, long> symbols)
    {
        Pieces = pieces;
        _functions = [.. functions.Where(f => f.End > f.Start).OrderBy(f => f.Start)];
        _starts = [.. _functions.Select(f => f.Start)];
        Symbols = symbols;
    }

    public IReadOnlyList<LinkedPiece> Pieces { get; }

    public IReadOnlyList<MeasuredFunction> Functions => _functions;

    /// <summary>The address of each named symbol (the first of a name); a Thumb function's without its low bit.</summary>
    public IReadOnlyDictionary<string, long> Symbols { get; }

    /// <summary>The function the address is in, or null.</summary>
    public MeasuredFunction? FunctionAt(long address)
    {
        var i = Array.BinarySearch(_starts, address);
        i = i >= 0 ? i : ~i - 1;
        return i >= 0 && address < _functions[i].End ? _functions[i] : null;
    }

    /// <summary>
    /// A program ld.lld linked (the Pico, the Uno, the ESP32-C5, the CH32V003): its map (&lt;name&gt;.map), its .elf and the
    /// LLVM IR the code generator wrote (whose defined functions are the program's own).
    /// </summary>
    public static LinkedProgram FromLld(string mapText, byte[] elf, string llvmIr)
    {
        var defined = DefinedFunctions(llvmIr);
        var (functions, symbols) = ElfSymbols(elf, defined);
        return new LinkedProgram(LldPieces(mapText), functions, symbols);
    }

    /// <summary>
    /// The input sections of ld.lld's map: each line of an input section ("...o:(.text.chipsharp_entry)") under an output
    /// section that is loaded (not .comment, .symtab, ...). The program's own are those of the object that has
    /// .text.chipsharp_entry, the function the code generator always writes; the rest are the runtime's.
    /// </summary>
    public static IReadOnlyList<LinkedPiece> LldPieces(string mapText)
    {
        ArgumentNullException.ThrowIfNull(mapText);
        var sections = new List<(string Object, string Section, long Size)>();
        var output = "";
        foreach (var line in mapText.Split('\n'))
        {
            var match = MapLine().Match(line.TrimEnd('\r'));
            if (!match.Success)
            {
                continue;
            }

            var (indent, text) = (match.Groups["indent"].Value.Length, match.Groups["text"].Value);
            if (indent == 0)
            {
                output = text;
            }
            else if (indent == 8 && InputSection().Match(text) is { Success: true } input && Loaded(output))
            {
                sections.Add((input.Groups["object"].Value, input.Groups["section"].Value,
                    long.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
            }
        }

        var program = sections.FirstOrDefault(s => s.Section == ".text.chipsharp_entry").Object;
        return [.. sections.Where(s => s.Size > 0).Select(s => new LinkedPiece(s.Section,
            s.Object == program ? PieceOrigin.Program : PieceOrigin.Runtime, KindOf(s.Section), s.Size))];
    }

    /// <summary>The kind of an input section, by its name; the vectors, boot2 and the app descriptor are code.</summary>
    public static PieceKind KindOf(string section) => section switch
    {
        _ when section.StartsWith(".text", StringComparison.Ordinal) => PieceKind.Code,
        _ when section.StartsWith(".rodata", StringComparison.Ordinal) || section.StartsWith(".srodata", StringComparison.Ordinal)
            || section.StartsWith(".progmem", StringComparison.Ordinal) => PieceKind.Constants,
        _ when section.StartsWith(".data", StringComparison.Ordinal) || section.StartsWith(".sdata", StringComparison.Ordinal) =>
            PieceKind.Data,
        _ when section.StartsWith(".bss", StringComparison.Ordinal) || section.StartsWith(".sbss", StringComparison.Ordinal)
            || section.StartsWith(".noinit", StringComparison.Ordinal) || section == "COMMON"
            || section == ".chipsharp_vm_stack" => PieceKind.Bss, // (an AVR's VM stack, last of .bss)
        _ => PieceKind.Code,
    };

    private static bool Loaded(string output) => !(output is ".comment" or ".symtab" or ".strtab" or ".shstrtab"
        || output.EndsWith(".attributes", StringComparison.Ordinal) || output.StartsWith(".debug", StringComparison.Ordinal)
        || output.StartsWith(".note", StringComparison.Ordinal));

    /// <summary>The functions LLVM IR defines (<c>define ... @name(</c>): the program's own, the library substitutes' included.</summary>
    public static IReadOnlySet<string> DefinedFunctions(string llvmIr) =>
        IrDefine().Matches(llvmIr).Select(m => m.Groups["quoted"].Success ? m.Groups["quoted"].Value : m.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The functions (STT_FUNC with a size) and the named symbols of a 32-bit little-endian .elf's symbol table; a
    /// Thumb function's address without its low bit.
    /// </summary>
    public static (List<MeasuredFunction> Functions, Dictionary<string, long> Symbols) ElfSymbols(byte[] elf,
        IReadOnlySet<string> defined)
    {
        ArgumentNullException.ThrowIfNull(elf);
        var functions = new List<MeasuredFunction>();
        var symbols = new Dictionary<string, long>(StringComparer.Ordinal);
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan(at));
        ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(elf.AsSpan(at));
        var thumb = U16(18) == 40; // EM_ARM
        var (headers, size, count) = ((int)U32(32), U16(46), U16(48));
        for (var i = 0; i < count; i++)
        {
            var header = headers + (i * size);
            if (U32(header + 4) != 2) // SHT_SYMTAB
            {
                continue;
            }

            var (offset, length, entry) = ((int)U32(header + 16), (int)U32(header + 20), (int)U32(header + 36));
            var strings = (int)U32(headers + ((int)U32(header + 24) * size) + 16);
            for (var at = offset + entry; at + 16 <= offset + length; at += entry)
            {
                var nameAt = strings + (int)U32(at);
                var end = Array.IndexOf(elf, (byte)0, nameAt);
                var name = Encoding.UTF8.GetString(elf, nameAt, end - nameAt);
                var (value, symbolSize, type) = ((long)U32(at + 4), (long)U32(at + 8), elf[at + 12] & 0xF);
                if (name.Length == 0 || name.StartsWith('$') || name.StartsWith(".L", StringComparison.Ordinal))
                {
                    continue;
                }

                if (type == 2 && thumb)
                {
                    value &= ~1L;
                }

                symbols.TryAdd(name, value);
                if (type == 2 && symbolSize > 0)
                {
                    functions.Add(new MeasuredFunction(value, value + symbolSize, name, defined.Contains(name)));
                }
            }
        }

        return (functions, symbols);
    }

    /// <summary>
    /// A program SDCC linked (the STM8S103): its map, the objects (.rel) the build compiled (<paramref name="objects"/>:
    /// the text of each, by its file name, e.g. stm8_startup.c.rel) and which of them are the modules the code generator
    /// wrote (<paramref name="programObjects"/>). The pieces are the areas of each object the map says the linker took
    /// ("module/AREA", e.g. stm8_startup.c/CODE: their sizes are the object's), and of the rest (SDCC's own library:
    /// "(SDCC's library)/AREA", the map's areas less the objects'). The program's functions are static, so its code is one
    /// function, "(program)": from where its chipsharp_entry is less the place its object gives it, for its CODE's size.
    /// </summary>
    public static LinkedProgram FromSdcc(string mapText, IReadOnlyDictionary<string, string> objects, IReadOnlySet<string> programObjects)
    {
        ArgumentNullException.ThrowIfNull(mapText);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(programObjects);
        var map = SdccMap.Parse(mapText);
        var linked = LinkedObjects(mapText, objects.Keys).ToDictionary(name => name, name => RelObject.Parse(objects[name]),
            StringComparer.Ordinal);
        var program = linked.Where(pair => programObjects.Contains(pair.Key)).ToDictionary(StringComparer.Ordinal);
        var pieces = new List<LinkedPiece>();
        // an area the map lists again on its next page counts once
        var areas = map.Areas.DistinctBy(area => (area.Name, area.Address, area.Size)).ToList();
        foreach (var area in areas.Where(area => !area.Absolute && SdccKind(area.Name) is not null))
        {
            var kind = SdccKind(area.Name)!.Value;
            var known = 0L;
            foreach (var (name, rel) in linked)
            {
                if (rel.Areas.GetValueOrDefault(area.Name) is > 0 and var size)
                {
                    pieces.Add(new LinkedPiece($"{name[..^".rel".Length]}/{area.Name}",
                        program.ContainsKey(name) ? PieceOrigin.Program : PieceOrigin.Runtime, kind, size));
                    known += size;
                }
            }

            if ((long)area.Size - known > 0)
            {
                pieces.Add(new LinkedPiece($"(SDCC's library)/{area.Name}", PieceOrigin.Runtime, kind, (long)area.Size - known));
            }
        }

        var objectsOfProgram = program;

        // the symbols of the code areas, each to the next one (or its area's end); the program's code as one function
        var symbols = new Dictionary<string, long>(StringComparer.Ordinal);
        var located = new List<(string Area, long Address, string Name, string Module)>();
        string? current = null;
        foreach (var line in mapText.Split('\n'))
        {
            if (SdccAreaLine().Match(line) is { Success: true } areaLine)
            {
                current = areaLine.Groups["name"].Value;
            }
            else if (current is not null && SdccSymbolLine().Match(line.TrimEnd('\r')) is { Success: true } symbol
                && symbol.Groups["name"].Value is ['_', ..] name)
            {
                var address = long.Parse(symbol.Groups["address"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                symbols.TryAdd(name[1..], address);
                if (current is "CODE" or "HOME" or "GSINIT" or "GSFINAL")
                {
                    located.Add((current, address, name[1..], symbol.Groups["module"].Value));
                }
            }
        }

        var programRanges = new List<(long Start, long End)>();
        foreach (var rel in objectsOfProgram.Values)
        {
            var known = rel.Definitions.Where(d => d.Area == "CODE" && symbols.ContainsKey(d.Name)).ToList();
            if (known.Count > 0 && rel.Areas.GetValueOrDefault("CODE") is > 0 and var codeSize)
            {
                var start = symbols[known[0].Name] - known[0].Offset;
                programRanges.Add((start, start + codeSize));
            }
        }

        bool InProgram(long address) => programRanges.Any(range => address >= range.Start && address < range.End);
        var functions = new List<MeasuredFunction>();
        foreach (var group in located.Distinct().Where(s => !InProgram(s.Address)).GroupBy(s => s.Area))
        {
            var area = areas.First(a => a.Name == group.Key);
            var sorted = group.OrderBy(s => s.Address).ToList();
            for (var i = 0; i < sorted.Count; i++)
            {
                var end = i + 1 < sorted.Count ? sorted[i + 1].Address : (long)area.End;
                end = programRanges.Where(r => r.Start > sorted[i].Address).Select(r => r.Start).Append(end).Min();
                functions.Add(new MeasuredFunction(sorted[i].Address, end, sorted[i].Name, false));
            }
        }

        functions.AddRange(programRanges.Select(range => new MeasuredFunction(range.Start, range.End, "(program)", true)));
        return new LinkedProgram(pieces, functions, symbols);
    }

    /// <summary>
    /// The objects of <paramref name="available"/> the map says the linker took: those its "Files Linked" lists
    /// ("stm8_startup.c.rel   [ stm8_startup ]"), and those of its "Libraries Linked" ("./Blink.lib   [ stm8_halt.c.rel ]",
    /// the name cut at 32 characters, "stm8s103f3_runtime_handlers.c.re"). SDCC's own (_divulong.rel) are not available.
    /// </summary>
    private static IEnumerable<string> LinkedObjects(string mapText, IEnumerable<string> available)
    {
        var names = available.ToList();
        var found = new HashSet<string>(StringComparer.Ordinal);
        var section = "";
        foreach (var line in mapText.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.StartsWith("Files Linked", StringComparison.Ordinal) || line.StartsWith("Libraries Linked", StringComparison.Ordinal))
            {
                section = line[..5];
                continue;
            }

            if (line.StartsWith("User Base", StringComparison.Ordinal))
            {
                section = "";
                continue;
            }

            var match = section switch
            {
                "Files" => LinkedFile().Match(line),
                "Libra" => LinkedLibraryObject().Match(line),
                _ => Match.Empty,
            };
            if (match.Success)
            {
                var name = match.Groups["name"].Value;
                var candidates = names.Where(n => n == name || (name.Length >= 30 && n.StartsWith(name, StringComparison.Ordinal))).ToList();
                if (candidates.Count == 1)
                {
                    found.Add(candidates[0]);
                }
            }
        }

        return found.Order(StringComparer.Ordinal);
    }

    /// <summary>The kind of an SDCC area; null for those that hold nothing of the program (the stack's marker, fixed addresses).</summary>
    private static PieceKind? SdccKind(string area) => area switch
    {
        "CODE" or "HOME" or "GSINIT" or "GSFINAL" => PieceKind.Code,
        "CONST" => PieceKind.Constants,
        "INITIALIZER" => PieceKind.Data,
        "DATA" or "INITIALIZED" or "OSEG" => PieceKind.Bss,
        _ => null,
    };

    /// <summary>An SDCC object (.rel, ASxxxx): the size of each area its module has, and where in its area each symbol it defines is.</summary>
    public sealed record RelObject(IReadOnlyDictionary<string, long> Areas, IReadOnlyList<(string Area, string Name, long Offset)> Definitions)
    {
        public static RelObject Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var radix = text.Length > 0 && text[0] == 'D' ? 10 : text.Length > 0 && text[0] == 'Q' ? 8 : 16;
            long Number(string digits) => Convert.ToInt64(digits, radix);
            var areas = new Dictionary<string, long>(StringComparer.Ordinal);
            var definitions = new List<(string, string, long)>();
            string? area = null;
            foreach (var line in text.Split('\n'))
            {
                if (RelArea().Match(line) is { Success: true } a)
                {
                    area = a.Groups["name"].Value;
                    areas[area] = areas.GetValueOrDefault(area) + Number(a.Groups["size"].Value);
                }
                else if (area is not null && RelSymbol().Match(line) is { Success: true } s && s.Groups["name"].Value is ['_', ..] name)
                {
                    definitions.Add((area, name[1..], Number(s.Groups["offset"].Value)));
                }
            }

            return new RelObject(areas, definitions);
        }
    }

    // "10000100 10000100       c0     4         C:\...\cache\5079...o:(.vectors)": VMA, LMA, size, alignment, then the
    // output section (no indent), an input section (8 more) or a symbol (16 more)
    [GeneratedRegex(@"^\s*[0-9a-f]+\s+[0-9a-f]+\s+(?<size>[0-9a-f]+)\s+\d+ (?<indent> *)(?<text>\S.*)$")]
    private static partial Regex MapLine();

    [GeneratedRegex(@"^(?<object>.+):\((?<section>[^)]+)\)$")]
    private static partial Regex InputSection();

    [GeneratedRegex(@"^define\b[^@\n]*@(?:""(?<quoted>[^""]+)""|(?<name>[-A-Za-z$._0-9]+))\(", RegexOptions.Multiline)]
    private static partial Regex IrDefine();

    // "CODE                                00008081    00000279 =         633. bytes (REL,CON)"
    [GeneratedRegex(@"^(?<name>[A-Za-z_][\w$.]*)\s+[0-9A-Fa-f]{4,8}\s+[0-9A-Fa-f]{4,8}\s+=\s+\d+\.\s+bytes")]
    private static partial Regex SdccAreaLine();

    // "     000080B0  _chipsharp_entry                   Stm8Blink"
    [GeneratedRegex(@"^\s+(?<address>[0-9A-Fa-f]{4,8})\s+(?<name>[A-Za-z_.$][\w.$]*)\s+(?<module>\S+)\s*$")]
    private static partial Regex SdccSymbolLine();

    // "stm8_startup.c.rel                        [ stm8_startup ]"
    [GeneratedRegex(@"^(?<name>\S+\.rel)\s+\[")]
    private static partial Regex LinkedFile();

    // "./Blink.lib                               [ stm8s103f3_runtime_core.c.rel ]"
    [GeneratedRegex(@"\[ (?<name>[^\]\s]+) \]")]
    private static partial Regex LinkedLibraryObject();

    // "A CODE size 25 flags 0 addr 0"
    [GeneratedRegex(@"^A (?<name>\S+) size (?<size>[0-9A-Fa-f]+) flags")]
    private static partial Regex RelArea();

    // "S _chipsharp_entry Def00001E"
    [GeneratedRegex(@"^S (?<name>\S+) Def(?<offset>[0-9A-Fa-f]+)")]
    private static partial Regex RelSymbol();
}

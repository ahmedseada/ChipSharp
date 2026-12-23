using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Isa.Padauk;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>An object for the linker, and whether it is a library file (<see cref="GeneratedFile.Library"/>).</summary>
public sealed record PdkLinkInput(PdkObject Object, bool Library = false);

/// <summary>
/// What the linker holds a program to: the target's program memory (in words) and RAM (in bytes), the RAM its variables
/// must leave the stack ("link.stack"), and the names its messages give (the program, the target). Without a size, the
/// core's own (1024, 2048 or 4096 words; 64, 128 or 256 bytes).
/// </summary>
public sealed record PdkLinkOptions
{
    public int? ProgramWords { get; init; }

    public int? RamBytes { get; init; }

    public int StackBytes { get; init; }

    public string Program { get; init; } = "The program";

    public string? Target { get; init; }

    /// <summary>The target's region names, for the messages and the memory report: "program" and "ram".</summary>
    public string CodeRegion { get; init; } = "program";

    public string DataRegion { get; init; } = "ram";
}

/// <summary>Where a symbol's address is: program memory (a word address), RAM (a byte address), or a plain number.</summary>
public enum PdkSpace : byte
{
    Absolute, Code, Ram,
}

/// <summary>A global symbol of a linked program: its address, where that is, and the file that defines it.</summary>
public sealed record PdkLinkedSymbol(string Name, int Address, PdkSpace Space, string File);

/// <summary>Where the linker put one file's section of an area: its first word (or byte) and its size.</summary>
public sealed record PdkPlacement(string Area, string File, int Start, int Size, bool IsCode)
{
    public int End => Start + Size;
}

/// <summary>A linked program (<see cref="PdkLinker.Link"/>): its image, where everything went, and how much it takes.</summary>
public sealed class PdkLinkedProgram
{
    internal PdkLinkedProgram(PdkCore core, ushort?[] image, IReadOnlyList<string> files, IReadOnlyList<PdkPlacement> placements,
        IReadOnlyDictionary<string, PdkLinkedSymbol> symbols, int dataEnd, int stackStart)
    {
        Core = core;
        Image = image;
        Files = files;
        Placements = placements;
        Symbols = symbols;
        DataEnd = dataEnd;
        StackStart = stackStart;
    }

    public PdkCore Core { get; }

    /// <summary>Each word of program memory up to the last the program fills; null where it puts nothing (word 1-15 after a short RESET).</summary>
    public IReadOnlyList<ushort?> Image { get; }

    /// <summary>The files linked, in link order: the program's first, then the runtime's, the library files the others use.</summary>
    public IReadOnlyList<string> Files { get; }

    public IReadOnlyList<PdkPlacement> Placements { get; }

    public IReadOnlyDictionary<string, PdkLinkedSymbol> Symbols { get; }

    /// <summary>The words of program memory the program takes, from word 0 (with the vectors) to its last.</summary>
    public int CodeEnd => Image.Count;

    /// <summary>The bytes of RAM the variables take, from address 0 (with p) to the last.</summary>
    public int DataEnd { get; }

    /// <summary>Where the stack starts, growing up: the first even address after the variables (<c>__cs_stack_start</c>).</summary>
    public int StackStart { get; }

    /// <summary>The runs of words the program fills, each with its first word's address, for the .ihx.</summary>
    public IEnumerable<(int Address, ushort[] Words)> Blocks()
    {
        for (var at = 0; at < Image.Count;)
        {
            if (Image[at] is null)
            {
                at++;
                continue;
            }

            var start = at;
            while (at < Image.Count && Image[at] is not null)
            {
                at++;
            }

            yield return (start, [.. Image.Skip(start).Take(at - start).Select(word => word!.Value)]);
        }
    }
}

/// <summary>
/// ChipSharp's own Padauk linker: the objects of a build (<see cref="PdkAssembler"/>) into one image, in the layout
/// docs/contributing/padauk-backend.md ("The linker's layout") fixes.
/// <list type="bullet">
/// <item>Program memory, in words: RESET at word 0 (at most 16 words); at word 0x10, the interrupt vector, INTHEAD, every
/// file's INTSRC in link order and INTTAIL, or a single reti when no file has any; then GSINIT, GSFINAL, CODE and CONST,
/// each area's sections in link order. Words 1-15 after a short RESET are left out of the image, as SDCC's linker leaves
/// them (its .ihx for an interrupt-free pdk14 program has nothing between its start-up's words and word 0x10).</item>
/// <item>RAM, in bytes: PREG at 0 (p, 2 bytes), DATA from 2, its sections in link order (one that has .even at an even
/// address), and the stack after them from the first even address to the end of RAM, growing up:
/// <see cref="StackStartSymbol"/>; <see cref="RamEndSymbol"/> is the first address past RAM.</item>
/// <item>Link order is the order of the inputs, the program's file first; a library file is linked only when it defines
/// a symbol a linked file uses (as SDCC's linker takes a library's member), so a program carries only the runtime it
/// calls. A symbol no file defines, or that two define, is an error.</item>
/// <item>Each operand the linker fills in must reach its symbol on the core: goto and call 10, 11 or 12 bits (1024, 2048,
/// 4096 words), a byte instruction's RAM address 6, 7 or 8 bits, a bit instruction's 4, 6 or 7, a 16-bit one's even
/// (<see cref="PdkCore.OperandLimit"/>), a constant a byte.</item>
/// </list>
/// </summary>
public sealed class PdkLinker
{
    /// <summary>The symbol the linker defines where the stack starts, which the start-up writes to sp.</summary>
    public const string StackStartSymbol = "__cs_stack_start";

    /// <summary>
    /// The symbol the linker defines at the first address past the chip's RAM (the target's RAM, else the core's), which
    /// the start-up clears RAM up to.
    /// </summary>
    public const string RamEndSymbol = "__cs_ram_end";

    /// <summary>
    /// The symbol the linker defines at GSINIT's first word (GSFINAL's when no file has GSINIT), which RESET jumps to: the
    /// program's file is linked first, so its GSINIT (the fields' starting values) comes before the start-up's, and no
    /// file can label the area's first word.
    /// </summary>
    public const string StartUpSymbol = "__cs_gsinit";

    /// <summary>The file the linker's own symbols say they come from.</summary>
    private const string LinkerFile = "(the linker)";

    /// <summary>The words before the interrupt vector, which RESET must fit in.</summary>
    public const int InterruptVector = 0x10;

    /// <summary>p's bytes at address 0, where DATA starts after.</summary>
    public const int PseudoRegisterBytes = 2;

    /// <summary>The areas of the interrupt's code, at the vector, in their order: every file's INTSRC between the others.</summary>
    public static IReadOnlyList<string> InterruptAreas { get; } = ["INTHEAD", "INTSRC", "INTTAIL"];

    /// <summary>The areas after the interrupt's, in their order: the start-up's steps, then everything else.</summary>
    public static IReadOnlyList<string> AfterInterruptAreas { get; } = ["GSINIT", "GSFINAL", "CODE", "CONST"];

    private const string ResetArea = "RESET";

    private const int MaximumErrors = 30;

    public PdkLinker(PdkCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        Core = core;
    }

    public PdkCore Core { get; }

    /// <summary>The program of <paramref name="inputs"/>, in their order.</summary>
    /// <exception cref="ChipSharpException">
    /// A symbol is undefined or defined twice, an area is not one the layout has, the program does not fit, or an operand
    /// does not reach its symbol: every such mistake, each saying where.
    /// </exception>
    public PdkLinkedProgram Link(IReadOnlyList<PdkLinkInput> inputs, PdkLinkOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        options ??= new PdkLinkOptions();
        if (inputs.FirstOrDefault(input => input.Object.Core != Core) is { } other)
        {
            throw new ChipSharpException($"{other.Object.FileName} was assembled for the {other.Object.Core.Name} core, not the " +
                $"{Core.Name} this program is linked for.");
        }

        var linked = Select(inputs);
        var errors = new List<string>();

        // program memory
        var placements = new List<PdkPlacement>();
        var starts = new Dictionary<(int Object, int Section), int>();
        foreach (var (obj, i) in linked.Select((obj, i) => (obj, i)))
        {
            foreach (var section in obj.Sections.Where(section => section.IsCode && section.Size > 0
                && section.Area != ResetArea && !InterruptAreas.Contains(section.Area) && !AfterInterruptAreas.Contains(section.Area)))
            {
                errors.Add($"{obj.FileName}: the area {section.Area} is not one the linker places: program memory has " +
                    $"{string.Join(", ", new[] { ResetArea }.Concat(InterruptAreas).Concat(AfterInterruptAreas))}, RAM " +
                    $"{string.Join(" and ", PdkAssembler.RamAreas)}.");
            }
        }

        int Place(string area, int at)
        {
            for (var i = 0; i < linked.Count; i++)
            {
                for (var s = 0; s < linked[i].Sections.Count; s++)
                {
                    var section = linked[i].Sections[s];
                    if (section.Area != area)
                    {
                        continue;
                    }

                    at = (at + section.Alignment - 1) / section.Alignment * section.Alignment;
                    starts[(i, s)] = at;
                    placements.Add(new PdkPlacement(area, linked[i].FileName, at, section.Size, section.IsCode));
                    at += section.Size;
                }
            }

            return at;
        }

        var resetEnd = Place(ResetArea, 0);
        if (resetEnd > InterruptVector)
        {
            errors.Add($"RESET has {resetEnd} words ({Where(placements, ResetArea)}): at most {InterruptVector} fit before " +
                $"the interrupt vector at word 0x{InterruptVector:x2}.");
        }

        var interruptEnd = InterruptAreas.Aggregate(InterruptVector, (at, area) => Place(area, at));
        var reti = interruptEnd == InterruptVector;
        // GSINIT's first word (GSFINAL's when no file has GSINIT: they start at the same word), which RESET jumps to
        var gsinit = reti ? InterruptVector + 1 : interruptEnd;
        var codeEnd = AfterInterruptAreas.Aggregate(gsinit, (at, area) => Place(area, at));
        if (codeEnd == InterruptVector + 1 && resetEnd == 0)
        {
            codeEnd = 0; // nothing at all: no vector either
            reti = false;
        }

        // RAM
        var pregEnd = Place("PREG", 0);
        if (pregEnd > PseudoRegisterBytes)
        {
            errors.Add($"PREG has {pregEnd} bytes ({Where(placements, "PREG")}): it is p, {PseudoRegisterBytes} bytes at " +
                "address 0.");
        }

        var dataEnd = Place("DATA", PseudoRegisterBytes);
        var hasRam = placements.Any(placement => !placement.IsCode && placement.Size > 0);
        var stackStart = (dataEnd + 1) & ~1;

        // the symbols
        var symbols = new Dictionary<string, PdkLinkedSymbol>(StringComparer.Ordinal);
        var sources = new Dictionary<string, PdkSource>(StringComparer.Ordinal);
        void Add(PdkLinkedSymbol symbol, PdkSource source)
        {
            if (sources.TryGetValue(symbol.Name, out var first))
            {
                errors.Add($"{symbol.Name} is defined twice: at {first} and at {source}.");
                return;
            }

            symbols[symbol.Name] = symbol;
            sources[symbol.Name] = source;
        }

        for (var i = 0; i < linked.Count; i++)
        {
            foreach (var export in linked[i].Exports)
            {
                if (export.Section < 0)
                {
                    Add(new PdkLinkedSymbol(export.Name, export.Value, PdkSpace.Absolute, linked[i].FileName), export.Source);
                }
                else
                {
                    var section = linked[i].Sections[export.Section];
                    Add(new PdkLinkedSymbol(export.Name, Start(starts, i, export.Section) + export.Value,
                        section.IsCode ? PdkSpace.Code : PdkSpace.Ram, linked[i].FileName), export.Source);
                }
            }
        }

        Add(new PdkLinkedSymbol(StackStartSymbol, stackStart, PdkSpace.Ram, LinkerFile), new PdkSource(LinkerFile, 0));
        Add(new PdkLinkedSymbol(RamEndSymbol, options.RamBytes ?? Core.RamBytes, PdkSpace.Absolute, LinkerFile),
            new PdkSource(LinkerFile, 0));
        Add(new PdkLinkedSymbol(StartUpSymbol, gsinit, PdkSpace.Code, LinkerFile), new PdkSource(LinkerFile, 0));

        var undefined = linked.SelectMany(obj => obj.Sections.SelectMany(section => section.Relocations))
            .Where(relocation => relocation.Symbol is { } name && !symbols.ContainsKey(name))
            .GroupBy(relocation => relocation.Symbol!, StringComparer.Ordinal);
        foreach (var group in undefined)
        {
            errors.Add($"{group.Key} is not defined by any file of the build; used at " +
                $"{string.Join(", ", group.Select(relocation => relocation.Source.ToString()).Distinct().Take(5))}.");
        }

        Throw(errors);

        // does it fit?
        var programWords = options.ProgramWords ?? Core.ProgramWords;
        var ramBytes = options.RamBytes ?? Core.RamBytes;
        var used = hasRam ? dataEnd : 0;
        if (Overflow(codeEnd, used, programWords, ramBytes, options, symbols, placements) is { } overflow)
        {
            throw new ChipSharpException(overflow);
        }

        // the image, the operands filled in
        var image = new ushort?[codeEnd];
        if (reti)
        {
            image[InterruptVector] = Core.Encode(PdkOp.Reti);
        }

        for (var i = 0; i < linked.Count; i++)
        {
            for (var s = 0; s < linked[i].Sections.Count; s++)
            {
                var section = linked[i].Sections[s];
                if (!section.IsCode || section.Size == 0)
                {
                    continue;
                }

                var start = Start(starts, i, s);
                for (var w = 0; w < section.Words.Count; w++)
                {
                    image[start + w] = section.Words[w];
                }

                foreach (var relocation in section.Relocations)
                {
                    try
                    {
                        var (address, space) = relocation.Symbol is { } name
                            ? (symbols[name].Address + relocation.Addend, symbols[name].Space)
                            : (Start(starts, i, relocation.Section) + relocation.Addend,
                                linked[i].Sections[relocation.Section].IsCode ? PdkSpace.Code : PdkSpace.Ram);
                        image[start + relocation.Offset] = Core.Encode(relocation.Op,
                            Field(relocation, address, space, relocation.Operand), relocation.Bit);
                    }
                    catch (PdkSyntaxException e)
                    {
                        errors.Add($"{relocation.Source}: {e.Message}");
                    }
                }
            }
        }

        Throw(errors);
        return new PdkLinkedProgram(Core, image, [.. linked.Select(obj => obj.FileName)], placements, symbols, used, stackStart);
    }

    /// <summary>
    /// The files linked: every file that is not a library's, then, while a linked file uses a symbol none defines, the
    /// first library file that defines it; in the order of the inputs.
    /// </summary>
    private static List<PdkObject> Select(IReadOnlyList<PdkLinkInput> inputs)
    {
        var taken = inputs.Select(input => !input.Library).ToArray();
        var defined = new HashSet<string>(inputs.Where(input => !input.Library)
            .SelectMany(input => input.Object.Exports.Select(export => export.Name)), StringComparer.Ordinal);
        var wanted = new Queue<string>(inputs.Where(input => !input.Library).SelectMany(input => input.Object.Uses));
        while (wanted.TryDequeue(out var name))
        {
            if (defined.Contains(name))
            {
                continue;
            }

            var library = -1;
            for (var i = 0; i < inputs.Count; i++)
            {
                if (!taken[i] && inputs[i].Object.Exports.Any(export => export.Name == name))
                {
                    library = i;
                    break;
                }
            }

            if (library < 0)
            {
                continue; // nobody defines it: the error comes with the others
            }

            taken[library] = true;
            foreach (var export in inputs[library].Object.Exports)
            {
                defined.Add(export.Name);
            }

            foreach (var use in inputs[library].Object.Uses)
            {
                wanted.Enqueue(use);
            }
        }

        return [.. inputs.Where((_, i) => taken[i]).Select(input => input.Object)];
    }

    private static int Start(Dictionary<(int Object, int Section), int> starts, int obj, int section) =>
        starts.TryGetValue((obj, section), out var start) ? start : 0;

    private static string Where(List<PdkPlacement> placements, string area) =>
        string.Join(", ", placements.Where(placement => placement.Area == area && placement.Size > 0)
            .Select(placement => $"{placement.File} {placement.Size}"));

    private static void Throw(List<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new ChipSharpException(string.Join('\n', errors.Take(MaximumErrors)) +
                (errors.Count > MaximumErrors ? $"\n... and {errors.Count - MaximumErrors} more" : ""));
        }
    }

    /// <summary>A symbol's address in an operand's field: it must be where the operand reaches, on the core.</summary>
    private int Field(PdkRelocation relocation, int address, PdkSpace space, string what)
    {
        var kind = Core.OperandOf(relocation.Op);
        var limit = Core.OperandLimit(relocation.Op);
        var mnemonic = PdkCore.Mnemonic(relocation.Op);
        string Hex(int value) => "0x" + value.ToString(value < 0x100 ? "x2" : "x3", CultureInfo.InvariantCulture);

        if (kind == PdkOperand.Constant)
        {
            var value = relocation.Select switch
            {
                PdkSelect.Low => address & 0xff,
                PdkSelect.High => (address >> 8) & 0xff,
                _ => address,
            };
            return value is >= -128 and <= 255
                ? value & 0xff
                : throw new PdkSyntaxException($"{mnemonic}: {what} is {Hex(address)}, which does not fit in a byte: take " +
                    $"#<{what} or #>{what}");
        }

        if (kind == PdkOperand.Address)
        {
            return space == PdkSpace.Ram
                ? throw new PdkSyntaxException($"{mnemonic}: {what} is in RAM, not program memory")
                : address >= 0 && address < limit
                    ? address
                    : throw new PdkSyntaxException($"{mnemonic} {what}: word {Hex(address)} is past the {limit} words the " +
                        $"{Core.Name}'s goto and call reach ({Core.Number - 3} bits)");
        }

        if (space == PdkSpace.Code)
        {
            throw new PdkSyntaxException($"{mnemonic}: {what} is in program memory, not RAM");
        }

        return kind == PdkOperand.WordMemory && (address & 1) != 0
            ? throw new PdkSyntaxException($"{mnemonic} takes an even RAM address (a 16-bit cell): {what} is at {Hex(address)}")
            : address >= 0 && address < limit
                ? address
                : throw new PdkSyntaxException($"{mnemonic}: {what} is at RAM address {Hex(address)}, past what it reaches on " +
                    $"the {Core.Name}, 0x00-{Hex(limit - 1)}");
    }

    /// <summary>
    /// "Blink does not fit in target 'pfs154-bare': its code and constants need 2100 words of program memory, 84 words more
    /// than the target's 2016 words. The biggest functions: _main (812 words), ... Make the program smaller, or build it
    /// for a chip with more memory." (the words of SDCC's toolchain, SdccMemoryOverflow); null when it fits.
    /// </summary>
    private static string? Overflow(int codeEnd, int dataEnd, int programWords, int ramBytes, PdkLinkOptions options,
        Dictionary<string, PdkLinkedSymbol> symbols, List<PdkPlacement> placements)
    {
        var needs = new List<string>();
        var biggest = "";
        if (codeEnd > programWords)
        {
            needs.Add($"its code and constants need {Words(codeEnd)} of {RegionName(options.CodeRegion)}, " +
                $"{Words(codeEnd - programWords)} more than the target's {Words(programWords)}");
            biggest = Biggest("functions", PdkSpace.Code, symbols, placements, Words);
        }

        var needed = dataEnd + options.StackBytes;
        if (needed > ramBytes)
        {
            var over = needed - ramBytes;
            var ram = MemorySize.RegionName(options.DataRegion);
            needs.Add(options.StackBytes == 0
                ? $"its variables need {Bytes(needed)} of {ram}, {Bytes(over)} more than the target's {Bytes(ramBytes)}"
                : $"its variables ({Bytes(dataEnd)}) and the stack ({Bytes(options.StackBytes)}, link.stack) need " +
                  $"{Bytes(needed)} of {ram}, {Bytes(over)} more than the target's {Bytes(ramBytes)}");
            biggest += Biggest("variables", PdkSpace.Ram, symbols, placements, Bytes);
        }

        return needs.Count == 0
            ? null
            : $"{options.Program} does not fit in {(options.Target is null ? "its core" : $"target '{options.Target}'")}: " +
              $"{string.Join("; ", needs)}. {biggest}Make the program smaller, or build it for a chip with more memory.";
    }

    private static string RegionName(string name) =>
        string.Equals(name, "program", StringComparison.OrdinalIgnoreCase) ? "program memory" : MemorySize.RegionName(name);

    private static string Words(int words) => MemorySize.Text((ulong)words * 2, 2);

    private static string Bytes(int bytes) => MemorySize.Text((ulong)bytes);

    /// <summary>
    /// "The biggest functions: _main (812 words), _foo (300 words). ": the three biggest global symbols of program memory
    /// (or RAM), each up to the next symbol or the end of its file's section; when the global symbols hold less than half
    /// of what is used (a program whose functions have local labels), the three biggest sections instead: "The biggest
    /// parts: Blink.s's CODE (812 words). ".
    /// </summary>
    private static string Biggest(string what, PdkSpace space, Dictionary<string, PdkLinkedSymbol> symbols,
        List<PdkPlacement> placements, Func<int, string> size)
    {
        var sections = placements.Where(placement => placement.IsCode == (space == PdkSpace.Code) && placement.Size > 0).ToList();
        // the files' own symbols: the linker's (where the start-up steps begin, where the stack starts) are no function
        var sorted = symbols.Values.Where(symbol => symbol.Space == space && symbol.File != LinkerFile)
            .OrderBy(symbol => symbol.Address).ToList();
        var sizes = sorted.Select((symbol, i) =>
        {
            var end = sections.Where(placement => placement.Start <= symbol.Address && symbol.Address < placement.End)
                .Select(placement => placement.End).DefaultIfEmpty(symbol.Address).First();
            var next = i + 1 < sorted.Count ? Math.Min(sorted[i + 1].Address, end) : end;
            return (symbol.Name, Size: next - symbol.Address);
        }).Where(entry => entry.Size > 0).OrderByDescending(entry => entry.Size).ToList();
        var used = sections.Sum(placement => placement.Size);
        if (sizes.Sum(entry => entry.Size) * 2 < used)
        {
            what = "parts";
            sizes = [.. sections.OrderByDescending(placement => placement.Size)
                .Select(placement => ($"{placement.File}'s {placement.Area}", placement.Size))];
        }

        return sizes.Count == 0
            ? ""
            : $"The biggest {what}: {string.Join(", ", sizes.Take(3).Select(entry => $"{entry.Name} ({size(entry.Size)})"))}. ";
    }
}

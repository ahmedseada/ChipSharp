using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;
using ChipSharp.Isa.Padauk;

namespace ChipSharp.Toolchain.Padauk;

/// <summary>Settings of the toolchain "padauk".</summary>
public sealed record PadaukToolchainOptions
{
    /// <summary>The folder the .ihx and its map go to; a new folder under the temp folder when null.</summary>
    public string? OutputFolder { get; init; }

    /// <summary>The program's name, e.g. "Blink" (Blink.ihx); the first .s file's name when null.</summary>
    public string? ProgramName { get; init; }
}

/// <summary>
/// The toolchain "padauk": ChipSharp's own assembler and linker for the Padauk chips, without SDCC
/// (docs/contributing/padauk-backend.md). Every .s file of the build (the program's, which the code generator "padauk"
/// writes, and the runtime's) is assembled for the target's core (<see cref="CoreOf"/>: its "pdk.core") by
/// <see cref="PdkAssembler"/>, the other files (the include files the runtime writes, padauk_io.inc and the others) being
/// what <c>.include</c> may name; <see cref="PdkLinker"/> links them, the files in the build's order (the program's
/// first), a file marked <see cref="GeneratedFile.Library"/> only when a linked file uses one of its symbols. Out come:
/// <list type="bullet">
/// <item>&lt;name&gt;.ihx, the image: Intel HEX with word n in bytes 2n (low) and 2n + 1 (high), as SDCC's .ihx and the
/// Easy PDK programmer have it, and as the "hex" image format reads and writes it again;</item>
/// <item>&lt;name&gt;.pdkmap, the map (<see cref="PadaukMemoryUse"/>): how much of the target's memory the program takes
/// ("program 89 words of 2016 words (4.4%), RAM 14 bytes of 128 bytes (stack 48 bytes reserved)"), where each area
/// went and the global symbols.</item>
/// </list>
/// The target's "link.code" names its program memory (counted in words of 2 bytes of the .ihx, "wordSize" 2), "link.data"
/// its RAM, "link.stack" the RAM the variables must leave the stack; a program that does not fit fails with how much it
/// needs, as SDCC's toolchain says it. A C file in the build is an error: only SDCC compiles C.
/// </summary>
public sealed class PadaukToolchain : IToolchain
{
    private static readonly HashSet<string> AssemblySources = new(StringComparer.OrdinalIgnoreCase) { ".s" };
    private static readonly HashSet<string> CSources = new(StringComparer.OrdinalIgnoreCase) { ".c" };

    public PadaukToolchain(PadaukToolchainOptions? options = null)
    {
        Options = options ?? new PadaukToolchainOptions();
    }

    public string Name => "padauk";

    public PadaukToolchainOptions Options { get; }

    public LinkedBinary Build(GeneratedCode code, TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(target);

        CheckFileNames(code.Files);
        if (code.Files.FirstOrDefault(file => CSources.Contains(Path.GetExtension(file.FileName))) is { } c)
        {
            throw new ChipSharpException($"The toolchain \"padauk\" assembles .s files, and the build has a C file, " +
                $"'{c.FileName}', which only SDCC compiles: build with the toolchain \"sdcc\" (--backend sdcc), or give the " +
                "runtime's assembly in its place.");
        }

        var sources = code.Files.Where(file => AssemblySources.Contains(Path.GetExtension(file.FileName))).ToList();
        if (sources.Count == 0)
        {
            throw new ChipSharpException("There is nothing to assemble: the generated code has no .s file.");
        }

        var core = CoreOf(target);
        var memory = PadaukMemory.Read(target, core);
        var name = (Options.ProgramName ?? Path.GetFileNameWithoutExtension(sources[0].FileName)).Replace(' ', '_');
        var texts = code.Files.ToDictionary(file => file.FileName, file => file.Content, StringComparer.OrdinalIgnoreCase);
        var assembler = new PdkAssembler(core, include => texts.GetValueOrDefault(include));

        // every file's mistakes, not the first file's only
        var inputs = new List<PdkLinkInput>();
        var errors = new List<string>();
        foreach (var source in sources)
        {
            try
            {
                inputs.Add(new PdkLinkInput(assembler.Assemble(source.FileName, source.Content), source.Library));
            }
            catch (ChipSharpException e)
            {
                errors.Add(e.Message);
            }
        }

        if (errors.Count > 0)
        {
            throw new ChipSharpException(string.Join('\n', errors));
        }

        // the variables checked by the linker, then the stack by its bound: without recursion (which the own back end
        // refuses) the stack's deepest point is known from the words (PdkStackBound), so the build checks it and reports
        // it, where SDCC's route keeps "link.stack" and a check that runs
        var program = new PdkLinker(core).Link(inputs, new PdkLinkOptions
        {
            ProgramWords = memory.ProgramWords,
            RamBytes = memory.RamBytes,
            Program = name,
            Target = target.Name,
            CodeRegion = memory.CodeRegion,
            DataRegion = memory.DataRegion,
        });
        var stack = PdkStackBound.Of(core, program.Image, memory.ProgramWords).Total;
        if (program.StackStart + stack > memory.RamBytes)
        {
            var needed = program.StackStart + stack;
            throw new ChipSharpException(
                $"{name} does not fit in target '{target.Name}': its variables ({MemorySize.Text((ulong)program.DataEnd)}) " +
                $"and the stack ({MemorySize.Text((ulong)stack)} at its deepest, the build's bound) need " +
                $"{MemorySize.Text((ulong)needed)} of {MemorySize.RegionName(memory.DataRegion)}, " +
                $"{MemorySize.Text((ulong)(needed - memory.RamBytes))} more than the target's " +
                $"{MemorySize.Text((ulong)memory.RamBytes)}. Make the program smaller (fewer calls inside calls, fewer " +
                "variables), or build it for a chip with more RAM.");
        }

        var use = new PadaukMemoryUse(memory.CodeRegion, (ulong)program.CodeEnd * 2, (ulong)memory.ProgramWords * 2, 2,
            memory.DataRegion, (ulong)program.DataEnd, (ulong)memory.RamBytes, (ulong)stack);

        var folder = Path.GetFullPath(Options.OutputFolder ?? Path.Combine(Path.GetTempPath(), "chipsharp", Path.GetRandomFileName()));
        var ihx = Path.Combine(folder, name + ".ihx");
        var map = Path.ChangeExtension(ihx, PadaukMemoryUse.MapExtension);
        try
        {
            Directory.CreateDirectory(folder);
            using (var stream = File.Create(ihx))
            {
                IntelHexImageFormat.Write(Blocks(program), 0, stream);
            }

            File.WriteAllText(map, use.Map(program, name, target.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChipSharpException($"Cannot write the program to '{folder}': {e.Message}", e);
        }

        return new LinkedBinary(ihx) { Companions = [map] };
    }

    /// <summary>The .ihx's blocks: word n in bytes 2n (low) and 2n + 1 (high).</summary>
    public static IEnumerable<(uint Address, byte[] Data)> Blocks(PdkLinkedProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        return program.Blocks().Select(block => ((uint)block.Address * 2,
            block.Words.SelectMany(word => new[] { (byte)word, (byte)(word >> 8) }).ToArray()));
    }

    /// <summary>
    /// The core of <paramref name="target"/>: its architecture's "pdk.core" (targets/arch/pdk13.json, pdk14.json,
    /// pdk15.json), whose "ioSpace", "programWords" and "ramBytes", when given, must be the core's.
    /// </summary>
    /// <exception cref="ChipSharpException">The target has no Padauk core, or one that is not 13, 14 or 15.</exception>
    public static PdkCore CoreOf(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var number = target.Setting("pdk.core");
        var core = PdkCore.All.FirstOrDefault(core => core.Number.ToString(CultureInfo.InvariantCulture) == number)
            ?? throw new ChipSharpException($"Target '{target.Name}': the toolchain \"padauk\" needs its core, \"pdk\": " +
                "{ \"core\": 13, 14 or 15 }, which targets/arch/pdk13.json, pdk14.json and pdk15.json give.");
        foreach (var (key, value) in new[] { ("ioSpace", core.IoSpace), ("programWords", core.ProgramWords), ("ramBytes", core.RamBytes) })
        {
            if (target.Setting($"pdk.{key}") is { } given && given != value.ToString(CultureInfo.InvariantCulture))
            {
                throw new ChipSharpException($"Target '{target.Name}': its \"pdk.{key}\" is {given}, but the {core.Name} " +
                    $"core's is {value}.");
            }
        }

        return core;
    }

    private static void CheckFileNames(IReadOnlyList<GeneratedFile> files)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file.FileName) || file.FileName.Trim('.').Length == 0
                || file.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file.FileName.Contains('/', StringComparison.Ordinal)
                || file.FileName.Contains('\\', StringComparison.Ordinal))
            {
                throw new ChipSharpException($"Generated file name '{file.FileName}' is not a plain file name (no folders allowed).");
            }

            if (!names.Add(file.FileName))
            {
                throw new ChipSharpException(
                    $"Two generated files are named '{file.FileName}'; every file of a build needs its own name.");
            }
        }
    }
}

/// <summary>
/// The target's memory as the "padauk" toolchain links for it: the program memory "link.code" names (from word 0, in
/// words of 2 bytes of the .ihx: "memory.&lt;region&gt;.wordSize" 2), the RAM "link.data" names (from address 0), and
/// "link.stack"; each within the core's reach.
/// </summary>
internal sealed record PadaukMemory(string CodeRegion, int ProgramWords, string DataRegion, int RamBytes, int StackBytes)
{
    public static PadaukMemory Read(TargetDescription target, PdkCore core)
    {
        ChipSharpException Error(string message) => new($"Target '{target.Name}': {message}");
        if (!target.IsComplete)
        {
            throw Error($"it is incomplete; still missing: {string.Join(", ", target.MissingValues)}.");
        }

        (string Name, MemoryRegion Region) Region(string key, string example)
        {
            var name = target.Setting($"link.{key}")
                ?? throw Error($"'link.{key}' must name a memory region, e.g. \"{example}\".");
            return target.Memory.TryGetValue(name, out var region)
                ? (name, region)
                : throw Error($"'link.{key}' is \"{name}\", but the target has no memory region of that name" +
                    (target.Memory.Count == 0 ? "." : $" (it has: {string.Join(", ", target.Memory.Keys)})."));
        }

        var (codeName, code) = Region("code", "program");
        var (dataName, data) = Region("data", "ram");
        var wordSize = target.Setting($"memory.{codeName}.wordSize") ?? "2";
        if (wordSize != "2" || code.Origin != 0 || code.Size % 2 != 0)
        {
            throw Error($"its program memory ('{codeName}') must start at 0 and be counted in words of 2 bytes of the .ihx " +
                $"(\"wordSize\": 2), not origin 0x{code.Origin:x}, {code.Size} bytes, word size {wordSize}.");
        }

        if (data.Origin != 0)
        {
            throw Error($"its RAM ('{dataName}') must start at 0, not 0x{data.Origin:x}.");
        }

        var words = (int)(code.Size / 2);
        var bytes = (int)data.Size;
        if (words > core.ProgramWords || bytes > core.RamBytes)
        {
            throw Error($"{words} words of program memory and {bytes} bytes of RAM, more than the {core.Name} core reaches " +
                $"({core.ProgramWords} words, {core.RamBytes} bytes).");
        }

        var stack = (int)(target.StackSize ?? 0);
        return stack < bytes
            ? new PadaukMemory(codeName, words, dataName, bytes, stack)
            : throw Error($"'link.stack' is {MemorySize.Text((ulong)stack)}, which leaves nothing of the " +
                $"{MemorySize.Text((ulong)bytes)} of {dataName} for the variables.");
    }
}

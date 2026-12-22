using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The bytes a program puts into the flash, as blocks of consecutive addresses in address order: from the .elf the build
/// writes (every allocated section with bytes in the file, at its load address: .data's starting values where they are in
/// flash, as llvm-objcopy and the image formats take them), from an Intel HEX file, or from a .bin, which is written at the
/// flash's origin. Every byte must be in the flash.
/// </summary>
internal sealed class FlashImage
{
    private FlashImage(IReadOnlyList<(uint Address, byte[] Data)> blocks) => Blocks = blocks;

    /// <summary>The blocks, in address order, none overlapping another.</summary>
    public IReadOnlyList<(uint Address, byte[] Data)> Blocks { get; }

    /// <summary>How many bytes the program has.</summary>
    public int Size => Blocks.Sum(block => block.Data.Length);

    /// <summary>
    /// The program in <paramref name="path"/> for <paramref name="target"/>'s flash (<paramref name="settings"/>): a .bin by
    /// its extension, Intel HEX by its first character, else an Arm .elf. Fails with a <see cref="ChipSharpException"/>
    /// that says what is wrong: no bytes, two parts at the same address, bytes outside the flash. Messages name the flasher
    /// <paramref name="flasher"/> ("stlink", "cmsis-dap").
    /// </summary>
    public static FlashImage Read(string path, TargetDescription target, StLinkSettings settings,
        string flasher = StLinkFlasher.FlasherName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(settings);

        var name = Path.GetFileName(path);
        List<(uint Address, byte[] Data)> blocks;
        if (Path.GetExtension(path).Equals(".bin", StringComparison.OrdinalIgnoreCase))
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ChipSharpException($"Cannot read the program '{path}': {e.Message}", e);
            }

            blocks = [((uint)settings.Flash.Origin, bytes)];
        }
        else if (IntelHexFile.IsIntelHex(path))
        {
            blocks = [.. IntelHexFile.Read(path).Blocks];
        }
        else
        {
            var elf = ElfFile.Read(path);
            if (elf.Machine != 40)
            {
                throw new ChipSharpException($"'{name}' is not a program for an Arm chip (its ELF machine is {elf.Machine}, not " +
                    $"Arm's 40): give {flasher} the .elf chipsharp build -t {target.Name} wrote.");
            }

            blocks = [.. elf.Sections.Where(section => section.IsAllocated && !section.NoBits && section.Data.Length > 0)
                .Select(section => (section.LoadAddress, section.Data))];
        }

        blocks = [.. blocks.Where(block => block.Data.Length > 0).OrderBy(block => block.Address)];
        if (blocks.Count == 0)
        {
            throw new ChipSharpException($"'{name}' has no bytes to write into the flash.");
        }

        for (var i = 1; i < blocks.Count; i++)
        {
            if ((ulong)blocks[i - 1].Address + (ulong)blocks[i - 1].Data.Length > blocks[i].Address)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"'{name}' puts two different things at address {blocks[i].Address}: give {flasher} the .elf (or .hex) " +
                    $"chipsharp build -t {target.Name} wrote."));
            }
        }

        var flash = settings.Flash;
        foreach (var (address, data) in blocks)
        {
            var end = (ulong)address + (ulong)data.Length;
            if (address >= flash.Origin && end <= flash.End)
            {
                continue;
            }

            var region = target.Memory.FirstOrDefault(entry => address >= entry.Value.Origin && address < entry.Value.End);
            var where = region.Key is { } other && other != settings.FlashName
                ? $"in the target's memory \"{other}\", not in its flash"
                : address < flash.Origin || address >= flash.End
                    ? "outside the target's flash"
                    : string.Create(CultureInfo.InvariantCulture, $"and runs {end - flash.End} bytes past the end of the flash");
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{name}' has {data.Length} bytes at address {address}, {where} ({Kilobytes(flash.Size)} from address " +
                $"{flash.Origin}): {flasher} writes the flash only. Give it the .elf chipsharp build -t {target.Name} wrote; a " +
                $".bin is written at the flash's start."));
        }

        return new FlashImage(blocks);
    }

    /// <summary>The image's bytes, from blocks already checked (for proofs).</summary>
    internal static FlashImage Of(IEnumerable<(uint Address, byte[] Data)> blocks) => new([.. blocks.OrderBy(block => block.Address)]);

    /// <summary>The units of <paramref name="layout"/> the image has bytes in: the pages or sectors to erase.</summary>
    public IReadOnlyList<FlashUnit> Touched(IReadOnlyList<FlashUnit> layout) =>
        [.. layout.Where(unit => Blocks.Any(block => block.Address < unit.End && block.Address + (uint)block.Data.Length > unit.Address))];

    /// <summary>
    /// The writes that put the image into erased flash: runs of consecutive bytes, each starting at a multiple of
    /// <paramref name="unit"/> and as long as a multiple of it, the bytes the image does not give 0xFF (what erased flash
    /// reads, so writing it changes nothing). With <paramref name="skipErased"/>, a unit that is all 0xFF is left out
    /// (it splits a run).
    /// </summary>
    public IReadOnlyList<(uint Address, byte[] Data)> Runs(int unit, bool skipErased)
    {
        var mask = (uint)unit - 1;
        var spans = new List<(uint Start, uint End)>();
        foreach (var (address, data) in Blocks)
        {
            var start = address & ~mask;
            var end = (uint)(((ulong)address + (ulong)data.Length + mask) & ~(ulong)mask);
            if (spans.Count > 0 && start <= spans[^1].End)
            {
                spans[^1] = (spans[^1].Start, Math.Max(spans[^1].End, end));
            }
            else
            {
                spans.Add((start, end));
            }
        }

        var runs = new List<(uint Address, byte[] Data)>();
        foreach (var (start, end) in spans)
        {
            var bytes = new byte[end - start];
            Array.Fill(bytes, (byte)0xFF);
            foreach (var (address, data) in Blocks.Where(block => block.Address < end && block.Address + (uint)block.Data.Length > start))
            {
                data.CopyTo(bytes, (int)(address - start));
            }

            if (!skipErased)
            {
                runs.Add((start, bytes));
                continue;
            }

            for (var offset = 0; offset < bytes.Length;)
            {
                while (offset < bytes.Length && bytes.AsSpan(offset, unit).IndexOfAnyExcept((byte)0xFF) < 0)
                {
                    offset += unit;
                }

                var first = offset;
                while (offset < bytes.Length && bytes.AsSpan(offset, unit).IndexOfAnyExcept((byte)0xFF) >= 0)
                {
                    offset += unit;
                }

                if (offset > first)
                {
                    runs.Add((start + (uint)first, bytes[first..offset]));
                }
            }
        }

        return runs;
    }

    /// <summary>"64 KB", "2048 KB".</summary>
    private static string Kilobytes(ulong bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024} KB");
}

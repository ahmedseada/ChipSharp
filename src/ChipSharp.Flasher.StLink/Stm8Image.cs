using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;

namespace ChipSharp.Flasher.StLink;

/// <summary>
/// The program an STM8's flash gets, from the Intel HEX file the build writes (SDCC's, from the flash's start, 0x8000 on
/// the STM8S103F3), and the blocks of the flash it is written as: every block the program has bytes in, its other bytes
/// 0, which is what the STM8's erased flash reads (PM0051 4.2: a block erase writes 0 into it; RM0016 4.6.2: "To erase a
/// byte, simply write 0x00").
/// </summary>
internal sealed class Stm8Image
{
    private Stm8Image(IReadOnlyList<(uint Address, byte[] Data)> parts, IReadOnlyList<(uint Address, byte[] Data)> blocks)
    {
        Parts = parts;
        Blocks = blocks;
    }

    /// <summary>The program's bytes, as runs of consecutive addresses in address order.</summary>
    public IReadOnlyList<(uint Address, byte[] Data)> Parts { get; }

    /// <summary>The blocks to write, in address order: each starts at a multiple of the block size and is that long.</summary>
    public IReadOnlyList<(uint Address, byte[] Data)> Blocks { get; }

    /// <summary>How many bytes the program has.</summary>
    public int Size => Parts.Sum(part => part.Data.Length);

    /// <summary>
    /// The program in <paramref name="path"/>, an Intel HEX file, for <paramref name="target"/>'s flash
    /// (<paramref name="settings"/>). Fails with a <see cref="ChipSharpException"/> that says what is wrong: not Intel HEX,
    /// no bytes, two parts at one address, bytes outside the flash.
    /// </summary>
    public static Stm8Image Read(string path, TargetDescription target, StLinkSwimSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(settings);

        var name = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            throw new ChipSharpException($"The program '{path}' does not exist: build it first (chipsharp build -t {target.Name}).");
        }

        if (!IntelHexFile.IsIntelHex(path))
        {
            throw new ChipSharpException($"'{name}' is not an Intel HEX file: give {StLinkSwimFlasher.FlasherName} the .hex " +
                $"chipsharp build -t {target.Name} wrote.");
        }

        List<(uint Address, byte[] Data)> parts =
            [.. IntelHexFile.Read(path).Blocks.Where(part => part.Data.Length > 0).OrderBy(part => part.Address)];
        if (parts.Count == 0)
        {
            throw new ChipSharpException($"'{name}' has no bytes to write into the flash.");
        }

        for (var i = 1; i < parts.Count; i++)
        {
            if ((ulong)parts[i - 1].Address + (ulong)parts[i - 1].Data.Length > parts[i].Address)
            {
                throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                    $"'{name}' puts two different things at address {parts[i].Address}: give " +
                    $"{StLinkSwimFlasher.FlasherName} the .hex chipsharp build -t {target.Name} wrote."));
            }
        }

        var flash = settings.Flash;
        foreach (var (address, data) in parts)
        {
            var end = (ulong)address + (ulong)data.Length;
            if (address >= flash.Origin && end <= flash.End)
            {
                continue;
            }

            var region = target.Memory.FirstOrDefault(entry => address >= entry.Value.Origin && address < entry.Value.End);
            var where = region.Key is { } other && other != "flash"
                ? $"in the target's memory \"{other}\", not in its flash"
                : address < flash.Origin || address >= flash.End
                    ? "outside the target's flash"
                    : string.Create(CultureInfo.InvariantCulture, $"and runs {end - flash.End} bytes past the end of the flash");
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{name}' has {data.Length} bytes at address {address}, {where} ({flash.Size / 1024} KB from address " +
                $"{flash.Origin}): {StLinkSwimFlasher.FlasherName} writes the flash only. Give it the .hex chipsharp build -t " +
                $"{target.Name} wrote."));
        }

        return new Stm8Image(parts, BlocksOf(parts, settings.BlockSize));
    }

    /// <summary>The image of <paramref name="parts"/> already checked, for proofs.</summary>
    internal static Stm8Image Of(IEnumerable<(uint Address, byte[] Data)> parts, int blockSize)
    {
        List<(uint Address, byte[] Data)> sorted = [.. parts.OrderBy(part => part.Address)];
        return new Stm8Image(sorted, BlocksOf(sorted, blockSize));
    }

    /// <summary>The blocks <paramref name="parts"/> have bytes in, each <paramref name="blockSize"/> bytes, 0 where the program has none.</summary>
    private static List<(uint Address, byte[] Data)> BlocksOf(IReadOnlyList<(uint Address, byte[] Data)> parts, int blockSize)
    {
        var blocks = new SortedDictionary<uint, byte[]>();
        foreach (var (address, data) in parts)
        {
            for (var offset = 0; offset < data.Length;)
            {
                var at = address + (uint)offset;
                var start = at - at % (uint)blockSize;
                if (!blocks.TryGetValue(start, out var block))
                {
                    blocks[start] = block = new byte[blockSize];
                }

                var count = Math.Min(blockSize - (int)(at - start), data.Length - offset);
                data.AsSpan(offset, count).CopyTo(block.AsSpan((int)(at - start)));
                offset += count;
            }
        }

        return [.. blocks.Select(entry => (entry.Key, entry.Value))];
    }
}

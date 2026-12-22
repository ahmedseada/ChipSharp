using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;

namespace ChipSharp.Flasher.Avrdude.Serial;

/// <summary>
/// A program's .hex laid out in a chip's flash, page by page: the pages that hold any of its bytes (each written whole,
/// what the file does not fill as an erased flash holds it, FF), as avrdude writes a file's pages.
/// </summary>
public sealed class AvrFlashImage
{
    private readonly byte[] _flash;

    private AvrFlashImage(byte[] flash, IReadOnlyList<int> pages, int bytes, int pageBytes)
    {
        _flash = flash;
        Pages = pages;
        Bytes = bytes;
        PageBytes = pageBytes;
    }

    /// <summary>The byte addresses of the pages to write, in order.</summary>
    public IReadOnlyList<int> Pages { get; }

    /// <summary>How many bytes the file loads.</summary>
    public int Bytes { get; }

    /// <summary>The chip's page size.</summary>
    public int PageBytes { get; }

    /// <summary>The page at <paramref name="address"/> (a page's byte address), as it is to be written.</summary>
    public ReadOnlySpan<byte> Page(int address) => _flash.AsSpan(address, PageBytes);

    /// <summary>The .hex at <paramref name="path"/> for <paramref name="chip"/>; an error when it does not fit the flash.</summary>
    public static AvrFlashImage Read(string path, AvrChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var hex = IntelHexFile.Read(path);
        var flash = new byte[chip.FlashBytes];
        flash.AsSpan().Fill(0xFF);
        var used = new bool[chip.FlashBytes / chip.PageBytes];
        var bytes = 0;
        foreach (var (address, data) in hex.Blocks)
        {
            if (address + (long)data.Length > chip.FlashBytes)
            {
                throw new ChipSharpException($"'{Path.GetFileName(path)}' loads bytes up to address {address + data.Length}, " +
                    $"past the {chip.Part}'s {chip.FlashBytes / 1024} KB of flash: it is not this chip's program.");
            }

            data.CopyTo(flash, (int)address);
            for (var page = (int)address / chip.PageBytes; page <= ((int)address + data.Length - 1) / chip.PageBytes; page++)
            {
                used[page] |= data.Length > 0;
            }

            bytes += data.Length;
        }

        var pages = Enumerable.Range(0, used.Length).Where(page => used[page]).Select(page => page * chip.PageBytes).ToList();
        return pages.Count > 0
            ? new AvrFlashImage(flash, pages, bytes, chip.PageBytes)
            : throw new ChipSharpException($"'{Path.GetFileName(path)}' loads no bytes: there is nothing to flash.");
    }
}

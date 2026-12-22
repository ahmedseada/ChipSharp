using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;

namespace ChipSharp.Flasher.UsbAsp;

/// <summary>
/// The AVR serial programming instructions ("ISP") the flasher sends through the USBASP itself: four bytes each, sent on
/// MOSI most significant bit first while the chip's RESET is held low, the chip shifting a byte back on MISO for each
/// (Atmel's application note AVR910, "In-System Programming", Atmel-0943F, 3.1). From the datasheets' instruction sets:
/// the ATtiny25/45/85's (Atmel-2586Q-AVR-08/2013, 20.5.2, Table 20-12) and the ATmega328P's (Microchip DS40002061B,
/// 28.8.3, Table 28-19), the same for these:
/// <list type="bullet">
/// <item>Programming Enable, AC 53 00 00: when the chip is in step, it echoes the 53 as the third byte goes out
/// (20.5.1 and 28.8.2, step 3).</item>
/// <item>Chip Erase, AC 80 00 00: the whole flash and EEPROM to FF (and the lock bits cleared), after which the chip waits
/// t_WD_ERASE, 9.0 ms on both (Table 20-11, Table 28-18), and "the Reset has to be pulsed to end the Chip Erase cycle"
/// (AVR910, 1).</item>
/// <item>Poll RDY/BSY, F0 00 00 00: the fourth byte's lowest bit is 1 while a write or an erase is still going on.</item>
/// <item>Read Signature Byte, 30 00 0n 00: signature byte n in the fourth byte.</item>
/// </list>
/// The flash's own instructions (load a page, write it, read it back) are the USBASP's to send: its write and read
/// requests carry bytes, and its firmware turns each into those instructions (<see cref="UsbAspDevice"/>).
/// </summary>
internal static class AvrIsp
{
    /// <summary>Programming Enable.</summary>
    public static readonly byte[] ProgrammingEnable = [0xAC, 0x53, 0x00, 0x00];

    /// <summary>Chip Erase.</summary>
    public static readonly byte[] ChipErase = [0xAC, 0x80, 0x00, 0x00];

    /// <summary>Poll RDY/BSY.</summary>
    public static readonly byte[] PollReady = [0xF0, 0x00, 0x00, 0x00];

    /// <summary>t_WD_ERASE, the wait after a chip erase, in milliseconds (9.0 on both chips).</summary>
    public const int EraseMilliseconds = 9;

    /// <summary>Read Signature Byte <paramref name="index"/> (0 to 2).</summary>
    public static byte[] ReadSignature(int index) => [0x30, 0x00, checked((byte)index), 0x00];

    /// <summary>True when the reply to <see cref="PollReady"/> says the chip is still busy.</summary>
    public static bool IsBusy(ReadOnlySpan<byte> reply) => (reply[3] & 1) != 0;
}

/// <summary>
/// A chip the flasher writes, and the signatures it knows by name for its messages: the chips' names, signature bytes,
/// flash sizes and page sizes from the datasheets, the ATtiny25/45/85's (Atmel-2586Q-AVR-08/2013, Table 20-7, Device
/// Signature Bytes; Table 20-8, 32 words a page on the ATtiny85, 128 pages) and the ATmega48A to 328P's (Microchip
/// DS40002061B, Table 28-10, Device ID; Table 28-11, 64 words a page on the ATmega328P, 256 pages).
/// </summary>
/// <param name="Name">What messages call it: "ATtiny85".</param>
/// <param name="Part">Its name as a target's "mmcu" gives it: "attiny85".</param>
/// <param name="Signature">Its three signature bytes, byte 0 first.</param>
/// <param name="FlashBytes">Its flash's size in bytes.</param>
/// <param name="PageBytes">Its flash's page in bytes: what one write takes.</param>
internal sealed record AvrIspChip(string Name, string Part, byte[] Signature, int FlashBytes, int PageBytes)
{
    /// <summary>The ATtiny85: 8 KB of flash in pages of 64 bytes.</summary>
    public static AvrIspChip Attiny85 { get; } = new("ATtiny85", "attiny85", [0x1E, 0x93, 0x0B], 8192, 64);

    /// <summary>The ATmega328P: 32 KB of flash in pages of 128 bytes.</summary>
    public static AvrIspChip Atmega328p { get; } = new("ATmega328P", "atmega328p", [0x1E, 0x95, 0x0F], 32768, 128);

    /// <summary>The chips the flasher writes.</summary>
    public static IReadOnlyList<AvrIspChip> Writable { get; } = [Attiny85, Atmega328p];

    /// <summary>The chips whose signatures the datasheets above give, by name, for a message about the wrong chip.</summary>
    private static readonly IReadOnlyList<(string Name, byte First, byte Second)> Known =
    [
        ("ATtiny25", 0x91, 0x08), ("ATtiny45", 0x92, 0x06), ("ATtiny85", 0x93, 0x0B),
        ("ATmega48A", 0x92, 0x05), ("ATmega48PA", 0x92, 0x0A), ("ATmega88A", 0x93, 0x0A), ("ATmega88PA", 0x93, 0x0F),
        ("ATmega168A", 0x94, 0x06), ("ATmega168PA", 0x94, 0x0B), ("ATmega328", 0x95, 0x14), ("ATmega328P", 0x95, 0x0F),
    ];

    /// <summary>The chip <paramref name="part"/> names ("attiny85", or avrdude's short "t85"); null for one the flasher does not write.</summary>
    public static AvrIspChip? Named(string part) => part.Trim().ToLowerInvariant() switch
    {
        "attiny85" or "t85" => Attiny85,
        "atmega328p" or "m328p" => Atmega328p,
        _ => null,
    };

    /// <summary>The chip whose signature is <paramref name="signature"/> ("ATmega328"); null for one not known here.</summary>
    public static string? NameOf(ReadOnlySpan<byte> signature)
    {
        if (signature.Length != 3 || signature[0] != 0x1E)
        {
            return null;
        }

        foreach (var (name, first, second) in Known)
        {
            if (signature[1] == first && signature[2] == second)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>A signature as datasheets and avrdude show it: "1E 95 14".</summary>
    public static string Show(ReadOnlySpan<byte> signature) => string.Join(' ', signature.ToArray().Select(b => b.ToString("X2",
        System.Globalization.CultureInfo.InvariantCulture)));
}

/// <summary>
/// A program's Intel HEX file laid out in a chip's flash: the whole flash as it is to be (FF wherever the file loads
/// nothing, as an erased flash reads), and the pages that hold any of the file's bytes, which are written whole and read
/// back.
/// </summary>
internal sealed class AvrIspImage
{
    private readonly byte[] _flash;

    private AvrIspImage(byte[] flash, IReadOnlyList<int> pages, int bytes, int pageBytes)
    {
        _flash = flash;
        Pages = pages;
        Bytes = bytes;
        PageBytes = pageBytes;
    }

    /// <summary>The byte addresses of the pages the file loads bytes into, in order.</summary>
    public IReadOnlyList<int> Pages { get; }

    /// <summary>How many bytes the file loads.</summary>
    public int Bytes { get; }

    /// <summary>The chip's page size.</summary>
    public int PageBytes { get; }

    /// <summary>The page at <paramref name="address"/> (a page's byte address), as it is to be written.</summary>
    public ReadOnlySpan<byte> Page(int address) => _flash.AsSpan(address, PageBytes);

    /// <summary>The .hex at <paramref name="path"/> for <paramref name="chip"/>; <paramref name="targetName"/> for messages.</summary>
    /// <exception cref="ChipSharpException">It cannot be read, is not Intel HEX, loads nothing, or does not fit the flash.</exception>
    public static AvrIspImage Read(string path, AvrIspChip chip, string targetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(chip);
        var file = Path.GetFileName(path);
        if (File.Exists(path) && !IntelHexFile.IsIntelHex(path))
        {
            throw new ChipSharpException($"'{file}' is not an Intel HEX file: give the flasher {UsbAspFlasher.FlasherName} " +
                $"the .hex chipsharp build wrote for target '{targetName}'.");
        }

        var hex = IntelHexFile.Read(path);
        var flash = new byte[chip.FlashBytes];
        flash.AsSpan().Fill(0xFF);
        var used = new bool[chip.FlashBytes / chip.PageBytes];
        var bytes = 0;
        foreach (var (address, data) in hex.Blocks)
        {
            if (data.Length == 0)
            {
                continue;
            }

            if (address + (long)data.Length > chip.FlashBytes)
            {
                throw new ChipSharpException($"'{file}' loads bytes up to address {address + (long)data.Length}, past the " +
                    $"{chip.Name}'s {chip.FlashBytes / 1024} KB of flash: it is not a program for this chip (build it for the " +
                    $"target '{targetName}').");
            }

            data.CopyTo(flash, (int)address);
            for (var page = (int)address / chip.PageBytes; page <= ((int)address + data.Length - 1) / chip.PageBytes; page++)
            {
                used[page] = true;
            }

            bytes += data.Length;
        }

        var pages = Enumerable.Range(0, used.Length).Where(page => used[page]).Select(page => page * chip.PageBytes).ToList();
        return pages.Count > 0
            ? new AvrIspImage(flash, pages, bytes, chip.PageBytes)
            : throw new ChipSharpException($"'{file}' loads no bytes: there is nothing to flash.");
    }
}

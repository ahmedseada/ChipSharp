using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using ChipSharp.Abstractions;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Simulators.Esp32c5;

/// <summary>A piece of an image: bytes the loader puts at an address.</summary>
public sealed record Esp32c5Segment(uint Address, byte[] Bytes);

/// <summary>
/// What runs on a simulated ESP32-C5: the segments to load at their addresses (HP SRAM, LP SRAM, flash through the MMU)
/// and where the CPU starts, as the ROM's loader leaves them, from an ELF file (its PT_LOAD segments at their physical
/// addresses, its entry point, its symbols: ChipSharp.Image.Uf2's reader) or an ESP image (<see cref="FromEspImage"/>:
/// what the ROM loads from flash).
/// </summary>
public sealed class Esp32c5Image
{
    /// <summary>The ESP image's chip ID for the ESP32-C5 (esptool's IMAGE_CHIP_ID).</summary>
    public const int EspChipId = 23;

    public required IReadOnlyList<Esp32c5Segment> Segments { get; init; }

    /// <summary>The address the CPU starts at.</summary>
    public required uint Entry { get; init; }

    /// <summary>The ELF's symbols (functions, variables) by name; none for an ESP image.</summary>
    public IReadOnlyDictionary<string, uint> Symbols { get; init; } = new Dictionary<string, uint>();

    /// <summary>"ELF" or "ESP image".</summary>
    public required string Format { get; init; }

    /// <summary>The ESP image's own bytes, as the flash holds them; null for an ELF file.</summary>
    public byte[]? EspBytes { get; init; }

    /// <summary>
    /// True for an ESP-IDF app (ESP-IDF's bootloader starts it from flash offset 0x10000): it has the bootloader's
    /// zero-length mapped segments, which a ROM-direct image never has.
    /// </summary>
    public bool IsApp => Segments.Any(segment => segment.Bytes.Length == 0);

    /// <summary>The ESP image's chip ID for the ESP32-C6 (esptool's IMAGE_CHIP_ID), whose images this reads too.</summary>
    public const int Esp32c6ChipId = 13;

    /// <summary>Reads <paramref name="path"/>: an ELF file, or an ESP image (it starts with 0xE9).</summary>
    public static Esp32c5Image Load(string path) => Load(path, EspChipId, "ESP32-C5");

    /// <summary>
    /// Reads <paramref name="path"/> for a chip whose ESP images carry <paramref name="chipId"/> (the ESP32-C6's 13): an ELF
    /// file, or an ESP image of that chip (<paramref name="chipName"/> names it in the error for another's).
    /// </summary>
    public static Esp32c5Image Load(string path, int chipId, string chipName)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImageException($"cannot read '{path}': {e.Message}");
        }

        if (bytes.Length >= 4 && bytes[0] == 0x7F && bytes[1] == (byte)'E' && bytes[2] == (byte)'L' && bytes[3] == (byte)'F')
        {
            ElfFile elf;
            try
            {
                elf = ElfFile.Parse(bytes, path);
            }
            catch (ChipSharpException e)
            {
                throw new ImageException(e.Message);
            }

            if (elf.Machine != 243)
            {
                throw new ImageException($"'{path}' is not a RISC-V ELF file (e_machine {elf.Machine}).");
            }

            return new Esp32c5Image
            {
                // the bytes in the file, at their physical addresses: .bss is the memory's zeros
                Segments = [.. elf.Segments.Where(segment => segment.Data.Length > 0)
                    .Select(segment => new Esp32c5Segment(segment.PhysicalAddress, segment.Data))],
                Entry = elf.Entry,
                Symbols = elf.Symbols,
                Format = "ELF",
            };
        }

        if (bytes.Length > 0 && bytes[0] == 0xE9)
        {
            return FromEspImage(bytes, path, chipId, chipName);
        }

        throw new ImageException($"'{path}' is neither an ELF file nor an ESP image (0xE9).");
    }

    /// <summary>
    /// What ESP-IDF's second-stage bootloader does with the image at <paramref name="path"/> before it starts it:
    /// <see cref="EspIdfBootloaderRules"/>' checks (for an app at flash offset 0x10000). A file that is not an ESP image,
    /// or that the bootloader would refuse, is an <see cref="ImageException"/> naming each reason.
    /// </summary>
    public static void CheckForIdfBootloader(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImageException($"cannot read '{path}': {e.Message}");
        }

        if (bytes.Length == 0 || bytes[0] != 0xE9)
        {
            throw new ImageException($"'{path}' is not an ESP image (0xE9): ESP-IDF's bootloader starts an app from one.");
        }

        var violations = EspIdfBootloaderRules.Check(bytes);
        if (violations.Count > 0)
        {
            throw new ImageException($"ESP-IDF's bootloader would refuse '{path}': {string.Join("; ", violations)}.");
        }
    }

    /// <summary>
    /// An ESP image, as esptool documents the format and the ROM loads it from flash: the header (0xE9, the number of
    /// segments, the flash's mode, size and speed, the entry point), the extended header (the chip ID, the ESP32-C5's
    /// 23; whether a SHA-256 is appended), the segments (each its load address, length and bytes), the checksum (0xEF
    /// XORed with every byte of the segments, the last byte of the padding to 16 bytes) and the SHA-256 when appended;
    /// both are checked, as the ROM does. The segments the ROM copies into SRAM and those it maps through the MMU (at
    /// 0x4200_0000 on) are loaded alike. The image format's own reader (ChipSharp.Image.Esp's EspImage.Read, M4's wave
    /// 1) takes this one's place once it is in ChipSharp: this is the hook.
    /// </summary>
    public static Esp32c5Image FromEspImage(byte[] bytes, string path) => FromEspImage(bytes, path, EspChipId, "ESP32-C5");

    /// <summary>An ESP image (<see cref="FromEspImage(byte[], string)"/>) of the chip whose ID is <paramref name="chipId"/>.</summary>
    public static Esp32c5Image FromEspImage(byte[] bytes, string path, int chipId, string chipName)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 24)
        {
            throw new ImageException($"'{path}' is too short for an ESP image's header (24 bytes).");
        }

        var chip = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(12));
        if (chip != chipId)
        {
            throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                $"'{path}' is an ESP image for chip ID {chip}, not the {chipName}'s ({chipId})."));
        }

        var count = bytes[1];
        var entry = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4));
        var at = 24;
        byte checksum = 0xEF;
        var segments = new List<Esp32c5Segment>();
        for (var s = 0; s < count; s++)
        {
            if (at + 8 > bytes.Length)
            {
                throw new ImageException($"'{path}': segment {s} of {count} is cut short.");
            }

            var address = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4));
            if (length < 0 || at + 8 + length > bytes.Length)
            {
                throw new ImageException($"'{path}': segment {s} of {count} is cut short.");
            }

            var data = bytes.AsSpan(at + 8, length).ToArray();
            foreach (var b in data)
            {
                checksum ^= b;
            }

            segments.Add(new Esp32c5Segment(address, data));
            at += 8 + length;
        }

        var padded = (at + 1 + 15) & ~15;
        if (padded > bytes.Length || bytes[padded - 1] != checksum)
        {
            throw new ImageException(string.Create(CultureInfo.InvariantCulture,
                $"'{path}': the ESP image's checksum is wrong (0x{checksum:x2} expected), as the ROM would find."));
        }

        if (bytes[23] == 1)
        {
            if (padded + 32 > bytes.Length || !SHA256.HashData(bytes.AsSpan(0, padded)).AsSpan().SequenceEqual(bytes.AsSpan(padded, 32)))
            {
                throw new ImageException($"'{path}': the ESP image's SHA-256 is wrong, as the ROM would find.");
            }
        }

        return new Esp32c5Image { Segments = segments, Entry = entry, Format = "ESP image", EspBytes = bytes };
    }
}

using System.Buffers.Binary;
using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Image.Esp;

/// <summary>
/// The ESP8266's flash image: the "version 1" image its ROM loads from flash offset 0 (esptool's
/// ESP8266ROMFirmwareImage, esptool/bin_image.py: no extended header, no SHA-256), and the program's code that runs from the
/// flash (IROM, mapped at 0x40200000 by the cache) at its own flash offset, in one file. esptool's <c>elf2image --chip
/// esp8266</c> writes the same bytes as two files, <c>&lt;elf&gt;-0x00000.bin</c> (<see cref="Rom"/>) and
/// <c>&lt;elf&gt;-0x10000.bin</c> (<see cref="Irom"/>); here the gap between them is 0xff, as erased flash reads, so the
/// file is written at flash offset 0 in one go.
/// </summary>
/// <remarks>
/// The version 1 image (esptool's write_common_header, save_segment, append_checksum): an 8-byte header (magic 0xe9, the
/// number of segments, the SPI flash's mode, its size and frequency in one byte, the entry point), then each segment (its
/// load address and length, 4 bytes each, little-endian, then its bytes), then zeros up to a 16-byte boundary less one, and
/// the checksum: 0xef with every segment's bytes XORed into it (ESPLoader.checksum). The ROM loads the segments where
/// their addresses say (IRAM and DRAM) and jumps to the entry.
/// </remarks>
public sealed class Esp8266Image
{
    /// <summary>The first byte of an image (esptool's ESP_IMAGE_MAGIC).</summary>
    public const byte Magic = 0xE9;

    /// <summary>What the checksum starts from (esptool's ESP_CHECKSUM_MAGIC).</summary>
    public const byte ChecksumStart = 0xEF;

    /// <summary>The most segments the ROM loads (esptool's BaseFirmwareImage.verify: "max 16").</summary>
    public const int MaxSegments = 16;

    /// <summary>Where the cache maps the flash (esptool's ESPLoader.IROM_MAP_START): an address of the code that runs from it.</summary>
    public const uint IromMapStart = 0x4020_0000;

    /// <summary>The end of the flash the cache maps (esptool's IROM_MAP_END): the first megabyte.</summary>
    public const uint IromMapEnd = 0x4030_0000;

    /// <summary>What erased flash reads: the gap between the two parts.</summary>
    public const byte Erased = 0xFF;

    public byte FlashMode { get; init; }

    /// <summary>The flash's size (high nibble) and frequency (low nibble), as esptool's FLASH_SIZES and FLASH_FREQUENCY have them.</summary>
    public byte FlashSizeAndFrequency { get; init; }

    public uint Entry { get; init; }

    /// <summary>The segments the ROM loads (IRAM, DRAM), in the image's order.</summary>
    public required IReadOnlyList<EspSegment> Segments { get; init; }

    /// <summary>The code that runs from the flash (null for none): its address in the cache's map, and its bytes.</summary>
    public EspSegment? IromSegment { get; init; }

    /// <summary>Where <see cref="IromSegment"/> is in the flash: its address less <see cref="IromMapStart"/>.</summary>
    public uint IromOffset => IromSegment is { } irom ? irom.Address - IromMapStart : 0;

    /// <summary>The version 1 image, as esptool's <c>&lt;elf&gt;-0x00000.bin</c>.</summary>
    public byte[] Rom()
    {
        using var stream = new MemoryStream();
        Span<byte> word = stackalloc byte[4];
        stream.Write([Magic, (byte)Segments.Count, FlashMode, FlashSizeAndFrequency]);
        BinaryPrimitives.WriteUInt32LittleEndian(word, Entry);
        stream.Write(word);
        var checksum = ChecksumStart;
        foreach (var segment in Segments)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(word, segment.Address);
            stream.Write(word);
            BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)segment.Data.Length);
            stream.Write(word);
            stream.Write(segment.Data);
            foreach (var value in segment.Data)
            {
                checksum ^= value;
            }
        }

        // esptool's align_file_position(f, 16): zeros until the next byte, the checksum, ends a 16-byte line
        while (stream.Length % 16 != 15)
        {
            stream.WriteByte(0);
        }

        stream.WriteByte(checksum);
        return stream.ToArray();
    }

    /// <summary>The code that runs from the flash, as esptool's <c>&lt;elf&gt;-0x10000.bin</c>; empty for none.</summary>
    public byte[] Irom() => IromSegment?.Data ?? [];

    /// <summary>The flash from offset 0: <see cref="Rom"/>, 0xff up to <see cref="IromOffset"/>, then <see cref="Irom"/>.</summary>
    public byte[] Write()
    {
        var rom = Rom();
        if (IromSegment is null)
        {
            return rom;
        }

        var image = new byte[IromOffset + IromSegment.Data.Length];
        Array.Fill(image, Erased);
        rom.CopyTo(image, 0);
        IromSegment.Data.CopyTo(image, (int)IromOffset);
        return image;
    }

    /// <summary>
    /// The version 1 image at the start of <paramref name="bytes"/> (a flash image this class wrote, or esptool's
    /// <c>-0x00000.bin</c>): its header and segments, the checksum checked. An error says what is wrong.
    /// </summary>
    public static Esp8266Image Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8 || bytes[0] != Magic)
        {
            throw new ChipSharpException("it is not an ESP8266 image: an image starts with the byte 0xE9.");
        }

        var count = bytes[1];
        if (count is 0 or > MaxSegments)
        {
            throw new ChipSharpException($"its header says {count} segments; an ESP8266 image has 1 to {MaxSegments}.");
        }

        var segments = new List<EspSegment>();
        var at = 8;
        var checksum = ChecksumStart;
        for (var i = 0; i < count; i++)
        {
            if (at + 8 > bytes.Length)
            {
                throw new ChipSharpException($"it is cut short in segment {i}'s header.");
            }

            var address = BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]);
            at += 8;
            if (length > (uint)(bytes.Length - at))
            {
                throw new ChipSharpException($"segment {i} (0x{address:x8}, {length} bytes) reaches past the end of the file.");
            }

            var data = bytes.Slice(at, (int)length).ToArray();
            foreach (var value in data)
            {
                checksum ^= value;
            }

            segments.Add(new EspSegment(address, data));
            at += (int)length;
        }

        var end = at + (15 - at % 16) + 1;
        if (end > bytes.Length)
        {
            throw new ChipSharpException("it is cut short before its checksum.");
        }

        if (bytes[end - 1] != checksum)
        {
            throw new ChipSharpException($"its checksum is 0x{bytes[end - 1]:x2}, but its segments' is 0x{checksum:x2}.");
        }

        return new Esp8266Image
        {
            FlashMode = bytes[2],
            FlashSizeAndFrequency = bytes[3],
            Entry = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]),
            Segments = segments,
        };
    }
}

/// <summary>
/// The "esp8266" image format: the ESP8266's flash image (<see cref="Esp8266Image"/>), <c>&lt;program&gt;.bin</c>, which
/// <c>chipsharp flash</c> writes at flash offset 0, where the ROM boots from (esptool's BOOTLOADER_FLASH_OFFSET 0). Its
/// version 1 part is byte for byte what <c>esptool --chip esp8266 elf2image</c> writes as <c>&lt;elf&gt;-0x00000.bin</c>, its
/// code from the flash what it writes as <c>&lt;elf&gt;-0x10000.bin</c>. The target's "esp8266" settings give the SPI flash's
/// mode ("esp8266.flashMode": qio, qout, dio, dout), frequency ("esp8266.flashFreq": 40m, 26m, 20m, 80m) and size
/// ("esp8266.flashSize": esptool's names, 512KB to 16MB), which the header keeps.
/// </summary>
public sealed class Esp8266ImageFormat : IImageFormat
{
    public string Name => "esp8266";

    public string Extension => "bin";

    private static readonly Dictionary<string, byte> Modes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["qio"] = 0, ["qout"] = 1, ["dio"] = 2, ["dout"] = 3,
    };

    // esptool/targets/esp8266.py, FLASH_SIZES and FLASH_FREQUENCY
    private static readonly Dictionary<string, byte> Sizes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["512KB"] = 0x00, ["256KB"] = 0x10, ["1MB"] = 0x20, ["2MB"] = 0x30, ["4MB"] = 0x40, ["2MB-c1"] = 0x50,
        ["4MB-c1"] = 0x60, ["8MB"] = 0x80, ["16MB"] = 0x90,
    };

    private static readonly Dictionary<string, byte> Frequencies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["80m"] = 0xF, ["40m"] = 0x0, ["26m"] = 0x1, ["20m"] = 0x2,
    };

    /// <summary>
    /// The memory the ROM loads segments into (esptool's MEMORY_MAP: IRAM, and DRAM up to where the ROM keeps its own data
    /// and stack while it loads: the NONOS SDK's dram0_0_seg ends at 0x3FFFC000).
    /// </summary>
    public static IReadOnlyList<(string Name, uint Start, uint End)> RomLoad { get; } =
        [("IRAM", 0x4010_0000, 0x4010_8000), ("DRAM", 0x3FFE_8000, 0x3FFF_C000)];

    // esptool/targets/esp8266.py MEMORY_MAP, which elf2image merges segments by (merge_adjacent_segments)
    private static readonly (uint Start, uint End, string Type)[] MemoryMap =
    [
        (0x3FF0_0000, 0x3FF0_0010, "DPORT"), (0x3FFE_8000, 0x4000_0000, "DRAM"), (0x4010_0000, 0x4010_8000, "IRAM"),
        (0x4020_1010, 0x402E_1010, "IROM"),
    ];

    public void Package(LinkedBinary binary, TargetDescription target, Stream output)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(output);
        output.Write(Make(ElfFile.Read(binary.Path), target, binary.Path).Write());
    }

    /// <summary>
    /// The image of <paramref name="elf"/> for <paramref name="target"/>; <paramref name="path"/> names it in errors. The
    /// segments are esptool elf2image's (its default, the ELF's sections, not --use-segments): each section with file bytes
    /// and an address, in the ELF's order, padded with zeros to 4 bytes; those that end where the next starts, in memory of
    /// the same type, made one; the one in the cache's map (IROM) apart. Every other must be where the ROM loads (IRAM, DRAM
    /// below its own data), the entry in IRAM.
    /// </summary>
    public static Esp8266Image Make(ElfFile elf, TargetDescription target, string path)
    {
        ArgumentNullException.ThrowIfNull(elf);
        ArgumentNullException.ThrowIfNull(target);

        var mode = Choice(target, "esp8266.flashMode", Modes);
        var size = Choice(target, "esp8266.flashSize", Sizes);
        var frequency = Choice(target, "esp8266.flashFreq", Frequencies);

        var segments = elf.Sections
            .Where(s => !s.NoBits && s.Address != 0 && s.Size != 0 && s.Data.Length > 0)
            .Select(s => new EspSegment(s.Address, s.Data.Length % 4 == 0 ? s.Data : [.. s.Data, .. new byte[4 - s.Data.Length % 4]]))
            .ToList();

        // esptool's merge_adjacent_segments: from the back, a segment that ends where the next starts, of the same memory
        // types, takes it in
        for (var i = segments.Count - 1; i > 0; i--)
        {
            var (previous, next) = (segments[i - 1], segments[i]);
            if ((ulong)previous.Address + (ulong)previous.Data.Length == next.Address
                && Types(previous.Address).SequenceEqual(Types(next.Address)))
            {
                segments[i - 1] = new EspSegment(previous.Address, [.. previous.Data, .. next.Data]);
                segments.RemoveAt(i);
            }
        }

        var irom = segments.Where(s => s.Address is >= Esp8266Image.IromMapStart and < Esp8266Image.IromMapEnd).ToList();
        if (irom.Count > 1)
        {
            throw new ChipSharpException($"'{path}' has {irom.Count} pieces of code in the flash the cache maps (0x40200000 and " +
                "up); the image has room for one, at one flash offset (esptool: \"segments that could be irom0\").");
        }

        var loaded = segments.Where(s => !irom.Contains(s)).ToList();
        if (loaded.Count == 0)
        {
            throw new ChipSharpException($"'{path}' has nothing for the ROM to load: no section in IRAM or DRAM.");
        }

        if (loaded.Count > Esp8266Image.MaxSegments)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{path}' has {loaded.Count} segments for the ROM to load; it loads at most {Esp8266Image.MaxSegments}."));
        }

        foreach (var segment in loaded)
        {
            var (start, end) = ((ulong)segment.Address, (ulong)segment.Address + (ulong)segment.Data.Length);
            if (!RomLoad.Any(r => start >= r.Start && end <= r.End))
            {
                throw new ChipSharpException(
                    $"'{path}' loads {segment.Data.Length} bytes at 0x{start:x8}-0x{end - 1:x8}, where the ESP8266's ROM cannot " +
                    $"load an image: it loads into {string.Join(", ", RomLoad.Select(r => $"{r.Name} 0x{r.Start:x8}-0x{r.End - 1:x8}"))} " +
                    "(above DRAM's part is the ROM's own data and stack while it loads; the program's constants and variables " +
                    "must fit below it).");
            }
        }

        if (!(elf.Entry >= RomLoad[0].Start && elf.Entry < RomLoad[0].End))
        {
            throw new ChipSharpException(
                $"'{path}' starts at 0x{elf.Entry:x8}, which is not in IRAM (0x40100000-0x40107fff): the ROM jumps there before " +
                "the flash's cache is on, so the reset handler must be in IRAM.");
        }

        var image = new Esp8266Image
        {
            FlashMode = mode,
            FlashSizeAndFrequency = (byte)(size | frequency),
            Entry = elf.Entry,
            Segments = loaded,
            IromSegment = irom.Count == 1 ? irom[0] : null,
        };

        var romLength = image.Rom().Length;
        if (image.IromSegment is not null && romLength > image.IromOffset)
        {
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"'{path}': what the ROM loads takes {romLength} bytes of the flash, past offset 0x{image.IromOffset:x}, where the code that runs from the flash starts: make the program's constants and variables smaller."));
        }

        return image;
    }

    /// <summary>The memory types of <paramref name="address"/> (esptool's get_memory_type).</summary>
    private static IEnumerable<string> Types(uint address) =>
        MemoryMap.Where(m => address >= m.Start && address < m.End).Select(m => m.Type);

    private static byte Choice(TargetDescription target, string key, IReadOnlyDictionary<string, byte> choices)
    {
        var text = target.Setting(key) ?? throw new ChipSharpException(
            $"Target '{target.Name}': '{key}' is missing; write one of {string.Join(", ", choices.Keys)}.");
        return choices.TryGetValue(text, out var value)
            ? value
            : throw new ChipSharpException(
                $"Target '{target.Name}': '{key}' is \"{text}\"; write one of {string.Join(", ", choices.Keys)}.");
    }
}

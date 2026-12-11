using System.Globalization;
using System.Security.Cryptography;
using ChipSharp.Abstractions;
using ChipSharp.Image.Uf2;

namespace ChipSharp.Image.Esp;

/// <summary>
/// The "esp" image format: the ESP application image (<see cref="EspImage"/>) an Espressif chip's ROM loads from flash, for
/// each chip <see cref="EspChip"/> has (the ESP32-C5, the ESP32, the ESP32-S3, the ESP32-C6, the ESP32-C3), which the target's
/// <c>"esp.chipId"</c> names. The ROM reads it at its boot offset (<see cref="EspChip.RomBootOffset"/>: 0x2000 on the C5,
/// 0x1000 on the ESP32, 0x0 on the S3, the C6 and the C3), where ESP-IDF's second-stage bootloader would be; ChipSharp's program is that image itself, so
/// every segment (one per ELF program header with file bytes, at its load address; segments that touch are one, as
/// esptool's elf2image makes them) must lie in the RAM the program has (the target's "link.code" and "link.data"
/// regions) and where the chip's ROM can load it (<see cref="EspChip.RomLoad"/>), and the entry is the .elf's, in RAM the
/// CPU runs code from. The target's "esp" settings give the chip id ("esp.chipId": 23 for the C5, 0 for the ESP32, 9 for
/// the S3, 13 for the C6, 5 for the C3, esptool's IMAGE_CHIP_ID), the revisions it runs on ("esp.minRevFull", "esp.maxRevFull", and the ESP32's legacy
/// "esp.minRev") and the SPI flash's mode ("esp.flashMode": dio), size ("esp.flashSize") and frequency ("esp.flashFreq":
/// one of the chip's), which esptool keeps when it writes the image. The file is <c>&lt;program&gt;.bin</c>
/// (<see cref="Extension"/>), an app for ESP-IDF's second-stage bootloader at flash offset 0x10000 (<see cref="Make"/>
/// says how, and <see cref="EspIdfBootloaderRules"/> checks it); the ROM-direct image beside it is
/// <c>&lt;program&gt;.rom.bin</c>, the one <c>chipsharp flash</c> writes.
/// </summary>
public sealed class EspImageFormat : IImageFormat
{
    public string Name => "esp";

    public string Extension => "bin";

    private static readonly Dictionary<string, byte> Modes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["qio"] = 0, ["qout"] = 1, ["dio"] = 2, ["dout"] = 3,
    };

    private static readonly Dictionary<string, byte> Sizes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1MB"] = 0x00, ["2MB"] = 0x10, ["4MB"] = 0x20, ["8MB"] = 0x30, ["16MB"] = 0x40, ["32MB"] = 0x50,
        ["64MB"] = 0x60, ["128MB"] = 0x70,
    };

    /// <summary>The suffix of the ROM-direct image: <c>Name.rom.bin</c>.</summary>
    public const string RomSuffix = "rom";

    public string MainMeaning => "the ESP-IDF app: upload it to Wokwi, or flash it at 0x10000 behind ESP-IDF's bootloader";

    public IReadOnlyList<ImageVariant> Variants { get; } =
    [
        new ImageVariant(RomSuffix, "the ROM-direct image: chipsharp flash writes it at the ROM's boot offset, no bootloader", Flashed: true),
    ];

    /// <summary>The ROM-direct image, which names the flash offset <paramref name="target"/>'s ROM boots from.</summary>
    public IReadOnlyList<ImageVariant> VariantsFor(TargetDescription target) =>
        RomOffset(target) is { } offset
            ? [new ImageVariant(RomSuffix, $"the ROM-direct image: chipsharp flash writes it at {offset}, no bootloader", Flashed: true)]
            : Variants;

    /// <summary>Where <paramref name="target"/> flashes the ROM-direct image: its "esptool.offset", else its chip's boot offset.</summary>
    private static string? RomOffset(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Setting("esptool.offset") is { Length: > 0 } offset)
        {
            return offset;
        }

        try
        {
            return EspChip.Offset(EspChip.For(target).RomBootOffset);
        }
        catch (ChipSharpException)
        {
            return null;
        }
    }

    /// <summary>The ESP-IDF app: <see cref="Make"/> with the two mapped segments.</summary>
    public void Package(LinkedBinary binary, TargetDescription target, Stream output) => Package(binary, target, output, app: true);

    public void PackageVariant(string suffix, LinkedBinary binary, TargetDescription target, Stream output)
    {
        if (suffix != RomSuffix)
        {
            throw new NotSupportedException($"The esp image has no variant '{suffix}'.");
        }

        Package(binary, target, output, app: false);
    }

    private static void Package(LinkedBinary binary, TargetDescription target, Stream output, bool app)
    {
        ArgumentNullException.ThrowIfNull(binary);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(output);

        var elfSha256 = SHA256.HashData(File.ReadAllBytes(binary.Path));
        var image = Make(ElfFile.Read(binary.Path), target, binary.Path, Path.GetFileNameWithoutExtension(binary.Path), elfSha256, app);
        output.Write(image.Write());
    }

    /// <summary>
    /// The image of <paramref name="elf"/> for <paramref name="target"/>; <paramref name="path"/> names it in errors.
    /// The segments are esptool elf2image's (<c>--use-segments</c>): each loadable program header with file bytes and a
    /// load address, padded to 4 bytes, those that follow each other in the .elf and touch, in memory of the same types
    /// (<see cref="EspChip.MemoryMap"/>), made one, then in address order. When the program starts with ESP-IDF's
    /// application description (<see cref="EspAppDescription"/>, the first 256 bytes of its first segment: the target's
    /// "link.head" section), the image is also an app ESP-IDF's bootloader accepts (<see cref="EspIdfBootloaderRules"/>):
    /// the description gets <paramref name="projectName"/> and the .elf's <paramref name="elfSha256"/>. With
    /// <paramref name="app"/> (the image ESP-IDF's bootloader starts, at flash offset 0x10000) the loaded segments must be
    /// clear of the bootloader's own RAM (<see cref="EspChip.BootloaderRam"/>), and two zero-length segments at
    /// flash-mapped addresses follow (the bootloader maps two: the C5's asserts there are exactly two in its one range, the
    /// ESP32's and the S3's need one DROM and one IROM segment; the program has nothing mapped). Without it (the ROM-direct
    /// image) the segments are only the program's, as esptool's elf2image makes them.
    /// </summary>
    public static EspImage Make(ElfFile elf, TargetDescription target, string path, string? projectName = null, byte[]? elfSha256 = null,
        bool app = true)
    {
        ArgumentNullException.ThrowIfNull(elf);
        ArgumentNullException.ThrowIfNull(target);

        var chip = EspChip.For(target);
        var flashMode = Choice(target, "esp.flashMode", Modes, null);
        var size = Choice(target, "esp.flashSize", Sizes, null);
        var frequency = Choice(target, "esp.flashFreq", chip.FlashFrequencies, chip);
        var regions = Regions(target);
        var windows = FlashWindows(target);

        // each segment with the number of the .elf's bytes in it (the rest is padding); the program's code and constants in
        // the flash's windows (a program too big for the SRAM: link.flash) apart, as the cache maps them, the ROM loads none
        var loaded = new List<(EspSegment Segment, int Bytes)>();
        var mapped = new List<EspSegment>();
        foreach (var segment in elf.Segments.Where(s => s.Data.Length > 0 && s.PhysicalAddress != 0))
        {
            var start = (ulong)segment.PhysicalAddress;
            var end = start + (ulong)segment.Data.Length;
            if (windows.Any(r => start >= r.Region.Origin && end <= r.Region.End) && chip.IsMapped(segment.PhysicalAddress))
            {
                mapped.Add(new EspSegment(segment.PhysicalAddress, Padded(segment.Data)));
                continue;
            }

            if (!regions.Any(r => start >= r.Region.Origin && end <= r.Region.End))
            {
                throw new ChipSharpException(
                    $"'{path}' loads {segment.Data.Length} bytes at 0x{start:x8}-0x{end - 1:x8}, which is not inside the " +
                    (regions.Count == 1
                        ? $"SRAM the {target.Name}'s ROM loads an image into (0x{regions[0].Region.Origin:x8}-0x{regions[0].Region.End - 1:x8}: above " +
                          "that is the ROM's own stack and data while it boots)."
                        : $"RAM the {target.Name}'s ROM loads an image into ({string.Join(", ", regions.Select(r => $"{r.Name} 0x{r.Region.Origin:x8}-0x{r.Region.End - 1:x8}"))}: " +
                          "the target's link.code and link.data regions)."));
            }

            // esptool's ImageSegment pads every segment with a load address to 4 bytes as it reads it
            loaded.Add((new EspSegment(segment.PhysicalAddress, Padded(segment.Data)), segment.Data.Length));
        }

        // as esptool does (merge_adjacent_segments): in the .elf's order, a segment that ends where the next one starts,
        // in memory of the same types, takes it in; then in address order (ESP32FirmwareImage.save)
        for (var i = loaded.Count - 1; i > 0; i--)
        {
            var (previous, next) = (loaded[i - 1].Segment, loaded[i]);
            if ((ulong)previous.Address + (ulong)previous.Data.Length == next.Segment.Address
                && chip.MemoryTypes(previous.Address).SequenceEqual(chip.MemoryTypes(next.Segment.Address)))
            {
                loaded[i - 1] = (new EspSegment(previous.Address, [.. previous.Data, .. next.Segment.Data]), previous.Data.Length + next.Bytes);
                loaded.RemoveAt(i);
            }
        }

        loaded = [.. loaded.OrderBy(s => s.Segment.Address)];
        var segments = loaded.Select(s => s.Segment).ToList();
        if (segments.Count == 0)
        {
            throw new ChipSharpException($"'{path}' has nothing to load: no segment has any bytes.");
        }

        if (segments.Count > EspImage.MaxSegments)
        {
            throw new ChipSharpException(
                $"'{path}' has {segments.Count} loadable segments; the ROM loads at most {EspImage.MaxSegments}.");
        }

        CheckRomLoad(loaded, chip, path);
        if (!chip.Executable.Any(r => r.Contains(elf.Entry)))
        {
            throw new ChipSharpException(
                $"'{path}' starts at 0x{elf.Entry:x8}, which is not in RAM the {chip.Name} runs code from " +
                $"({string.Join(", ", chip.Executable.Select(r => $"{r.Name} {r}"))}): the ROM jumps there.");
        }

        if (EspAppDescription.IsPresent(segments[0].Data))
        {
            segments = IdfApp(segments, chip, path, projectName, elfSha256, app, placeholders: mapped.Count == 0);
        }

        IReadOnlyList<EspSegment> hidden = [];
        if (mapped.Count > 0)
        {
            (segments, hidden) = Mapped(segments, mapped, chip, target, path, app);
        }

        return new EspImage
        {
            FlashMode = flashMode,
            FlashSizeAndFrequency = (byte)(size | frequency),
            Entry = elf.Entry,
            ChipId = chip.ChipId,
            MinRevision = (byte)Number(target, "esp.minRev", byte.MaxValue),
            MinRevisionFull = (ushort)Number(target, "esp.minRevFull", ushort.MaxValue),
            MaxRevisionFull = target.Setting("esp.maxRevFull") is null ? ushort.MaxValue : (ushort)Number(target, "esp.maxRevFull", ushort.MaxValue),
            Segments = segments,
            Hidden = hidden,
        };
    }

    /// <summary>
    /// The flash-mapped segments placed in an image whose loaded segments are <paramref name="ram"/>: each (from the
    /// highest address down, as esptool's elf2image --ram-only-header writes them) after a padding segment (address 0)
    /// that puts its bytes at a flash offset whose remainder in the MMU's 64 KB page is its address' (what the cache maps
    /// and ESP-IDF's bootloader checks: verify_segment_header), with the image at the flash offset it is written to (the
    /// ROM's boot offset, or 0x10000 for the app). In the app (<paramref name="app"/>) they are segments the header counts:
    /// ESP-IDF's bootloader checks them with the others and maps them (unpack_load_app; a kind of the two the program has
    /// none of is mapped as a segment of no bytes, as an app's are without code in the flash). In the ROM-direct image they
    /// come after the checksum and the SHA-256 of what the ROM loads, the header counting the RAM's only
    /// (<see cref="EspImage.Hidden"/>): the ROM loads those, checks them and jumps to the program, whose start-up maps
    /// the others itself (esptool's --ram-only-header leaves the SHA-256 out, which the C6's ROM then calls a failed
    /// comparison, booting anyway). The image must fit in the board's flash
    /// ("esp.flashSize").
    /// </summary>
    private static (List<EspSegment> Counted, IReadOnlyList<EspSegment> Hidden) Mapped(List<EspSegment> ram,
        List<EspSegment> mapped, EspChip chip, TargetDescription target, string path, bool app)
    {
        var flash = new List<EspSegment>(mapped);
        if (app)
        {
            // ESP-IDF's bootloader maps a DROM and an IROM segment (two in the one range of the C5 and the C6)
            var kinds = chip.SharedFlashMapping
                ? new[] { (chip.DromPage, flash.Count == 0), (chip.IromPage, flash.Count < 2) }
                : new[] { (chip.DromPage, !flash.Any(s => chip.Drom.Contains(s.Address))), (chip.IromPage, !flash.Any(s => chip.Irom.Contains(s.Address))) };
            foreach (var (kindPage, _) in kinds.Where(kind => kind.Item2))
            {
                flash.Add(new EspSegment(kindPage + EmptyMappedOffset, []));
            }
        }

        flash = [.. flash.OrderByDescending(s => s.Address)];
        var page = chip.MmuPageSize;
        var imageOffset = app ? AppOffset : RomBase(target, chip);
        var counted = new List<EspSegment>(ram);
        var hidden = new List<EspSegment>();
        var position = EspImage.NextHeader(ram, hidden: !app, digest: !app);
        foreach (var segment in flash)
        {
            // the padding segment's header and bytes, then the segment's header: its bytes at the address' place in the page
            var padding = (uint)((segment.Address - imageOffset - position - 2u * EspImage.SegmentHeaderSize) % page);
            (app ? counted : hidden).Add(new EspSegment(0, new byte[padding]));
            (app ? counted : hidden).Add(segment);
            position += 2u * EspImage.SegmentHeaderSize + padding + (uint)segment.Data.Length;
        }

        if (counted.Count > EspImage.MaxSegments)
        {
            throw new ChipSharpException($"'{path}' has {counted.Count} segments with the flash-mapped ones and their padding, " +
                $"more than the {EspImage.MaxSegments} an image may have.");
        }

        var text = target.Setting("esp.flashSize") ?? "";
        var flashSize = Sizes.TryGetValue(text, out var code)
            ? 0x100000UL << (code >> 4)
            : ulong.MaxValue;
        var end = imageOffset + (ulong)position + (app ? 16UL + EspImage.DigestSize : 0UL);
        return end <= flashSize
            ? (counted, hidden)
            : throw new ChipSharpException($"'{path}' does not fit in the {target.Name}'s {text} of flash ('esp.flashSize'): its " +
                $"{(app ? "app" : "ROM-direct image")} at 0x{imageOffset:x} runs to 0x{end:x}, with its code and constants in the " +
                "flash.");
    }

    /// <summary>Where ESP-IDF's bootloader starts an app: the single-app partition table's factory app.</summary>
    private const uint AppOffset = 0x10000;

    /// <summary>Where in its page a flash-mapped segment of no bytes goes (ESP-IDF's first DROM and IROM byte: 0x20).</summary>
    private const uint EmptyMappedOffset = 0x20;

    /// <summary>Where the ROM-direct image is written: the target's "esptool.offset", else its chip's boot offset.</summary>
    private static uint RomBase(TargetDescription target, EspChip chip) =>
        target.Setting("esptool.offset") is { } text ? Number(target, "esptool.offset", uint.MaxValue) : chip.RomBootOffset;

    /// <summary>
    /// The windows the cache shows the flash at, where the program's code and constants are when it runs them from there:
    /// the target's "link.flash.code" and "link.flash.constants" regions; none for a target without "link.flash".
    /// </summary>
    private static List<(string Name, MemoryRegion Region)> FlashWindows(TargetDescription target)
    {
        var windows = new List<(string Name, MemoryRegion Region)>();
        foreach (var key in new[] { "link.flash.code", "link.flash.constants" })
        {
            if (target.Setting(key) is { } name && target.Memory.TryGetValue(name, out var region))
            {
                windows.Add((name, region));
            }
        }

        return windows;
    }

    /// <summary>The target's regions the image's segments may load into: "link.code"'s and, when another, "link.data"'s.</summary>
    private static List<(string Name, MemoryRegion Region)> Regions(TargetDescription target)
    {
        var code = target.Setting("link.code") is { } name && target.Memory.TryGetValue(name, out var found)
            ? (name, found)
            : throw new ChipSharpException(
                $"Target '{target.Name}': 'link.code' must name the memory region the image's segments load into.");
        var regions = new List<(string Name, MemoryRegion Region)> { code };
        if (target.Setting("link.data") is { } dataName && dataName != code.name && target.Memory.TryGetValue(dataName, out var data))
        {
            regions.Add((dataName, data));
        }

        return regions;
    }

    /// <summary>
    /// Every segment where the chip's ROM can load it (not over its own data and stack while it boots), and no two over
    /// the same memory (the S3's and the ESP32's SRAM is on both buses, at different addresses), counting the .elf's own
    /// bytes of each (a segment's padding, which the next one loaded overwrites, may reach into it, as esptool's images do).
    /// </summary>
    private static void CheckRomLoad(List<(EspSegment Segment, int Bytes)> loaded, EspChip chip, string path)
    {
        foreach (var (segment, _) in loaded)
        {
            var (start, end) = (segment.Address, (ulong)segment.Address + (ulong)segment.Data.Length);
            if (!chip.RomLoad.Any(r => r.Holds(start, end)))
            {
                throw new ChipSharpException(
                    $"'{path}' loads {segment.Data.Length} bytes at 0x{start:x8}-0x{end - 1:x8}, where the {chip.Name}'s ROM cannot " +
                    $"load an image: it loads into {string.Join(", ", chip.RomLoad.Select(r => $"{r.Name} {r}"))} (the rest " +
                    "is its own data and stack while it boots, or not RAM).");
            }
        }

        // each segment where it is on the data bus: an IRAM address that is also DRAM as its DRAM address
        var spans = new List<(EspSegment Segment, int Bytes, ulong Start, ulong End)>();
        foreach (var (segment, bytes) in loaded)
        {
            ulong start = segment.Address, end = (ulong)segment.Address + (ulong)bytes;
            if (chip.Aliases.Where(a => a.Iram.Holds(start, end)).Select(a => (EspAlias?)a).FirstOrDefault() is { } alias)
            {
                (start, end) = alias.ToDram(start, end);
            }

            spans.Add((segment, bytes, start, end));
        }

        spans = [.. spans.OrderBy(s => s.Start)];
        for (var i = 1; i < spans.Count; i++)
        {
            if (spans[i].Start < spans[i - 1].End)
            {
                var (a, b) = spans[i - 1].Segment.Address < spans[i].Segment.Address ? (spans[i - 1], spans[i]) : (spans[i], spans[i - 1]);
                throw new ChipSharpException(
                    $"'{path}' loads 0x{a.Segment.Address:x8}-0x{a.Segment.Address + (uint)a.Bytes - 1:x8} and 0x{b.Segment.Address:x8}-" +
                    $"0x{b.Segment.Address + (uint)b.Bytes - 1:x8}, which are the same memory of the {chip.Name} (its SRAM is " +
                    "on the data bus and the instruction bus at different addresses): the one loaded second would overwrite the other.");
            }
        }
    }

    /// <summary>
    /// The segments of an app for ESP-IDF's bootloader: the description filled in, the copied segments checked against the
    /// bootloader's own RAM, and the two mapped segments its unpack_load_app needs (EspIdfBootloaderRules).
    /// </summary>
    private static List<EspSegment> IdfApp(List<EspSegment> segments, EspChip chip, string path, string? projectName, byte[]? elfSha256, bool app,
        bool placeholders = true)
    {
        var result = segments.Select(s => new EspSegment(s.Address, s.Data)).ToList();
        result[0] = new EspSegment(result[0].Address, EspAppDescription.Fill(result[0].Data, projectName, elfSha256));
        if (!app)
        {
            return result;
        }

        foreach (var segment in segments)
        {
            var (start, end) = ((ulong)segment.Address, (ulong)segment.Address + (ulong)segment.Data.Length);
            foreach (var reserved in chip.BootloaderRam.Where(r => r.Overlaps(start, end)))
            {
                const string Behind = "behind ESP-IDF's bootloader (Wokwi, or a devkit with its factory bootloader)";
                throw new ChipSharpException(start < reserved.Start
                    ? $"'{path}' loads up to 0x{end - 1:x8}, but {Behind} the image may only load below 0x{reserved.Start:x8}, " +
                      $"where the bootloader's {reserved.Name} starts (loading over it would overwrite the bootloader as it copies " +
                      $"the image): {reserved.Start - start} bytes from 0x{start:x8} at most. A program this big cannot be an ESP-IDF " +
                      "app (the build makes both images)."
                    : $"'{path}' loads 0x{start:x8}-0x{end - 1:x8}, into the bootloader's {reserved.Name}, 0x{reserved.Start:x8}-" +
                      $"0x{reserved.End - 1:x8}: {Behind} the image may not load there (it would overwrite the bootloader as it copies " +
                      "the image). Such a program cannot be an ESP-IDF app (the build makes both images).");
            }
        }

        if (!placeholders)
        {
            return result; // the program's own code and constants in the flash are the mapped segments (Mapped)
        }

        // each mapped segment's data sits at an offset in its 64 KB flash page that is its address' offset in the MMU
        // page (esp_image_format.c, verify_segment_header), and reaches into the page (a range of 0 bytes asserts on the
        // C5 and the S3; all chips get the same shape)
        var page = chip.MmuPageSize;
        var first = (uint)(EspImage.HeaderSize + EspImage.ExtendedHeaderSize
            + result.Sum(s => EspImage.SegmentHeaderSize + (s.Data.Length + 3) / 4 * 4) + EspImage.SegmentHeaderSize);
        if (first % page == 0 || (first + EspImage.SegmentHeaderSize) % page == 0)
        {
            // (the one image in 8192 that would put a mapped segment's data at a page's start: a padding segment, as
            // esptool pads, at address 0, which the bootloader neither copies nor maps, moves them 12 bytes on; more
            // bytes in a copied segment could reach the memory after it)
            result.Add(new EspSegment(0, new byte[4]));
            first += EspImage.SegmentHeaderSize + 4;
        }

        result.Add(new EspSegment(chip.DromPage + first % page, []));
        result.Add(new EspSegment(chip.IromPage + (first + EspImage.SegmentHeaderSize) % page, []));

        return result.Count <= EspImage.MaxSegments
            ? result
            : throw new ChipSharpException(
                $"'{path}' has {segments.Count} loadable segments; with the two mapped segments ESP-IDF's bootloader needs that is " +
                $"{result.Count}, more than the {EspImage.MaxSegments} an image may have.");
    }

    private static byte[] Padded(byte[] data) => data.Length % 4 == 0 ? data : [.. data, .. new byte[4 - data.Length % 4]];

    private static uint Number(TargetDescription target, string key, uint max)
    {
        if (target.Setting(key) is not { } text)
        {
            return 0U;
        }

        var digits = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        var style = digits.Length == text.Length ? NumberStyles.None : NumberStyles.AllowHexSpecifier;
        return uint.TryParse(digits, style, CultureInfo.InvariantCulture, out var value) && value <= max
            ? value
            : throw new ChipSharpException(
                string.Create(CultureInfo.InvariantCulture, $"Target '{target.Name}': '{key}' is \"{text}\"; write a number up to {max}."));
    }

    private static byte Choice(TargetDescription target, string key, IReadOnlyDictionary<string, byte> choices, EspChip? chip)
    {
        var whose = chip is null ? "" : $" (the {chip.Name}'s)";
        var text = target.Setting(key) ?? throw new ChipSharpException(
            $"Target '{target.Name}': '{key}' is missing; write one of {string.Join(", ", choices.Keys)}{whose}.");
        return choices.TryGetValue(text, out var value)
            ? value
            : throw new ChipSharpException(
                $"Target '{target.Name}': '{key}' is \"{text}\"; write one of {string.Join(", ", choices.Keys)}{whose}.");
    }
}

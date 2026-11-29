using ChipSharp.Abstractions;

namespace ChipSharp.Image.Esp;

/// <summary>
/// What ESP-IDF's second-stage bootloader (release/v5.5) checks of an app image before it starts it, on each chip of
/// <see cref="EspChip"/> (the chip's own values: its id, its flash-mapped ranges, its RAM and its own part of it), each rule
/// with the source it comes from, so an image that passes <see cref="Check(ReadOnlySpan{byte}, EspChip, uint, uint)"/>
/// boots behind it (Wokwi's flow, or a devkit still flashed with its factory bootloader: the app at flash offset 0x10000).
/// The ROM, which loads ChipSharp's ROM-direct image from its boot offset itself, checks none of these; they only add to
/// what the image has.
/// <list type="bullet">
/// <item>esp_image_format.c, verify_image_header: magic 0xE9; bootloader_common_loader.c, check_chip_validity: the chip id
/// is the chip's (CONFIG_IDF_FIRMWARE_CHIP_ID: 23 on the C5, 0 on the ESP32, 9 on the S3); check_chip_revision_validity:
/// the chip's revision is at least the image's minimum, and at most its maximum unless that is unset (IS_FIELD_SET: not 0
/// and not 65535); at most 16 segments.</item>
/// <item>verify_segment_header: every length a multiple of 4, below 16 MB; segment 0 at least 256 bytes (the
/// <see cref="EspAppDescription"/>: "too short for app description"); where the MMU page size is configurable
/// (SOC_MMU_PAGE_SIZE_CONFIGURABLE: the C5, not the ESP32 or the S3) segment 0 starts with its magic word 0xABCD5432
/// ("Failed to fetch app description header!") and its page size is read; a segment at an address mapped from flash
/// (should_map: SOC_DROM_LOW-HIGH or SOC_IROM_LOW-HIGH) has its data at the same offset in an MMU page (64 KB) as its
/// load address.</item>
/// <item>process_segment_data: on all but the ESP32, bootloader_common_check_efuse_blk_validity on segment 0's
/// description: the chip's eFuse block revision at least min_efuse_blk_rev_full and at most max_efuse_blk_rev_full, each
/// ignored when unset.</item>
/// <item>process_segment, verify_load_addresses: a segment the bootloader copies (not mapped, load address from
/// 0x10000000) lies in its DRAM, IRAM or RTC memory (<see cref="EspChip.BootloaderLoad"/>), and not over the bootloader's
/// own RAM while it runs (<see cref="EspChip.BootloaderRam"/>: its loader code, its data and its stack with 32 KB below
/// it; on the C5 all of its SRAM from bootloader_iram_seg_start).</item>
/// <item>process_checksum, process_appended_hash_and_sig, verify_simple_hash: the checksum byte, the appended SHA-256 and
/// the image's length within its partition.</item>
/// <item>bootloader_utility.c, unpack_load_app: on the C5 (SOC_MMU_DI_VADDR_SHARED) exactly two segments mapped from flash
/// (<c>assert(rom_index == 2)</c>); on the ESP32 and the S3 one DROM and one IROM segment (set_cache_and_start_app maps
/// address 0 without one, and cache_ll_l1_get_bus or mmu_hal_map_region asserts); on the C5 and the S3 each reaching
/// into its MMU page (a mapped range of 0 bytes asserts); the entry point (called as a function) in a copied
/// segment.</item>
/// </list>
/// The constants are the ESP32-C5's (<see cref="EspChip.Esp32c5"/>), which the overloads without a chip check.
/// </summary>
public static class EspIdfBootloaderRules
{
    /// <summary>The ESP32-C5's chip id in an image header: esptool's IMAGE_CHIP_ID, CONFIG_IDF_FIRMWARE_CHIP_ID.</summary>
    public const int ChipId = 23;

    /// <summary>The 64 KB MMU page ESP-IDF maps flash in on the C5 (SPI_FLASH_MMU_PAGE_SIZE, mmu_page_size 16).</summary>
    public const uint MmuPageSize = 0x10000;

    /// <summary>soc.h: SOC_IROM_LOW and SOC_IROM_HIGH (SOC_DROM_* the same: the instruction and data addresses are shared).</summary>
    public const uint FlashMapStart = 0x42000000, FlashMapEnd = 0x44000000;

    /// <summary>soc.h: SOC_IRAM_LOW/SOC_DRAM_LOW and _HIGH: the 384 KB of HP SRAM.</summary>
    public const uint SramStart = 0x40800000, SramEnd = 0x40860000;

    /// <summary>soc.h: SOC_RTC_IRAM_LOW and _HIGH (16 KB of LP memory).</summary>
    public const uint LpStart = 0x50000000, LpEnd = 0x50004000;

    /// <summary>
    /// Where the C5 bootloader's own SRAM begins while it loads an app (bootloader.ld: bootloader_iram_seg_start, the
    /// lowest of its regions) and ends (soc.h SOC_ROM_STACK_START, where the stack the check protects ends): an app
    /// segment that reaches into it would overwrite the bootloader as it copies.
    /// </summary>
    public const uint BootloaderRamStart = 0x4084bba0, BootloaderRamEnd = 0x4085e5a0;

    /// <summary>The default partition table's app partition: factory at 0x10000, 1 MB.</summary>
    public const uint DefaultAppOffset = 0x10000, DefaultAppSize = 0x100000;

    public const int MaxSegments = 16;

    /// <summary>esp_image_format.h: ESP_IMAGE_MAX_FLASH_ADDR_SIZE, a segment is shorter than 16 MB.</summary>
    public const uint MaxSegmentSize = 0x1000000;

    /// <summary>Whether a segment's load address is one the C5's bootloader maps from flash (should_map) and does not copy.</summary>
    public static bool IsMapped(uint address) => EspChip.Esp32c5.IsMapped(address);

    /// <summary>ESP-IDF's IS_FIELD_SET: a revision field that is neither 0 nor 65535 says something.</summary>
    public static bool IsFieldSet(uint revision) => revision is not (0 or 65535);

    /// <summary>
    /// Whether the bootloader accepts the image on a chip whose revision is <paramref name="revision"/> (major * 100 +
    /// minor) and whose eFuse block revision is <paramref name="blockRevision"/>; the violations otherwise.
    /// </summary>
    public static IReadOnlyList<string> CheckRevisions(EspImage image, EspAppDescription description, uint revision, uint blockRevision) =>
        CheckRevisions(image, description, revision, blockRevision, EspChip.Esp32c5);

    /// <inheritdoc cref="CheckRevisions(EspImage, EspAppDescription, uint, uint)"/>
    /// <param name="chip">Whose bootloader: the ESP32's checks no eFuse block revision.</param>
    public static IReadOnlyList<string> CheckRevisions(EspImage image, EspAppDescription description, uint revision, uint blockRevision,
        EspChip chip)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(chip);
        // the bootloader's own words (bootloader_common_loader.c, its log tag boot_comm; the same in v5.5 and v6.1)
        var found = new List<string>();
        var chipIs = $"v{revision / 100}.{revision % 100}";
        if (revision < image.MinRevisionFull)
        {
            found.Add($"chip revision check failed. Required >= v{image.MinRevisionFull / 100}.{image.MinRevisionFull % 100}, found {chipIs}.");
        }

        if (IsFieldSet(image.MaxRevisionFull) && revision > image.MaxRevisionFull)
        {
            found.Add($"chip revision check failed. Required <= v{image.MaxRevisionFull / 100}.{image.MaxRevisionFull % 100}, found {chipIs}.");
        }

        if (!chip.ChecksEfuseBlockRevision)
        {
            return found;
        }

        var min = description.MinEfuseBlockRevision;
        var max = description.MaxEfuseBlockRevision;
        if (IsFieldSet(min) && blockRevision < min)
        {
            found.Add($"Image requires efuse blk rev >= v{min / 100}.{min % 100}, but chip is v{blockRevision / 100}.{blockRevision % 100}");
        }

        if (IsFieldSet(max) && blockRevision > max)
        {
            found.Add($"Image requires efuse blk rev <= v{max / 100}.{max % 100}, but chip is v{blockRevision / 100}.{blockRevision % 100}");
        }

        return found;
    }

    /// <summary>Every rule above for the ESP32-C5 (<see cref="Check(ReadOnlySpan{byte}, EspChip, uint, uint)"/>).</summary>
    public static IReadOnlyList<string> Check(ReadOnlySpan<byte> bytes, uint offset = DefaultAppOffset, uint partitionSize = DefaultAppSize) =>
        Check(bytes, EspChip.Esp32c5, offset, partitionSize);

    /// <summary>
    /// Every rule above, for the image in <paramref name="bytes"/> placed at flash offset <paramref name="offset"/> in a
    /// partition of <paramref name="partitionSize"/> bytes, behind <paramref name="chip"/>'s bootloader. The list is empty
    /// when the bootloader accepts the image (on every chip revision and eFuse block revision), else it says what it would
    /// refuse and why.
    /// </summary>
    public static IReadOnlyList<string> Check(ReadOnlySpan<byte> bytes, EspChip chip, uint offset = DefaultAppOffset,
        uint partitionSize = DefaultAppSize)
    {
        ArgumentNullException.ThrowIfNull(chip);
        var found = new List<string>();
        EspImage image;
        try
        {
            image = EspImage.Read(bytes); // magic 0xE9, the checksum and the appended SHA-256
        }
        catch (ChipSharpException e)
        {
            return [e.Message];
        }

        if (!image.DigestAppended)
        {
            found.Add("the image has no appended SHA-256 (hash_appended 0): the bootloader would not verify it.");
        }

        if (bytes.Length > partitionSize)
        {
            found.Add($"Image length {bytes.Length} doesn't fit in partition length {partitionSize}");
        }

        if (image.Segments.Count > MaxSegments)
        {
            found.Add($"segment count {image.Segments.Count} exceeds max {MaxSegments}");
        }

        if (image.ChipId != chip.ChipId)
        {
            found.Add($"mismatch chip ID, expected {chip.ChipId}, found {image.ChipId}");
        }

        var segments = image.Segments;
        if (segments.Count == 0 || segments[0].Data.Length < EspAppDescription.Size)
        {
            found.Add(segments.Count > 0
                ? $"Segment 0: length 0x{segments[0].Data.Length:x} is too short for app description"
                : "Failed to fetch app description header! (the image has no segment 0)");
        }
        else if (chip.ReadsDescription && !EspAppDescription.IsPresent(segments[0].Data))
        {
            found.Add("Failed to fetch app description header! (segment 0 must start with the magic word 0xABCD5432)");
        }
        else
        {
            // the eFuse block revisions are read from segment 0's first bytes as a description, whatever they are
            var description = EspAppDescription.Read(segments[0].Data);
            // every revision a chip can have: the image must run on all of them (the bootloader checks the chip's own)
            foreach (var revision in new uint[] { 0, 1, 100, 101, 102, 200, 300, 301, 65534 })
            {
                foreach (var message in CheckRevisions(image, description, revision, revision, chip))
                {
                    if (!found.Contains(message))
                    {
                        found.Add(message);
                    }
                }
            }

            if (chip.ReadsDescription && description.MmuPageSizeLog2 != 16)
            {
                found.Add($"MMU page size mismatch: the description says 2^{description.MmuPageSizeLog2}, the bootloader is built for 0x{chip.MmuPageSize:x}");
            }
        }

        // the segments' data in flash: after the 24 bytes of headers, each after its 8-byte header
        var dataOffset = offset + (uint)(EspImage.HeaderSize + EspImage.ExtendedHeaderSize);
        var (mapped, drom, irom) = (0, 0, 0);
        var entryCopied = false;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            dataOffset += EspImage.SegmentHeaderSize;
            var start = segment.Address;
            var length = (uint)segment.Data.Length;
            var end = (ulong)start + length;
            if (length % 4 != 0 || length >= MaxSegmentSize)
            {
                found.Add($"invalid segment length 0x{length:x}");
            }

            if (chip.IsMapped(start))
            {
                mapped++;
                var range = chip.Drom.Contains(start) ? chip.Drom : chip.Irom;
                drom += chip.Drom.Contains(start) ? 1 : 0;
                irom += chip.Irom.Contains(start) ? 1 : 0;
                if (dataOffset % chip.MmuPageSize != start % chip.MmuPageSize)
                {
                    found.Add($"Segment {i} load address 0x{start:x8}, doesn't match data 0x{dataOffset:x8}");
                }

                if (chip.AssertsEmptyMappedRange && start % chip.MmuPageSize + length == 0)
                {
                    found.Add($"Segment {i}: a mapped range of 0 bytes at the start of its MMU page (the {chip.Name}'s bootloader asserts)");
                }

                if (end > range.End)
                {
                    found.Add($"Segment {i} 0x{start:x8}-0x{end:x8} invalid: bad load address range");
                }
            }
            else if (start >= 0x10000000 && length > 0)
            {
                if (!chip.BootloaderLoad.Any(r => r.Holds(start, end)))
                {
                    found.Add($"Segment {i} 0x{start:x8}-0x{end:x8} invalid: bad load address range");
                }
                else if (chip.BootloaderRam.Where(r => r.Overlaps(start, end)).Select(r => (EspRange?)r).FirstOrDefault() is { } reserved)
                {
                    found.Add($"Segment {i} 0x{start:x8}-0x{end:x8} invalid: overlaps the bootloader's {reserved.Name} " +
                        $"(0x{reserved.Start:x8}-0x{reserved.End:x8})");
                }

                entryCopied |= chip.Executable.Any(r => r.Holds(start, end)) && image.Entry >= start && image.Entry < end;
            }

            dataOffset += length;
        }

        if (chip.SharedFlashMapping)
        {
            if (mapped != 2)
            {
                found.Add($"assert failed: unpack_load_app (rom_index == 2): the image has {mapped} segments mapped from flash " +
                    $"({chip.Drom}), the {chip.Name}'s bootloader needs exactly 2");
            }
        }
        else
        {
            foreach (var (count, range) in new[] { (drom, chip.Drom), (irom, chip.Irom) })
            {
                if (count == 0)
                {
                    found.Add($"no segment is mapped from flash at {range.Name} ({range}): unpack_load_app needs one {chip.Drom.Name} and " +
                        $"one {chip.Irom.Name} segment, without it set_cache_and_start_app maps address 0 and the {chip.Name}'s bootloader asserts");
                }
                else if (count > 1)
                {
                    found.Add($"{count} segments are mapped from flash at {range.Name} ({range}): unpack_load_app maps only the last " +
                        $"(\"Multiple {range.Name} segments in the image\")");
                }
            }
        }

        if (!entryCopied)
        {
            found.Add($"the entry point 0x{image.Entry:x8} is not in a segment the bootloader copies into RAM the {chip.Name} runs code from");
        }

        return found;
    }
}

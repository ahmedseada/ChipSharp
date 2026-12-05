using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Image.Esp;
using ChipSharp.Targets;
using ChipSharp.Tests.Esp32c5;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.EspImages;

/// <summary>
/// The image format "esp" for the ESP32 and the ESP32-S3, with the chips' differences as data (<see cref="EspChip"/>):
/// the headers of a known .elf for each (the chip id, the flash settings, the segments, esptool's merging), the RAM the
/// ROM loads a ROM-direct image into, and the ESP-IDF app's two flash-mapped segments and the bootloader's rules on each
/// chip (release/v5.5's esp_image_format.c, bootloader_utility.c and bootloader.ld). The test boards are
/// <see cref="XtensaTestChip"/>'s; no toolchain is needed.
/// </summary>
public sealed class XtensaImageTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetLoader Boards() => XtensaTestChip.Boards(Path.Combine(_scratch, "targets"));

    private TargetDescription Board(string chip) => Boards().Load(XtensaTestChip.Named(chip).Target);

    /// <summary>A first segment: the description as esp32c5_app_desc.c has it, then <paramref name="code"/>.</summary>
    internal static byte[] Described(params byte[] code)
    {
        var bytes = new byte[256 + code.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, EspAppDescription.MagicWord);
        Encoding.ASCII.GetBytes("1.0").CopyTo(bytes, 16);
        Encoding.ASCII.GetBytes("ChipSharp").CopyTo(bytes, 112);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(178), 65535);
        bytes[180] = 16;
        code.CopyTo(bytes, 256);
        return bytes;
    }

    [Fact]
    public void Each_chip_has_its_id_its_ROMs_boot_offset_and_its_flash_ranges_as_esptool_and_ESP_IDF_give_them()
    {
        // esptool's targets: IMAGE_CHIP_ID and BOOTLOADER_FLASH_OFFSET
        Assert.Equal([(23, 0x2000u, "esp32c5"), (0, 0x1000u, "esp32"), (9, 0x0u, "esp32s3"), (13, 0x0u, "esp32c6"), (5, 0x0u, "esp32c3")],
            EspChip.All.Select(c => ((int)c.ChipId, c.RomBootOffset, c.Esptool)));
        Assert.Same(EspChip.Esp32, EspChip.ById(0));
        Assert.Same(EspChip.Esp32s3, EspChip.ById(9));
        Assert.Same(EspChip.Esp32c3, EspChip.ById(5));
        Assert.Null(EspChip.ById(16)); // the ESP32-H2's, which ChipSharp has not
        Assert.Equal(["0x2000", "0x1000", "0x0", "0x0", "0x0"], EspChip.All.Select(c => EspChip.Offset(c.RomBootOffset)));
        // FLASH_FREQUENCY: the ESP32's (the S3 has the same), with 26 MHz; the C5's without
        Assert.Equal([("80m", 0xF), ("40m", 0x0), ("26m", 0x1), ("20m", 0x2)], EspChip.Esp32.FlashFrequencies.Select(f => (f.Key, (int)f.Value)));
        Assert.Same(EspChip.Esp32.FlashFrequencies, EspChip.Esp32s3.FlashFrequencies);
        Assert.Same(EspChip.Esp32.FlashFrequencies, EspChip.Esp32c3.FlashFrequencies);
        Assert.False(EspChip.Esp32c5.FlashFrequencies.ContainsKey("26m"));

        // soc.h: SOC_DROM_LOW-HIGH and SOC_IROM_LOW-HIGH; the C5's are one range (SOC_MMU_DI_VADDR_SHARED)
        Assert.Equal((0x3F400000u, 0x3F800000u, 0x400D0000u, 0x40400000u),
            (EspChip.Esp32.Drom.Start, EspChip.Esp32.Drom.End, EspChip.Esp32.Irom.Start, EspChip.Esp32.Irom.End));
        Assert.Equal((0x3C000000u, 0x3E000000u, 0x42000000u, 0x44000000u),
            (EspChip.Esp32s3.Drom.Start, EspChip.Esp32s3.Drom.End, EspChip.Esp32s3.Irom.Start, EspChip.Esp32s3.Irom.End));
        Assert.Equal([true, false, false, true, false], EspChip.All.Select(c => c.SharedFlashMapping));
        Assert.True(EspChip.Esp32.IsMapped(0x3F400020) && EspChip.Esp32.IsMapped(0x400D0018) && !EspChip.Esp32.IsMapped(0x40080000));
        Assert.True(EspChip.Esp32s3.IsMapped(0x3C000020) && EspChip.Esp32s3.IsMapped(0x42000018) && !EspChip.Esp32s3.IsMapped(0x40378000));

        // esptool's MEMORY_MAP: what image-info prints as the memory types
        Assert.Equal(["BYTE_ACCESSIBLE", "DRAM"], EspChip.Esp32.MemoryTypes(0x3FFB0000));
        Assert.Equal(["BYTE_ACCESSIBLE", "DRAM", "DIRAM_DRAM"], EspChip.Esp32.MemoryTypes(0x3FFE8000));
        Assert.Equal(["IRAM"], EspChip.Esp32.MemoryTypes(0x40080000));
        Assert.Equal(["BYTE_ACCESSIBLE", "MEM_INTERNAL", "DRAM"], EspChip.Esp32s3.MemoryTypes(0x3FC90000));
        Assert.Equal(["MEM_INTERNAL", "IRAM"], EspChip.Esp32s3.MemoryTypes(0x40378000));

        // the S3's SRAM is DRAM and IRAM 0x6f0000 apart (bootloader.ld iram_dram_offset); the ESP32's SRAM1 word-reversed
        var s3 = EspChip.Esp32s3.Aliases.Single();
        Assert.Equal((0x3FC88000UL, 0x3FC88010UL), s3.ToDram(0x40378000, 0x40378010));
        var esp32 = EspChip.Esp32.Aliases.Single();
        Assert.Equal((0x3FFFFFF0UL, 0x40000000UL), esp32.ToDram(0x400A0000, 0x400A0010));
    }

    [Theory]
    [InlineData("esp32", 0, 0x3FFB0000u, 0x40080000u, 0x20)]   // 4 MB (0x20) at 40 MHz (0x0)
    [InlineData("esp32s3", 9, 0x3FC90000u, 0x40378000u, 0x3F)] // 8 MB (0x30) at 80 MHz (0xF)
    public void The_image_of_a_known_elf_has_the_chips_id_and_flash_settings_and_its_data_and_code_segments(string name, int chipId,
        uint dram, uint iram, int sizeAndFrequency)
    {
        byte[] data = [1, 2, 3, 4, 5, 6];                // 6 bytes: padded to 8
        byte[] code = [0xAA, 0xBB, 0xCC, 0xDD];
        // the code's segment first in the .elf: the image has them in address order, DRAM (0x3f...) first
        var elf = EspImageTests.Elf(iram, (iram, code), (dram, data));

        var bytes = EspImageFormat.Make(elf, Board(name), "known.elf").Write();

        // the header: magic, 2 segments, SPI mode dio (2), the board's size and frequency, the entry point
        Assert.Equal([0xE9, 2, 0x02, (byte)sizeAndFrequency], bytes[..4]);
        Assert.Equal(iram, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
        // the extended header: WP pin 0xEE (the flash's pins not remapped), drive strengths 0, the chip id, the legacy
        // minimum revision 0, the minimum revision 0, the maximum 65535, 4 reserved bytes, the hash appended
        Assert.Equal([0xEE, 0, 0, 0, (byte)chipId, 0, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 1], bytes[8..24]);
        // the data's segment, then the code's
        Assert.Equal(dram, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(24)));
        Assert.Equal([8, 0, 0, 0, 1, 2, 3, 4, 5, 6, 0, 0], bytes[28..40]);
        Assert.Equal(iram, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(40)));
        Assert.Equal([4, 0, 0, 0, 0xAA, 0xBB, 0xCC, 0xDD], bytes[44..52]);
        Assert.All(bytes[52..63], b => Assert.Equal(0, b));
        Assert.Equal((byte)(0xEF ^ 1 ^ 2 ^ 3 ^ 4 ^ 5 ^ 6 ^ 0xAA ^ 0xBB ^ 0xCC ^ 0xDD), bytes[63]);
        Assert.Equal(SHA256.HashData(bytes[..64]), bytes[64..]);

        var read = EspImage.Read(bytes);
        Assert.Equal((chipId, EspImage.WpPinDisabled), (read.ChipId, read.WpPin));
    }

    [Fact]
    public void Segments_are_merged_as_esptool_merges_them_in_the_elfs_order_padded_and_in_memory_of_one_kind()
    {
        var board = Board("esp32");
        EspImage Make(params (uint Address, byte[] Data)[] segments) =>
            EspImageFormat.Make(EspImageTests.Elf(0x40080000, segments), board, "merge.elf");

        // two that touch, in DRAM: one segment
        Assert.Equal([(0x3FFB0000u, 8)], Make((0x40080000, new byte[4]), (0x3FFB0000, new byte[4]), (0x3FFB0004, new byte[4]))
            .Segments.Where(s => s.Address < 0x40000000).Select(s => (s.Address, s.Data.Length)));
        // a 6-byte segment is 8 bytes, as esptool's ImageSegment pads it as it reads it: the next at +6 does not touch it
        Assert.Equal(3, Make((0x40080000, new byte[4]), (0x3FFB0000, new byte[6]), (0x3FFB0006, new byte[2])).Segments.Count);
        Assert.Equal(2, Make((0x40080000, new byte[4]), (0x3FFB0000, new byte[6]), (0x3FFB0008, new byte[2])).Segments.Count);
        // only neighbours in the .elf are merged (merge_adjacent_segments), then the image has them in address order
        var apart = Make((0x3FFB0000, new byte[4]), (0x40080000, new byte[4]), (0x3FFB0004, new byte[4]));
        Assert.Equal([0x3FFB0000u, 0x3FFB0004u, 0x40080000u], apart.Segments.Select(s => s.Address));
        // the APP CPU's cache memory (CACHE_APP, up to 0x40080000) and IRAM are different memory types: not merged
        var cache = Extra("cache", """{ "inherits": "xt-esp32-test", "memory": { "iram": { "origin": "0x40078000", "size": "0x28000" } } }""");
        Assert.Equal([0x4007FFFCu, 0x40080000u], EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x4007FFFC, new byte[4]),
            (0x40080000, new byte[4])), cache, "types.elf").Segments.Select(s => s.Address));
        Assert.Single(EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x40080000, new byte[4]), (0x40080004, new byte[4])), cache,
            "same.elf").Segments);
        // a segment at address 0 or without bytes is not loaded (esptool's ELFFile: lma != 0 and size > 0)
        Assert.Single(Make((0x40080000, new byte[4]), (0, new byte[4])).Segments);
    }

    /// <summary>The test boards and one more target, <paramref name="json"/>, which may inherit them; that target.</summary>
    private TargetDescription Extra(string name, string json) =>
        XtensaTestChip.Boards(Path.Combine(_scratch, "targets-" + name), (name, json)).Load(name);

    [Fact]
    public void A_segment_outside_the_boards_RAM_or_where_the_ROM_cannot_load_it_and_an_entry_outside_IRAM_are_build_errors()
    {
        var esp32 = Board("esp32");
        var s3 = Board("esp32s3");

        var outside = Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x400A0000, new byte[4])), esp32, "big.elf"));
        Assert.Equal("'big.elf' loads 4 bytes at 0x400a0000-0x400a0003, which is not inside the RAM the xt-esp32-test's ROM loads an " +
            "image into (iram 0x40080000-0x4009ffff, dram 0x3ffb0000-0x3ffdffff: the target's link.code and link.data regions).",
            outside.Message);

        // a board whose DRAM reaches the ESP32 ROM's data and stack (0x3ffe0000-0x3ffe434f) or whose IRAM takes the PRO CPU's
        // cache: the ROM cannot load there
        var wide = Extra("wide32", """
            { "inherits": "xt-esp32-test", "memory": { "iram": { "origin": "0x40070000", "size": "0x30000" }, "dram": { "origin": "0x3ffae000", "size": "0x52000" } } }
            """);
        foreach (var address in new uint[] { 0x3FFE0000, 0x3FFE4000, 0x3FFAE000, 0x40070000 })
        {
            var error = Assert.Throws<ChipSharpException>(() =>
                EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x40080000, new byte[4]), (address, new byte[4])), wide, "rom.elf"));
            Assert.Contains("where the ESP32's ROM cannot load an image: it loads into IRAM 0x40078000-0x4009ffff, DRAM (SRAM2) " +
                "0x3ffae6e0-0x3ffdffff, DRAM (SRAM1) 0x3ffe4350-0x3fffffff", error.Message);
        }

        _ = EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x40080000, new byte[4]), (0x3FFE4350, new byte[4])), wide, "ok.elf");
        // the S3's ROM keeps its stacks and data from 0x3fce9710 on
        var wideS3 = Extra("wides3", """{ "inherits": "xt-esp32s3-test", "memory": { "dram": { "origin": "0x3fc90000", "size": "0x70000" } } }""");
        Assert.Contains("where the ESP32-S3's ROM cannot load an image", Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(EspImageTests.Elf(0x40378000, (0x40378000, new byte[4]), (0x3FCE9700, new byte[4])), wideS3, "rom.elf")).Message);

        // the entry: in IRAM, which the ROM jumps to (DRAM is on the data bus only)
        Assert.Equal("'data.elf' starts at 0x3ffb0000, which is not in RAM the ESP32 runs code from (IRAM 0x40078000-0x400bffff, " +
            "RTC fast memory 0x400c0000-0x400c1fff): the ROM jumps there.", Assert.Throws<ChipSharpException>(() =>
                EspImageFormat.Make(EspImageTests.Elf(0x3FFB0000, (0x3FFB0000, new byte[4])), esp32, "data.elf")).Message);
        Assert.Contains("not in RAM the ESP32-S3 runs code from", Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(EspImageTests.Elf(0x3FC90000, (0x3FC90000, new byte[4])), s3, "data.elf")).Message);
    }

    [Fact]
    public void Two_segments_over_the_same_SRAM_seen_from_both_buses_are_a_build_error()
    {
        var board = Extra("overlap", """
            { "inherits": "xt-esp32s3-test", "memory": { "dram": { "origin": "0x3fc88000", "size": "0x50000" } } }
            """);

        // IRAM 0x40378000 is DRAM 0x3fc88000 (SOC_DIRAM_IRAM_LOW, SOC_DIRAM_DRAM_LOW)
        var error = Assert.Throws<ChipSharpException>(() =>
            EspImageFormat.Make(EspImageTests.Elf(0x40378000, (0x40378000, new byte[16]), (0x3FC88008, new byte[4])), board, "same.elf"));
        Assert.Equal("'same.elf' loads 0x3fc88008-0x3fc8800b and 0x40378000-0x4037800f, which are the same memory of the ESP32-S3 " +
            "(its SRAM is on the data bus and the instruction bus at different addresses): the one loaded second would overwrite the other.",
            error.Message);
        _ = EspImageFormat.Make(EspImageTests.Elf(0x40378000, (0x40378000, new byte[16]), (0x3FC88010, new byte[4])), board, "next.elf");
    }

    [Theory]
    [InlineData("esp32", 0x3F400000u, 0x400D0000u)]
    [InlineData("esp32s3", 0x3C000000u, 0x42010000u)]
    public void The_app_has_one_DROM_and_one_IROM_segment_at_its_data_offset_in_the_page_and_passes_the_bootloaders_rules(string name,
        uint dromPage, uint iromPage)
    {
        var test = XtensaTestChip.Named(name);
        var elf = EspImageTests.Elf(test.Iram.Origin, (test.Iram.Origin, new byte[64]), (test.Dram.Origin, Described(1, 2, 3, 4)));

        var app = EspImageFormat.Make(elf, Board(name), "app.elf", "blink", new byte[32]);
        var rom = EspImageFormat.Make(elf, Board(name), "app.elf", "blink", new byte[32], app: false);

        // the data segment (the description first), the code, then the two mapped ones: DROM, IROM, both empty
        Assert.Equal(4, app.Segments.Count);
        Assert.Equal(rom.Segments.Select(s => (s.Address, Convert.ToHexString(s.Data))), app.Segments.Take(2).Select(s => (s.Address, Convert.ToHexString(s.Data))));
        Assert.Equal("blink", EspAppDescription.Read(app.Segments[0].Data).ProjectName);
        var first = 24 + 8 + 260 + 8 + 64 + 8;  // the first mapped segment's data in the file
        Assert.Equal(dromPage + (uint)first, app.Segments[2].Address);
        Assert.Equal(iromPage + (uint)first + 8, app.Segments[3].Address);
        Assert.All(app.Segments.Skip(2), s => Assert.Empty(s.Data));
        Assert.True(test.Chip.Drom.Contains(app.Segments[2].Address) && test.Chip.Irom.Contains(app.Segments[3].Address));

        Assert.Equal([], EspIdfBootloaderRules.Check(app.Write(), test.Chip));
        Assert.Equal([], EspIdfBootloaderRules.Check(app.Write(), test.Chip, 0x120000));
        // the one program in 8192 whose mapped segment's data would start its page (here: 24 + 8 + data + 8 + 64 + 8 bytes
        // before it): a padding segment at address 0, as esptool pads, which the bootloader neither copies nor maps
        foreach (var size in new[] { 65536 - 112, 65536 - 120 })
        {
            var edge = EspImageFormat.Make(EspImageTests.Elf(test.Iram.Origin, (test.Iram.Origin, new byte[64]),
                (test.Dram.Origin, Described(new byte[size - 256]))), Board(name), "edge.elf");
            Assert.Equal(5, edge.Segments.Count);
            Assert.Equal((0u, 4), (edge.Segments[2].Address, edge.Segments[2].Data.Length));
            Assert.All(edge.Segments.Skip(3), s => Assert.True(s.Data.Length == 0 && s.Address % 0x10000 != 0));
            Assert.Equal([], EspIdfBootloaderRules.Check(edge.Write(), test.Chip));
        }

        // the ROM-direct image has neither, which the bootloader would refuse
        Assert.Equal(2, EspIdfBootloaderRules.Check(rom.Write(), test.Chip).Count(m => m.StartsWith("no segment is mapped", StringComparison.Ordinal)));
        // another chip's bootloader refuses the chip id
        Assert.Contains($"mismatch chip ID, expected 23, found {test.Chip.ChipId}", EspIdfBootloaderRules.Check(app.Write()));

        // the meanings the build prints name the ROM's offset of the chip
        var format = new EspImageFormat();
        Assert.Equal($"the ROM-direct image: chipsharp flash writes it at {EspChip.Offset(test.Chip.RomBootOffset)}, no bootloader",
            Assert.Single(format.VariantsFor(Board(name))).Meaning);
        Assert.Equal(format.MainMeaning, ((IImageFormat)format).MainMeaningFor(Board(name)));
    }

    [Fact]
    public void Each_rule_of_the_ESP32s_and_the_S3s_bootloader_names_what_it_refused()
    {
        var esp32 = EspChip.Esp32;
        var s3 = EspChip.Esp32s3;
        EspImage Image(EspChip chip, uint entry, params EspSegment[] segments) =>
            new() { ChipId = chip.ChipId, Entry = entry, Segments = segments };
        IReadOnlyList<string> Check(EspImage image, EspChip chip) => EspIdfBootloaderRules.Check(image.Write(), chip);
        // the two empty mapped segments after the copied ones, each at the offset of its data in its page
        EspSegment[] Mapped(EspChip chip, EspSegment[] copied)
        {
            var first = (uint)(24 + copied.Sum(s => 8 + s.Data.Length) + 8);
            return [new(chip.DromPage + first, []), new(chip.IromPage + first + 8, [])];
        }

        EspSegment[] With(EspChip chip, params EspSegment[] copied) => [.. copied, .. Mapped(chip, copied)];
        var described = Described(new byte[64]);
        EspSegment[] copied32 = [new(0x3FFB0000, described), new(0x40080000, new byte[8])];
        EspSegment[] copiedS3 = [new(0x3FC90000, described), new(0x40378000, new byte[8])];

        var good32 = Image(esp32, 0x40080000, With(esp32, copied32));
        Assert.Equal([], Check(good32, esp32));
        Assert.Equal([], Check(Image(s3, 0x40378000, With(s3, copiedS3)), s3));

        // without a DROM or an IROM segment the bootloader maps address 0 and asserts; with two it maps only the last
        Assert.Contains(Check(Image(esp32, 0x40080000, [.. copied32, Mapped(esp32, copied32)[0]]), esp32),
            m => m.StartsWith("no segment is mapped from flash at IROM (0x400d0000-0x403fffff)", StringComparison.Ordinal));
        var two = Mapped(esp32, copied32);
        Assert.Contains(Check(Image(esp32, 0x40080000, [.. copied32, two[0], new(two[0].Address + 0x10008, []), new(two[1].Address + 8, [])]), esp32),
            m => m.StartsWith("2 segments are mapped from flash at DROM", StringComparison.Ordinal));

        // the description: the ESP32 and the S3 do not read its magic word (no SOC_MMU_PAGE_SIZE_CONFIGURABLE), the C5 does;
        // the S3 reads the eFuse block revisions at its offsets 176 and 178, the ESP32 does not
        var plain = new byte[320];
        BinaryPrimitives.WriteUInt16LittleEndian(plain.AsSpan(176), 100);
        Assert.Equal([], Check(Image(esp32, 0x40080000, With(esp32, new(0x3FFB0000, plain), new(0x40080000, new byte[8]))), esp32));
        Assert.Equal(["Image requires efuse blk rev >= v1.0, but chip is v0.0", "Image requires efuse blk rev >= v1.0, but chip is v0.1"],
            Check(Image(s3, 0x40378000, With(s3, new(0x3FC90000, plain), new(0x40378000, new byte[8]))), s3));
        Assert.Contains(Check(Image(esp32, 0x40080000, With(esp32, new(0x3FFB0000, new byte[200]), new(0x40080000, new byte[8]))), esp32),
            m => m.Contains("too short for app description", StringComparison.Ordinal));
        Assert.Contains(Check(Image(EspChip.Esp32c5, 0x40800100, With(EspChip.Esp32c5, new EspSegment(0x40800000, plain))), EspChip.Esp32c5),
            m => m.StartsWith("Failed to fetch app description header!", StringComparison.Ordinal));

        // a mapped range of 0 bytes at the start of its page: the S3's mmu_hal_map_region asserts, the ESP32's cache does not
        var s3Mapped = Mapped(s3, copiedS3);
        Assert.Contains(Check(Image(s3, 0x40378000, [.. copiedS3, new(0x3C000000, []), s3Mapped[1]]), s3),
            m => m.Contains("a mapped range of 0 bytes", StringComparison.Ordinal));
        var mapped32 = Mapped(esp32, copied32);
        Assert.DoesNotContain(Check(Image(esp32, 0x40080000, [.. copied32, new(0x3F400000, []), mapped32[1]]), esp32),
            m => m.Contains("a mapped range of 0 bytes", StringComparison.Ordinal));

        // the RAM: outside the bootloader's DRAM, IRAM and RTC memory; over its stack, data and loader
        Assert.Contains(Check(Image(esp32, 0x40080000, With(esp32, [.. copied32, new EspSegment(0x400B0000, new byte[4])])), esp32),
            m => m.Contains("bad load address range", StringComparison.Ordinal));
        foreach (var (address, what) in new (uint, string)[] { (0x3FFE0000, "stack"), (0x3FFD8440, "stack"), (0x3FFF0000, "data") })
        {
            Assert.Contains(Check(Image(esp32, 0x40080000, With(esp32, [.. copied32, new EspSegment(address, new byte[4])])), esp32),
                m => m.Contains($"overlaps the bootloader's {what}", StringComparison.Ordinal));
        }

        foreach (var (address, what) in new (uint, string)[] { (0x403CB700, "loader IRAM"), (0x3FCDB700, "loader IRAM"), (0x3FCE2700, "data"),
            (0x3FCEB70C, "stack"), (0x403DB700, "stack") })
        {
            Assert.Contains(Check(Image(s3, 0x40378000, With(s3, [.. copiedS3, new EspSegment(address, new byte[4])])), s3),
                m => m.Contains($"overlaps the bootloader's {what}", StringComparison.Ordinal));
        }

        // up to the loader's start is the app's (ESP-IDF's own SRAM_IRAM_END, 0x403cb700)
        Assert.Equal([], Check(Image(s3, 0x40378000, With(s3, [.. copiedS3, new EspSegment(0x403CB6FC, new byte[4])])), s3));

        // the entry point in a copied segment of IRAM, the chip id, the revisions
        Assert.Contains(Check(Image(esp32, 0x3FFB0010, With(esp32, copied32)), esp32), m => m.Contains("entry point 0x3ffb0010", StringComparison.Ordinal));
        Assert.Contains("mismatch chip ID, expected 0, found 9", Check(Image(s3, 0x40080000, [.. good32.Segments]), esp32));
        var newer = new EspImage { ChipId = 0, Entry = 0x40080000, MinRevisionFull = 300, Segments = good32.Segments };
        // in the bootloader's words, for each revision below it (XtensaBootloaderTests sees the real one say it)
        Assert.Contains("chip revision check failed. Required >= v3.0, found v0.0.", Check(newer, esp32));
        Assert.Contains("chip revision check failed. Required >= v3.0, found v2.0.", Check(newer, esp32));
        Assert.DoesNotContain(Check(newer, esp32), m => m.Contains("found v3.0", StringComparison.Ordinal));
        var older = new EspImage { ChipId = 0, Entry = 0x40080000, MaxRevisionFull = 99, Segments = good32.Segments };
        Assert.Contains("chip revision check failed. Required <= v0.99, found v1.0.", Check(older, esp32));
    }
    [Fact]
    public void A_program_over_the_bootloaders_RAM_cannot_be_an_app_but_is_a_ROM_direct_image()
    {
        // the ESP32: data up to the stack the bootloader keeps free (32 KB below the ROM's stack)
        var esp32 = Board("esp32");
        var data = Described(new byte[0x3FFD8440 - 0x3FFB0000 - 256 + 4]);
        var elf = EspImageTests.Elf(0x40080000, (0x40080000, new byte[4]), (0x3FFB0000, data));
        Assert.Equal(2, EspImageFormat.Make(elf, esp32, "big.elf", app: false).Segments.Count);
        var error = Assert.Throws<ChipSharpException>(() => EspImageFormat.Make(elf, esp32, "big.elf"));
        Assert.StartsWith("'big.elf' loads up to 0x3ffd8443, but behind ESP-IDF's bootloader (Wokwi, or a devkit with its factory " +
            "bootloader) the image may only load below 0x3ffd8440, where the bootloader's stack (the ROM's, up to SOC_ROM_STACK_START " +
            "0x3ffe3f20, and the 32 KB esp_image_format.c keeps free below it) starts", error.Message);
        Assert.Contains("164928 bytes from 0x3ffb0000 at most", error.Message);
        _ = EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x40080000, new byte[4]),
            (0x3FFB0000, Described(new byte[0x3FFD8440 - 0x3FFB0000 - 256]))), esp32, "fits.elf");

        // the S3: code into the bootloader's loader (0x403cb700), on a board whose IRAM reaches it
        var wide = Extra("wide", """
            { "inherits": "xt-esp32s3-test", "memory": { "iram": { "origin": "0x403c0000", "size": "0x18000" } } }
            """);
        var s3 = EspImageTests.Elf(0x403C0000, (0x403CB700, new byte[16]), (0x403C0000, new byte[16]), (0x3FC90000, Described()));
        Assert.Equal(3, EspImageFormat.Make(s3, wide, "loader.elf", app: false).Segments.Count);
        Assert.StartsWith("'loader.elf' loads 0x403cb700-0x403cb70f, into the bootloader's loader IRAM (bootloader.ld iram_loader_seg), " +
            "0x403cb700-0x403d26ff: behind ESP-IDF's bootloader", Assert.Throws<ChipSharpException>(() => EspImageFormat.Make(s3, wide, "loader.elf")).Message);
    }

    [Fact]
    public void The_shipped_ESP_boards_agree_with_the_chips_data()
    {
        // every shipped board built to the esp image: a chip ChipSharp knows, its frequency one of the chip's, and
        // esptool's chip and offset the chip's (EsptoolSettings.Read refuses a board that disagrees)
        var shipped = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets"));
        var boards = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets", "board"), "*.json")
            .Select(file => shipped.Load(Path.GetFileNameWithoutExtension(file))).Where(t => t.Image == "esp").ToList();
        Assert.Contains(boards, board => board.Name == "esp32c5-devkitc");
        foreach (var board in boards)
        {
            var chip = EspChip.For(board);
            Assert.True(chip.FlashFrequencies.ContainsKey(board.Setting("esp.flashFreq")!), board.Name);
            var settings = ChipSharp.Flasher.Esptool.EsptoolSettings.Read(board);
            Assert.Equal((chip.Esptool, EspChip.Offset(chip.RomBootOffset)), (settings.Chip, settings.Offset));
        }

        // the test boards too, and a board that disagrees is refused
        foreach (var name in new[] { "esp32", "esp32s3" })
        {
            var settings = ChipSharp.Flasher.Esptool.EsptoolSettings.Read(Board(name));
            Assert.Equal((XtensaTestChip.Named(name).Chip.Esptool, EspChip.Offset(XtensaTestChip.Named(name).Chip.RomBootOffset)),
                (settings.Chip, settings.Offset));
        }

        Assert.Equal("Target 'wrong-offset': \"esptool.offset\" is \"0x2000\", but the ESP32's ROM boots the image from 0x1000 (esptool's " +
            "BOOTLOADER_FLASH_OFFSET), where chipsharp flash writes the ROM-direct image.", Assert.Throws<ChipSharpException>(() =>
                ChipSharp.Flasher.Esptool.EsptoolSettings.Read(Extra("wrong-offset",
                    """{ "inherits": "xt-esp32-test", "esptool": { "offset": "0x2000" } }"""))).Message);
        Assert.Equal("Target 'wrong-chip': \"esptool.chip\" is \"esp32\", but its image is the ESP32-S3's (\"esp.chipId\" 9), which esptool " +
            "calls \"esp32s3\".", Assert.Throws<ChipSharpException>(() =>
                ChipSharp.Flasher.Esptool.EsptoolSettings.Read(Extra("wrong-chip",
                    """{ "inherits": "xt-esp32s3-test", "esptool": { "chip": "esp32" } }"""))).Message);
        Assert.StartsWith("Target 'odd-id': 'esp.chipId' is 16, which is no chip ChipSharp makes ESP images for", Assert.Throws<ChipSharpException>(() =>
            EspChip.For(Extra("odd-id", """{ "inherits": "xt-esp32-test", "esp": { "chipId": 16 } }"""))).Message);
        Assert.Equal("Target 'slow-flash': 'esp.flashFreq' is \"60m\"; write one of 80m, 40m, 26m, 20m (the ESP32's).",
            Assert.Throws<ChipSharpException>(() => EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x40080000, new byte[4])),
                Extra("slow-flash", """{ "inherits": "xt-esp32-test", "esp": { "flashFreq": "60m" } }"""), "x.elf")).Message);
        // the legacy minimum revision byte (the ESP32's min_rev), when a board names one
        Assert.Equal(1, EspImageFormat.Make(EspImageTests.Elf(0x40080000, (0x40080000, new byte[4])),
            Extra("rev1", """{ "inherits": "xt-esp32-test", "esp": { "minRev": 1, "minRevFull": 100 } }"""), "x.elf").MinRevision);
    }
}

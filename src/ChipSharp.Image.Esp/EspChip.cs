using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Image.Esp;

/// <summary>An address range, <see cref="Start"/> up to (not including) <see cref="End"/>, and what it is.</summary>
public readonly record struct EspRange(uint Start, uint End, string Name)
{
    public bool Contains(ulong address) => address >= Start && address < End;

    /// <summary>Whether all of <paramref name="start"/> up to <paramref name="end"/> lies in the range.</summary>
    public bool Holds(ulong start, ulong end) => start >= Start && end <= End;

    public bool Overlaps(ulong start, ulong end) => start < End && end > Start;

    public override string ToString() => $"0x{Start:x8}-0x{End - 1:x8}";
}

/// <summary>
/// Memory seen at two addresses: the data bus' <see cref="Dram"/> is the instruction bus' <see cref="Iram"/> (the
/// ESP32-S3's SRAM, SOC_DIRAM_*); <see cref="Inverted"/> when the words are in reverse order (the ESP32's SRAM1,
/// SOC_DIRAM_INVERTED: esp_memory_utils.h, esp_ptr_diram_dram_to_iram).
/// </summary>
public readonly record struct EspAlias(EspRange Dram, EspRange Iram, bool Inverted)
{
    /// <summary>Where the bytes <paramref name="start"/> up to <paramref name="end"/> of IRAM are on the data bus.</summary>
    public (ulong Start, ulong End) ToDram(ulong start, ulong end) => Inverted
        ? (Dram.Start + (Iram.End - end), Dram.Start + (Iram.End - start))
        : (Dram.Start + (start - Iram.Start), Dram.Start + (end - Iram.Start));
}

/// <summary>
/// What differs between the Espressif chips whose images <see cref="EspImageFormat"/> writes and esptool flashes, as data:
/// the image header's chip id and the ROM's boot offset (esptool's targets/&lt;chip&gt;.py: IMAGE_CHIP_ID,
/// BOOTLOADER_FLASH_OFFSET), the SPI flash frequencies of the header (FLASH_FREQUENCY) and esptool's memory map, by which
/// elf2image merges segments (MEMORY_MAP: two segments that touch are one when their starts have the same memory types);
/// where the ROM loads a ROM-direct image's segments and may jump; and what ESP-IDF's second-stage bootloader (release/v5.5)
/// wants of an app at flash offset 0x10000 (<see cref="EspIdfBootloaderRules"/>): its flash-mapped ranges and how many
/// segments it maps there, the RAM it copies segments into and the parts of it that are its own while it runs. A chip is
/// found by the chip id a target's <c>"esp.chipId"</c> gives (<see cref="For(TargetDescription)"/>).
/// </summary>
public sealed class EspChip
{
    /// <summary>The chip as Espressif writes it, e.g. "ESP32-S3".</summary>
    public required string Name { get; init; }

    /// <summary>The chip as esptool names it (<c>--chip</c>), e.g. "esp32s3".</summary>
    public required string Esptool { get; init; }

    /// <summary>The image header's chip id: esptool's IMAGE_CHIP_ID, ESP-IDF's CONFIG_IDF_FIRMWARE_CHIP_ID.</summary>
    public required ushort ChipId { get; init; }

    /// <summary>Where in the flash the ROM reads the image it boots: esptool's BOOTLOADER_FLASH_OFFSET.</summary>
    public required uint RomBootOffset { get; init; }

    /// <summary>The SPI flash frequencies of the header's byte 3 (its low nibble): esptool's FLASH_FREQUENCY.</summary>
    public required IReadOnlyDictionary<string, byte> FlashFrequencies { get; init; }

    /// <summary>esptool's MEMORY_MAP: the memory types of each range, by which elf2image merges segments.</summary>
    public required IReadOnlyList<EspRange> MemoryMap { get; init; }

    /// <summary>
    /// Where the ROM can load a ROM-direct image's segments and still finish loading and jump: the chip's RAM less what
    /// the ROM itself keeps there while it boots (its data and stack).
    /// </summary>
    public required IReadOnlyList<EspRange> RomLoad { get; init; }

    /// <summary>The RAM the CPU runs code from: an image's entry point must be in it (the ROM and the bootloader jump there).</summary>
    public required IReadOnlyList<EspRange> Executable { get; init; }

    /// <summary>The same memory at two addresses, so that two segments in different ranges can still overwrite each other.</summary>
    public IReadOnlyList<EspAlias> Aliases { get; init; } = [];

    /// <summary>The flash-mapped data range (soc.h SOC_DROM_LOW, SOC_DROM_HIGH): segments there are mapped, not copied.</summary>
    public required EspRange Drom { get; init; }

    /// <summary>The flash-mapped instruction range (SOC_IROM_LOW, SOC_IROM_HIGH); on the C5 the same as <see cref="Drom"/>.</summary>
    public required EspRange Irom { get; init; }

    /// <summary>
    /// The C5's SOC_MMU_DI_VADDR_SHARED: the instruction and data addresses of the flash are one range, and the
    /// bootloader's unpack_load_app asserts that exactly two segments are mapped from it (<c>assert(rom_index == 2)</c>);
    /// otherwise it maps one segment of each range, and without one cache_ll_l1_get_bus or mmu_hal_map_region asserts on
    /// the address 0.
    /// </summary>
    public bool SharedFlashMapping => Drom == Irom;

    /// <summary>
    /// The pages the two zero-length mapped segments of an ESP-IDF app go to: the DROM one in the page that starts at
    /// <see cref="DromPage"/>, the IROM one in <see cref="IromPage"/> (on the C5 and the S3 the second page, since one
    /// MMU entry serves both buses' first page: SOC_MMU_VADDR_MASK).
    /// </summary>
    public required uint DromPage { get; init; }

    /// <inheritdoc cref="DromPage"/>
    public required uint IromPage { get; init; }

    /// <summary>Whether the bootloader asserts on a mapped segment whose mapped range is empty (at the start of its page, no bytes).</summary>
    public required bool AssertsEmptyMappedRange { get; init; }

    /// <summary>The 64 KB MMU page ESP-IDF maps flash in (SPI_FLASH_MMU_PAGE_SIZE).</summary>
    public uint MmuPageSize { get; init; } = 0x10000;

    /// <summary>
    /// Where the bootloader copies a segment that is not mapped (esp_image_format.c, verify_load_addresses: DRAM, IRAM,
    /// RTC memory); a segment anywhere else from 0x10000000 on is a "bad load address range".
    /// </summary>
    public required IReadOnlyList<EspRange> BootloaderLoad { get; init; }

    /// <summary>The bootloader's own RAM while it loads an app: a copied segment must not overlap any of it.</summary>
    public required IReadOnlyList<EspRange> BootloaderRam { get; init; }

    /// <summary>
    /// SOC_MMU_PAGE_SIZE_CONFIGURABLE: verify_segment_header reads segment 0's application description, refusing one
    /// without the magic word ("Failed to fetch app description header!"), and its MMU page size.
    /// </summary>
    public required bool ReadsDescription { get; init; }

    /// <summary>process_segment_data checks the description's eFuse block revisions (all but the ESP32: <c>#if !CONFIG_IDF_TARGET_ESP32</c>).</summary>
    public required bool ChecksEfuseBlockRevision { get; init; }

    /// <summary>Whether the bootloader maps a segment at <paramref name="address"/> from flash (should_map) instead of copying it.</summary>
    public bool IsMapped(uint address) => Drom.Contains(address) || Irom.Contains(address);

    /// <summary>esptool's memory types of <paramref name="address"/> (ImageSegment.get_memory_type).</summary>
    public IReadOnlyList<string> MemoryTypes(uint address) => [.. MemoryMap.Where(r => r.Contains(address)).Select(r => r.Name)];

    /// <summary>Text for a flash offset, as the target files and esptool's messages write it: 0x1000, 0x0.</summary>
    public static string Offset(uint offset) => "0x" + offset.ToString("x", CultureInfo.InvariantCulture);

    private static readonly Dictionary<string, byte> Esp32Frequencies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["80m"] = 0xF, ["40m"] = 0x0, ["26m"] = 0x1, ["20m"] = 0x2,
    };

    /// <summary>
    /// The ESP32-C5 (M4): RISC-V, one SRAM at the same addresses on both buses. esptool's esp32c5.py; ESP-IDF's soc.h,
    /// soc_caps.h, bootloader.ld and bootloader.memory.ld.in for the C5 (<see cref="EspIdfBootloaderRules"/> has the rules).
    /// </summary>
    public static EspChip Esp32c5 { get; } = new()
    {
        Name = "ESP32-C5",
        Esptool = "esp32c5",
        ChipId = 23,
        RomBootOffset = 0x2000,
        FlashFrequencies = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase) { ["80m"] = 0xF, ["40m"] = 0x0, ["20m"] = 0x2 },
        MemoryMap =
        [
            new(0x00000000, 0x00010000, "PADDING"), new(0x42000000, 0x44000000, "DROM"), new(0x40800000, 0x40860000, "DRAM"),
            new(0x40800000, 0x40860000, "BYTE_ACCESSIBLE"), new(0x4003A000, 0x40040000, "DROM_MASK"),
            new(0x40000000, 0x4003A000, "IROM_MASK"), new(0x42000000, 0x44000000, "IROM"), new(0x40800000, 0x40860000, "IRAM"),
            new(0x50000000, 0x50004000, "RTC_IRAM"), new(0x50000000, 0x50004000, "RTC_DRAM"), new(0x600FE000, 0x60100000, "MEM_INTERNAL2"),
        ],
        // HP SRAM up to the ROM's stack, .bss and .data while it boots (bootloader.memory.ld.in: "The 2nd stage bootloader
        // can take space up to the end of ROM shared buffers area (0x4085c5a0)")
        RomLoad = [new(0x40800000, 0x4085c5a0, "SRAM")],
        Executable = [new(0x40800000, 0x40860000, "SRAM")],
        Drom = new(0x42000000, 0x44000000, "flash-mapped"),
        Irom = new(0x42000000, 0x44000000, "flash-mapped"),
        DromPage = 0x42000000,
        IromPage = 0x42010000,
        AssertsEmptyMappedRange = true,
        BootloaderLoad = [new(0x40800000, 0x40860000, "SRAM"), new(0x50000000, 0x50004000, "LP memory")],
        BootloaderRam =
        [
            new(0x4084bba0, 0x4085e5a0,
                "SRAM (bootloader.ld: its code from bootloader_iram_seg_start 0x4084bba0, its loader, its data, and the stack up to SOC_ROM_STACK_START 0x4085e5a0)"),
        ],
        ReadsDescription = true,
        ChecksEfuseBlockRevision = true,
    };

    /// <summary>
    /// The ESP32-C6: RISC-V, one SRAM at the same addresses on both buses, as the C5. esptool's esp32c6.py (IMAGE_CHIP_ID
    /// 13, BOOTLOADER_FLASH_OFFSET 0x0, FLASH_FREQUENCY, whose "80m" is 0x0 too: "workaround for wrong mspi HS div value
    /// in ROM", MEMORY_MAP); ESP-IDF v6.1.1's soc.h (SOC_IRAM_LOW-HIGH 0x40800000-0x40880000, SOC_IROM_LOW 0x42000000 and
    /// 256 MMU pages of 64 KB, SOC_ROM_STACK_START 0x4087e610), soc_caps.h (SOC_MMU_DI_VADDR_SHARED,
    /// SOC_MMU_PAGE_SIZE_CONFIGURABLE) and the bootloader's bootloader.memory.ld.in for the C6 (its iram_seg from
    /// 0x4086b910: 0x4087c610 less 0x2000 of stack overhead, 0x5000 of data, 0x7000 of loader code and 0x2d00 of code).
    /// </summary>
    public static EspChip Esp32c6 { get; } = new()
    {
        Name = "ESP32-C6",
        Esptool = "esp32c6",
        ChipId = 13,
        RomBootOffset = 0x0,
        FlashFrequencies = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase) { ["80m"] = 0x0, ["40m"] = 0x0, ["20m"] = 0x2 },
        MemoryMap =
        [
            new(0x00000000, 0x00010000, "PADDING"), new(0x42000000, 0x43000000, "DROM"), new(0x40800000, 0x40880000, "DRAM"),
            new(0x40800000, 0x40880000, "BYTE_ACCESSIBLE"), new(0x4004AC00, 0x40050000, "DROM_MASK"),
            new(0x40000000, 0x4004AC00, "IROM_MASK"), new(0x42000000, 0x43000000, "IROM"), new(0x40800000, 0x40880000, "IRAM"),
            new(0x50000000, 0x50004000, "RTC_IRAM"), new(0x50000000, 0x50004000, "RTC_DRAM"), new(0x600FE000, 0x60100000, "MEM_INTERNAL2"),
        ],
        // HP SRAM up to the ROM's shared buffers, stack, .bss and .data while it boots (bootloader.memory.ld.in: "The 2nd
        // stage bootloader can take space up to the end of ROM shared buffers area (0x4087c610)")
        RomLoad = [new(0x40800000, 0x4087c610, "SRAM")],
        Executable = [new(0x40800000, 0x40880000, "SRAM")],
        Drom = new(0x42000000, 0x43000000, "flash-mapped"),
        Irom = new(0x42000000, 0x43000000, "flash-mapped"),
        DromPage = 0x42000000,
        IromPage = 0x42010000,
        AssertsEmptyMappedRange = true,
        BootloaderLoad = [new(0x40800000, 0x40880000, "SRAM"), new(0x50000000, 0x50004000, "LP memory")],
        BootloaderRam =
        [
            new(0x4086b910, 0x4087e610,
                "SRAM (bootloader.memory.ld.in: its code from bootloader_iram_seg_start 0x4086b910, its loader, its data, and the stack up to SOC_ROM_STACK_START 0x4087e610)"),
        ],
        ReadsDescription = true,
        ChecksEfuseBlockRevision = true,
    };

    /// <summary>
    /// The ESP32 (Xtensa LX6, two cores): esptool's esp32.py; ESP-IDF's soc.h and ext_mem_defs.h for the ESP32, the
    /// bootloader's bootloader.ld (iram_loader_seg 0x40078000, 32 KB; iram_seg 0x40080400; dram_seg 0x3fff0000, 24 KB) and
    /// heap's memory_layout.c (the ROM's data at 0x3ffae000-0x3ffae6df, 0x3ffe0000-0x3ffe043f and 0x3ffe3f20-0x3ffe434f,
    /// its stack between them, "located in the 0x3ffe0000 area").
    /// </summary>
    public static EspChip Esp32 { get; } = new()
    {
        Name = "ESP32",
        Esptool = "esp32",
        ChipId = 0,
        RomBootOffset = 0x1000,
        FlashFrequencies = Esp32Frequencies,
        MemoryMap =
        [
            new(0x00000000, 0x00010000, "PADDING"), new(0x3F400000, 0x3F800000, "DROM"), new(0x3F800000, 0x3FC00000, "EXTRAM_DATA"),
            new(0x3FF80000, 0x3FF82000, "RTC_DRAM"), new(0x3FF90000, 0x40000000, "BYTE_ACCESSIBLE"), new(0x3FFAE000, 0x40000000, "DRAM"),
            new(0x3FFE0000, 0x3FFFFFFC, "DIRAM_DRAM"), new(0x40000000, 0x40070000, "IROM"), new(0x40070000, 0x40078000, "CACHE_PRO"),
            new(0x40078000, 0x40080000, "CACHE_APP"), new(0x40080000, 0x400A0000, "IRAM"), new(0x400A0000, 0x400BFFFC, "DIRAM_IRAM"),
            new(0x400C0000, 0x400C2000, "RTC_IRAM"), new(0x400D0000, 0x40400000, "IROM"), new(0x50000000, 0x50002000, "RTC_DATA"),
        ],
        // SRAM0 less the PRO CPU's cache (the APP CPU's 32 KB, where the ROM loads ESP-IDF's bootloader, and the 128 KB of
        // IRAM); SRAM2 less the ROM's data at its start; SRAM1 above the ROM's data and stack (ESP-IDF's bootloader's DRAM,
        // 0x3fff0000, is loaded there)
        RomLoad =
        [
            new(0x40078000, 0x400A0000, "IRAM"), new(0x3FFAE6E0, 0x3FFE0000, "DRAM (SRAM2)"), new(0x3FFE4350, 0x40000000, "DRAM (SRAM1)"),
        ],
        Executable = [new(0x40078000, 0x400C0000, "IRAM"), new(0x400C0000, 0x400C2000, "RTC fast memory")],
        Aliases = [new(new(0x3FFE0000, 0x40000000, "DRAM"), new(0x400A0000, 0x400C0000, "IRAM"), Inverted: true)],
        Drom = new(0x3F400000, 0x3F800000, "DROM"),
        Irom = new(0x400D0000, 0x40400000, "IROM"),
        DromPage = 0x3F400000,
        IromPage = 0x400D0000,
        // cache_ll_l1_get_bus (hal/esp32/cache_ll.h) checks the start of each range, not that it holds a byte
        AssertsEmptyMappedRange = false,
        BootloaderLoad =
        [
            new(0x3FFAE000, 0x40000000, "DRAM"), new(0x40080000, 0x400AA000, "IRAM"), new(0x400C0000, 0x400C2000, "RTC fast IRAM"),
            new(0x3FF80000, 0x3FF82000, "RTC fast DRAM"), new(0x50000000, 0x50002000, "RTC slow memory"),
        ],
        BootloaderRam =
        [
            // the stack it runs on is the ROM's, at most from 0x3ffe0440 up to SOC_ROM_STACK_START, and the check keeps
            // 32 KB below the stack pointer free (STACK_LOAD_HEADROOM)
            new(0x3FFD8440, 0x3FFE3F20, "stack (the ROM's, up to SOC_ROM_STACK_START 0x3ffe3f20, and the 32 KB esp_image_format.c keeps free below it)"),
            new(0x3FFF0000, 0x3FFF6000, "data (bootloader.ld dram_seg)"),
            new(0x40078000, 0x40080000, "loader IRAM (bootloader.ld iram_loader_seg)"),
        ],
        ReadsDescription = false,
        ChecksEfuseBlockRevision = false,
    };

    /// <summary>
    /// The ESP32-S3 (Xtensa LX7, two cores): esptool's esp32s3.py (the frequencies are the ESP32's); ESP-IDF's soc.h and
    /// ext_mem_defs.h for the S3, the bootloader's bootloader.ld (iram_seg 0x403c8700, iram_loader_seg 0x403cb700, dram_seg
    /// 0x3fce2700; the ROM's shared buffers up to 0x3fce9704, used in download mode only, its PRO CPU stack 0x3fce9710 up
    /// to SOC_ROM_STACK_START 0x3fceb710, then the APP CPU's, then its .bss and .data up to 0x3fcf0000).
    /// </summary>
    public static EspChip Esp32s3 { get; } = new()
    {
        Name = "ESP32-S3",
        Esptool = "esp32s3",
        ChipId = 9,
        RomBootOffset = 0x0,
        FlashFrequencies = Esp32Frequencies,
        MemoryMap =
        [
            new(0x00000000, 0x00010000, "PADDING"), new(0x3C000000, 0x3D000000, "DROM"), new(0x3D000000, 0x3E000000, "EXTRAM_DATA"),
            new(0x600FE000, 0x60100000, "RTC_DRAM"), new(0x3FC88000, 0x3FD00000, "BYTE_ACCESSIBLE"), new(0x3FC88000, 0x403E2000, "MEM_INTERNAL"),
            new(0x3FC88000, 0x3FD00000, "DRAM"), new(0x40000000, 0x4001A100, "IROM_MASK"), new(0x40370000, 0x403E0000, "IRAM"),
            new(0x600FE000, 0x60100000, "RTC_IRAM"), new(0x42000000, 0x42800000, "IROM"), new(0x50000000, 0x50002000, "RTC_DATA"),
        ],
        // the internal SRAM both buses see (D/IRAM) up to the end of the ROM's shared buffers, as ESP-IDF's bootloader may
        // take it (bootloader.ld: 0x3fce9700, "for alignment purpose"), at its data and its instruction addresses
        RomLoad = [new(0x3FC88000, 0x3FCE9700, "DRAM"), new(0x40378000, 0x403D9700, "IRAM")],
        Executable = [new(0x40370000, 0x403E0000, "IRAM"), new(0x600FE000, 0x60100000, "RTC fast memory")],
        Aliases = [new(new(0x3FC88000, 0x3FCF0000, "DRAM"), new(0x40378000, 0x403E0000, "IRAM"), Inverted: false)],
        Drom = new(0x3C000000, 0x3E000000, "DROM"),
        Irom = new(0x42000000, 0x44000000, "IROM"),
        DromPage = 0x3C000000,
        IromPage = 0x42010000,
        // mmu_hal_map_region checks mmu_ll_check_valid_ext_vaddr_region(start, start + length - 1): an empty range at a
        // page's start ends below it
        AssertsEmptyMappedRange = true,
        BootloaderLoad =
        [
            new(0x3FC88000, 0x3FD00000, "DRAM"), new(0x40370000, 0x403E0000, "IRAM"), new(0x600FE000, 0x60100000, "RTC fast memory"),
            new(0x50000000, 0x50002000, "RTC slow memory"),
        ],
        BootloaderRam =
        [
            new(0x403CB700, 0x403D2700, "loader IRAM (bootloader.ld iram_loader_seg)"),
            new(0x3FCDB700, 0x3FCE2700, "loader IRAM (bootloader.ld iram_loader_seg, 0x403cb700 on the instruction bus)"),
            new(0x3FCE2700, 0x3FCE7700, "data (bootloader.ld dram_seg)"),
            new(0x403D2700, 0x403D7700, "data (bootloader.ld dram_seg, 0x3fce2700 on the data bus)"),
            new(0x3FCE1710, 0x3FCEB710, "stack (the ROM's PRO CPU stack from 0x3fce9710 up to SOC_ROM_STACK_START 0x3fceb710, and the 32 KB esp_image_format.c keeps free below it)"),
            new(0x403D1710, 0x403DB710, "stack (the ROM's PRO CPU stack, 0x3fce9710-0x3fceb70f on the data bus, and the 32 KB below it)"),
        ],
        ReadsDescription = false,
        ChecksEfuseBlockRevision = true,
    };

    /// <summary>
    /// The ESP32-C3: RISC-V, its SRAM1 on both buses at different addresses (0x700000 apart), as the S3's. esptool's
    /// esp32c3.py (IMAGE_CHIP_ID 5, BOOTLOADER_FLASH_OFFSET 0x0, the ESP32's FLASH_FREQUENCY, MEMORY_MAP); ESP-IDF v6.1.1's
    /// soc.h for the C3 (SOC_IRAM_LOW-HIGH 0x4037c000-0x403e0000, SOC_DRAM_LOW-HIGH 0x3fc80000-0x3fce0000, SOC_DIRAM_IRAM_LOW
    /// 0x40380000, SOC_DROM 0x3c000000-0x3c800000, SOC_IROM 0x42000000-0x42800000, SOC_RTC_IRAM 0x50000000-0x50002000,
    /// SOC_ROM_STACK_START 0x3fcde710) and the bootloader's bootloader.memory.ld.in for the C3 (bootloader_usable_dram_end
    /// 0x3fcdc710, the end of the ROM's shared buffers; dram_seg 0x3fcd5710, iram_loader_seg 0x403ce710, iram_seg
    /// 0x403cbf10); esp_image_format.c (STACK_LOAD_HEADROOM, 32 KB below the stack).
    /// </summary>
    public static EspChip Esp32c3 { get; } = new()
    {
        Name = "ESP32-C3",
        Esptool = "esp32c3",
        ChipId = 5,
        RomBootOffset = 0x0,
        FlashFrequencies = Esp32Frequencies,
        MemoryMap =
        [
            new(0x00000000, 0x00010000, "PADDING"), new(0x3C000000, 0x3C800000, "DROM"), new(0x3FC80000, 0x3FCE0000, "DRAM"),
            new(0x3FC88000, 0x3FD00000, "BYTE_ACCESSIBLE"), new(0x3FF00000, 0x3FF20000, "DROM_MASK"),
            new(0x40000000, 0x40060000, "IROM_MASK"), new(0x42000000, 0x42800000, "IROM"), new(0x4037C000, 0x403E0000, "IRAM"),
            new(0x50000000, 0x50002000, "RTC_IRAM"), new(0x50000000, 0x50002000, "RTC_DRAM"), new(0x600FE000, 0x60100000, "MEM_INTERNAL2"),
        ],
        // SRAM1 up to the end of the ROM's shared buffers (bootloader.memory.ld.in: "The 2nd stage bootloader can take
        // space up to the end of ROM shared buffers area (0x3fcdc710)"), at its data and its instruction addresses
        RomLoad = [new(0x3FC80000, 0x3FCDC710, "DRAM"), new(0x40380000, 0x403DC710, "IRAM")],
        Executable = [new(0x4037C000, 0x403E0000, "IRAM"), new(0x50000000, 0x50002000, "RTC memory")],
        Aliases = [new(new(0x3FC80000, 0x3FCE0000, "DRAM"), new(0x40380000, 0x403E0000, "IRAM"), Inverted: false)],
        Drom = new(0x3C000000, 0x3C800000, "DROM"),
        Irom = new(0x42000000, 0x42800000, "IROM"),
        DromPage = 0x3C000000,
        IromPage = 0x42010000,
        // mmu_hal_map_region checks mmu_ll_check_valid_ext_vaddr_region(start, start + length - 1): an empty range at a
        // page's start ends below it
        AssertsEmptyMappedRange = true,
        BootloaderLoad =
        [
            new(0x3FC80000, 0x3FCE0000, "DRAM"), new(0x4037C000, 0x403E0000, "IRAM"), new(0x50000000, 0x50002000, "RTC memory"),
        ],
        BootloaderRam =
        [
            new(0x403CE710, 0x403D5710, "loader IRAM (bootloader.memory.ld.in iram_loader_seg)"),
            new(0x3FCCE710, 0x3FCD5710, "loader IRAM (bootloader.memory.ld.in iram_loader_seg, 0x403ce710 on the instruction bus)"),
            new(0x3FCD5710, 0x3FCDA710, "data (bootloader.memory.ld.in dram_seg)"),
            new(0x403D5710, 0x403DA710, "data (bootloader.memory.ld.in dram_seg, 0x3fcd5710 on the data bus)"),
            new(0x3FCD4710, 0x3FCDE710, "stack (the ROM's PRO CPU stack from 0x3fcdc710 up to SOC_ROM_STACK_START 0x3fcde710, and the 32 KB esp_image_format.c keeps free below it)"),
            new(0x403D4710, 0x403DE710, "stack (the ROM's PRO CPU stack, 0x3fcdc710-0x3fcde70f on the data bus, and the 32 KB below it)"),
        ],
        ReadsDescription = false,
        ChecksEfuseBlockRevision = true,
    };

    /// <summary>Every chip, by chip id.</summary>
    public static IReadOnlyList<EspChip> All { get; } = [Esp32c5, Esp32, Esp32s3, Esp32c6, Esp32c3];

    /// <summary>The chip whose image header carries <paramref name="chipId"/>; null when ChipSharp has none.</summary>
    public static EspChip? ById(int chipId) => All.FirstOrDefault(chip => chip.ChipId == chipId);

    /// <summary>The chip <paramref name="target"/>'s <c>"esp.chipId"</c> names.</summary>
    /// <exception cref="ChipSharpException">The setting is missing, not a number, or no chip ChipSharp knows.</exception>
    public static EspChip For(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("esp.chipId") ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'esp.chipId' is missing; an ESP image needs it ({Known}).");
        var digits = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        var style = digits.Length == text.Length ? NumberStyles.None : NumberStyles.AllowHexSpecifier;
        if (!int.TryParse(digits, style, CultureInfo.InvariantCulture, out var id))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'esp.chipId' is \"{text}\"; write a number up to 65535.");
        }

        return ById(id) ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'esp.chipId' is {id}, which is no chip ChipSharp makes ESP images for ({Known}).");
    }

    private static string Known => string.Join(", ", All.Select(chip => $"the {chip.Name}'s is {chip.ChipId}"));

    public override string ToString() => Name;
}

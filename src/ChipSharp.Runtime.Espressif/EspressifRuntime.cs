using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;

namespace ChipSharp.Runtime.Espressif;

/// <summary>
/// The peripheral layer Espressif's chips of one generation share, as freestanding C that each chip's runtime adds to
/// its architecture's and its own (the esp32c5 runtime to the riscv32 one, the esp32s3 runtime to the xtensa one). The
/// ESP32-C5 and the ESP32-S3 have the same GPIO block (with its GPIO matrix and IO MUX), SYSTIMER and USB Serial/JTAG
/// controller: their SVDs have the same registers and fields by name, at each chip's addresses, so the code is written
/// once with the names, and what differs is each chip's data, in its chip header (<see cref="HeaderFileName"/> lists it):
/// how many pins and banks, which IO MUX function is the GPIO matrix, the interrupt sources and the CPU interrupts they
/// are routed to, and the few helpers its core needs (interrupts off and on, routing, the wait for an interrupt). The
/// UARTs are not the same (the C5's has the _SYNC registers and REG_UPDATE, its clock in PCR; the S3's its clock in
/// UART_CLK_CONF), so each chip has its own; nor are the timer groups', the watchdogs' and the clocks' registers, which
/// stay in each chip's boot file, nor the SAR ADCs (the C5's one-shot reads go through APB_SARADC's digital controller, the
/// S3's through SENS, the RTC controller). The I2C controllers and the general-purpose SPI controllers are the same
/// generation on both, register for register; the LEDC is the same but for its timers' fields and where a duty's fade
/// parameters are (the C5's gamma RAM, the S3's CONF1): those files are the layer's too, each chip's differences its data
/// (its buses, their bases, signals and clocks, its channels and widest resolution).
/// <list type="bullet">
/// <item><see cref="HeaderFileName"/>: what the layer's files share: the GPIO block's banks, the per-pin registers, the
/// GPIO matrix's helpers for the buses (esp_pad, esp_connect_output, ...), and what the chip's header must define.</item>
/// <item><see cref="ChipGlueFileName"/>: written for the chip (<see cref="ChipHeader"/>): the include of its header.</item>
/// <item><see cref="RuntimeFileName"/>: chipsharp_chip_init, the pins, SYSTIMER's count, the delays, the clock, the registers.</item>
/// <item><see cref="EventsFileName"/>: the timer event (SYSTIMER's alarm 1) and the pin event (the GPIO edge interrupts).</item>
/// <item><see cref="UsbConsoleFileName"/>: the console on the USB Serial/JTAG port, Console.Read; and on UART0 too where
/// the chip's header says so (the ESP32-S3's).</item>
/// <item><see cref="FailuresFileName"/>: what a program does where .NET throws an exception, said on the console.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="PwmFileName"/>: ChipSharp.Hardware's I2c on the
/// I2C controllers, Spi on GP-SPI2 (and the S3's GP-SPI3), Pwm on the LEDC, their pins through the GPIO matrix.</item>
/// </list>
/// The linker keeps of them only what a program uses.
/// </summary>
public static class EspressifRuntime
{
    /// <summary>The layer's header, which its files include.</summary>
    public const string HeaderFileName = "espressif.h";

    /// <summary>The header the layer includes for the chip's data, which <see cref="ChipHeader"/> writes.</summary>
    public const string ChipGlueFileName = "espressif_chip.h";

    /// <summary>The C file with the start-up, the pins, SYSTIMER's count and delays, the clock and the registers.</summary>
    public const string RuntimeFileName = "espressif_runtime.c";

    /// <summary>The C file with the timer and pin events.</summary>
    public const string EventsFileName = "espressif_events.c";

    /// <summary>The C file with the console on the USB Serial/JTAG controller, and Console.Read.</summary>
    public const string UsbConsoleFileName = "espressif_usb_console.c";

    /// <summary>The C file with what a program does where .NET throws an exception, said on the console.</summary>
    public const string FailuresFileName = "espressif_failures.c";

    /// <summary>The C file with the I2C controllers (I2c).</summary>
    public const string I2cFileName = "espressif_i2c.c";

    /// <summary>The C file with the general-purpose SPI controllers (Spi).</summary>
    public const string SpiFileName = "espressif_spi.c";

    /// <summary>The C file with the LEDC (Pwm).</summary>
    public const string PwmFileName = "espressif_pwm.c";

    /// <summary>
    /// The pulse counters (PulseCounter) on the PCNT, which <see cref="PwmFileName"/> compiles in its object on a chip
    /// whose header has them (the S3, the C6); the chip's runtime ships it.
    /// </summary>
    public const string PulseCounterFileName = "espressif_pulse_counter.h";

    /// <summary>
    /// The bit streams (Bitstream) on the RMT's TX channels, which <see cref="PwmFileName"/> compiles in its object on a
    /// chip whose header has them (the S3); the chip's runtime ships it.
    /// </summary>
    public const string BitstreamFileName = "espressif_bitstream.h";

    /// <summary>
    /// The layer's files a chip's runtime starts with, in the order a build takes them: the header, the start-up, pins and
    /// time, the events, the console and the failures.
    /// </summary>
    public static IReadOnlyList<string> CoreFileNames { get; } =
        [HeaderFileName, RuntimeFileName, EventsFileName, UsbConsoleFileName, FailuresFileName];

    /// <summary>
    /// The layer's buses and outputs (<see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="PwmFileName"/>), which
    /// a chip's runtime adds where its own files of the kind go (<see cref="Source"/>): the order of a program's objects is
    /// the order of its code and variables, so the ESP32-C5's stay where its own files of them were.
    /// </summary>
    public static IReadOnlyList<string> BusFileNames { get; } = [I2cFileName, SpiFileName, PwmFileName];

    /// <summary>Every file of the layer: <see cref="CoreFileNames"/> and <see cref="BusFileNames"/>.</summary>
    public static IReadOnlyList<string> FileNames { get; } = [.. CoreFileNames, .. BusFileNames];

    /// <summary>
    /// The layer's first files for the chip whose header is <paramref name="chipHeader"/> (e.g. "esp32c5_chip.h", which the
    /// chip's runtime ships): <see cref="ChipHeader"/> and every file of <see cref="CoreFileNames"/>; the chip's runtime adds
    /// <see cref="BusFileNames"/> itself.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> Sources(string chipHeader) =>
        [ChipHeader(chipHeader), .. CoreFileNames.Select(Source)];

    /// <summary>
    /// <see cref="ChipGlueFileName"/> for the chip: the include of <paramref name="chipHeader"/>, its data and helpers for
    /// the layer (espressif.h says what it defines).
    /// </summary>
    public static GeneratedFile ChipHeader(string chipHeader)
    {
        ArgumentException.ThrowIfNullOrEmpty(chipHeader);
        if (!chipHeader.EndsWith(".h", StringComparison.Ordinal) || chipHeader.IndexOfAny(['"', '\\', '/', '\n']) >= 0)
        {
            throw new ArgumentException($"'{chipHeader}' is not the name of a header file.", nameof(chipHeader));
        }

        return new GeneratedFile(ChipGlueFileName, $$"""
            // ChipSharp runtime for Espressif's chips: the chip whose data the shared layer (espressif.h) takes, written by
            // the chip's runtime (EspressifRuntime.ChipHeader).
            #ifndef ESPRESSIF_CHIP_H
            #define ESPRESSIF_CHIP_H

            #include "{{chipHeader}}"

            #endif

            """.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// The C file with the TWAI controllers (Can) of the ESP32, the ESP32-S3, the ESP32-C3 and the ESP32-C6, for a program
    /// that uses Can (<see cref="Twai"/>).
    /// </summary>
    public const string TwaiFileName = "espressif_twai.c";

    /// <summary>The header <see cref="TwaiFileName"/> takes the chip's half from, which <see cref="Twai"/> writes.</summary>
    public const string TwaiChipFileName = "espressif_twai_chip.h";

    /// <summary>
    /// The CAN files for a chip with the TWAI controller (a program that uses ChipSharp.Hardware.Can has them, through the
    /// chip runtime's ICanRuntime): <paramref name="chipHalf"/>, the chip's own header of its TWAI (esp32s3_twai.h, ...),
    /// as <see cref="TwaiChipFileName"/>, and <see cref="TwaiFileName"/>.
    /// </summary>
    public static RuntimeSources Twai(GeneratedFile chipHalf)
    {
        ArgumentNullException.ThrowIfNull(chipHalf);
        return new RuntimeSources([new GeneratedFile(TwaiChipFileName, chipHalf.Content), Source(TwaiFileName)]);
    }

    /// <summary>The SD/MMC host of the ESP32 and the ESP32-S3: its state, waits, commands, clock and reset (<see cref="SdBus"/>).</summary>
    public const string SdmmcFileName = "espressif_sdmmc.h";

    /// <summary>ChipSharp.Hardware.SdBus's functions on that host, but its Open and Close, which each chip has of its own.</summary>
    public const string SdmmcBusFileName = "espressif_sdmmc_bus.h";

    /// <summary>
    /// The SD bus's files for a chip with the SD/MMC host (a program that uses ChipSharp.Hardware.SdBus has them, through the
    /// chip runtime's ISdBusRuntime): the two both chips share and <paramref name="chipFile"/>, the chip's own, which includes
    /// them (esp32s3_sdmmc.c, esp32_sdmmc.h).
    /// </summary>
    public static RuntimeSources SdBus(GeneratedFile chipFile)
    {
        ArgumentNullException.ThrowIfNull(chipFile);
        return new RuntimeSources([Source(SdmmcFileName), Source(SdmmcBusFileName), chipFile]);
    }

    /// <summary>The C file with the storage area in the SPI flash (Storage), for a program that uses it.</summary>
    public const string StorageFileName = "espressif_storage.c";

    /// <summary>The header <see cref="StorageFileName"/> takes the chip's ROM from, which <see cref="Storage"/> writes.</summary>
    public const string StorageRomFileName = "espressif_storage_rom.h";

    /// <summary>
    /// The storage area's files for a chip (a program that uses ChipSharp.Hardware.Storage has them, through the chip
    /// runtime's IStorageRuntime): <see cref="StorageRomFileName"/>, written from <paramref name="rom"/>, and
    /// <see cref="StorageFileName"/>.
    /// </summary>
    public static RuntimeSources Storage(EspStorageRom rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        static string Hex(uint value) => "0x" + value.ToString("x8", System.Globalization.CultureInfo.InvariantCulture) + "u";
        // the ESP32's extra dummy cycles (on the line before, so that no other chip's header changes)
        var dummy = rom.DummyLenPlus == 0
            ? ""
            : $"\n#define ESP_ROM_SPIFLASH_DUMMY_LEN_PLUS {Hex(rom.DummyLenPlus)} // g_rom_spiflash_dummy_len_plus: SPI0's, SPI1's" +
              $"\n#define ESP_SPI1_CLOCK {Hex(rom.Spi1Clock)}                 // SPI1's CLOCK register" +
              $"\n#define ESP_APB_HZ {rom.ApbHertz}u                      // the APB the runtime runs at";
        return new RuntimeSources(
        [
            new GeneratedFile(StorageRomFileName, $$"""
                // ChipSharp runtime for Espressif's chips: the {{rom.Chip}}'s ROM for espressif_storage.c, written by the chip's
                // runtime (EspressifRuntime.Storage), from ESP-IDF v6.1.1's components/esp_rom/{{rom.LinkerScript}}.
                #ifndef ESPRESSIF_STORAGE_ROM_H
                #define ESPRESSIF_STORAGE_ROM_H

                #define ESP_IMAGE_ROM_OFFSET {{Hex(rom.ImageOffset)}}               // where the ROM boots the image from
                #define ESP_ROM_SPIFLASH_ERASE_SECTOR {{Hex(rom.EraseSector)}}      // esp_rom_spiflash_erase_sector
                #define ESP_ROM_SPIFLASH_WRITE {{Hex(rom.Write)}}             // esp_rom_spiflash_write
                #define ESP_ROM_SPIFLASH_READ {{Hex(rom.Read)}}              // esp_rom_spiflash_read
                #define ESP_ROM_SPIFLASH_UNLOCK {{Hex(rom.Unlock)}}            // esp_rom_spiflash_unlock (0: none called)
                #define ESP_ROM_SPIFLASH_LEGACY_DATA {{Hex(rom.LegacyData)}}       // rom_spiflash_legacy_data (a pointer), or g_rom_flashchip
                #define ESP_ROM_FLASHCHIP_IS_STRUCT {{(rom.FlashChipIsStruct ? 1 : 0)}}                // 1: the flash chip itself is there (the ESP32's)
                #define ESP_ROM_SPIFLASH_CONFIG_READMODE {{Hex(rom.ConfigReadMode)}}   // esp_rom_spiflash_config_readmode (0: left as it is)
                #define ESP_ROM_SPI_WRITE_ENABLE {{Hex(rom.WriteEnable)}}           // SPI_write_enable (0: the write above writes)
                #define ESP_ROM_SPI_WAIT_IDLE {{Hex(rom.WaitIdle)}}              // Wait_SPI_Idle{{dummy}}

                // a heap in PSRAM: the cache stopped around each flash call (0: the chip has no PSRAM; 1: the ESP32-S3's
                // data cache suspended through the ROM; 2: the ESP32's PRO CPU cache switched off)
                #define ESP_STORAGE_CACHE {{rom.Cache}}
                #define ESP_ROM_SUSPEND_DCACHE {{Hex(rom.SuspendDCache)}}             // rom_Cache_Suspend_DCache (1)
                #define ESP_ROM_RESUME_DCACHE {{Hex(rom.ResumeDCache)}}              // Cache_Resume_DCache (1)
                #define ESP_CACHE_CTRL {{Hex(rom.CacheCtrl)}}                     // DPORT_PRO_CACHE_CTRL (2)
                #define ESP_CACHE_ENABLE {{Hex(rom.CacheEnable)}}                   // its PRO_CACHE_ENABLE (2)
                #define ESP_CACHE_STATE {{Hex(rom.CacheState)}}                    // the cache's state register
                #define ESP_CACHE_STATE_MASK {{Hex(rom.CacheStateMask)}}               // its state field
                #define ESP_CACHE_STATE_IDLE {{Hex(rom.CacheStateIdle)}}               // the field once idle
                #define ESP_PSRAM_WINDOW {{Hex(rom.PsramWindow)}}                   // the data cache's window
                #define ESP_PSRAM_WINDOW_END {{Hex(rom.PsramWindowEnd)}}

                #endif

                """.ReplaceLineEndings("\n")),
            Source(StorageFileName),
        ]);
    }

    /// <summary>
    /// The C file of ChipSharp.Hardware.SpiPeripheral on the ESP32 and the ESP32-S3; only a program that uses it has it.
    /// </summary>
    public const string SpiPeripheralFileName = "espressif_spi_peripheral.c";

    /// <summary>What <see cref="SpiPeripheralFileName"/> shares with each chip's header, and what that header defines.</summary>
    public const string SpiPeripheralHeaderFileName = "espressif_spi_peripheral.h";

    /// <summary>
    /// SpiPeripheral's files for a chip (a program that uses it has them, through the chip runtime's
    /// <see cref="IDeviceModeRuntime"/>): the shared two and <paramref name="chipHeader"/>, the chip's half ("esp32_device.h",
    /// "esp32s3_device.h"), by whose name <see cref="SpiPeripheralFileName"/> knows the chip.
    /// </summary>
    public static RuntimeSources SpiPeripheral(GeneratedFile chipHeader)
    {
        ArgumentNullException.ThrowIfNull(chipHeader);
        return new RuntimeSources([Source(SpiPeripheralHeaderFileName), chipHeader, Source(SpiPeripheralFileName)]);
    }

    /// <summary>
    /// The header that finds a program's code and constants in the flash (a program too big for the SRAM, which runs its
    /// code from there: <see cref="CodeInFlashRuntime"/>), for the chip's start-up file that maps them and for Storage.
    /// </summary>
    public const string FlashImageFileName = "espressif_flash_image.h";

    /// <summary>
    /// The layer's files of a build whose program runs its code from the flash: <see cref="CodeInFlashRuntime.HeaderFileName"/>,
    /// written from <paramref name="rom"/> (the ROM's read, its flash chip, the ROM's boot offset), which the runtime's C
    /// files look for (with <paramref name="chipDefines"/>, the chip's own lines: its ROM's cache functions), and
    /// <see cref="FlashImageFileName"/>. The chip's runtime adds its own file, which maps them.
    /// </summary>
    public static RuntimeSources CodeInFlash(EspStorageRom rom, string chipDefines = "")
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(chipDefines);
        static string Hex(uint value) => "0x" + value.ToString("x8", System.Globalization.CultureInfo.InvariantCulture) + "u";
        return new RuntimeSources(
        [
            new GeneratedFile(CodeInFlashRuntime.HeaderFileName, $$"""
                // ChipSharp runtime for Espressif's chips: this build's program runs its code from the flash, through the cache
                // (it is too big for the SRAM: src/ChipSharp.Abstractions/CodeInFlashRuntime.cs). The runtime's C files look for
                // this header (__has_include); the {{rom.Chip}}'s runtime writes it (EspressifRuntime.CodeInFlash), from ESP-IDF
                // v6.1.1's components/esp_rom/{{rom.LinkerScript}}.
                #ifndef CHIPSHARP_CODE_IN_FLASH_H
                #define CHIPSHARP_CODE_IN_FLASH_H

                #define ESP_FLASH_IMAGE_OFFSET {{Hex(rom.ImageOffset)}}      // where the ROM boots the image from
                #define ESP_FLASH_ROM_READ {{Hex(rom.Read)}}          // esp_rom_spiflash_read
                #define ESP_FLASH_ROM_CHIP {{Hex(rom.LegacyData)}}          // rom_spiflash_legacy_data (a pointer), or g_rom_flashchip
                #define ESP_FLASH_ROM_CHIP_IS_STRUCT {{(rom.FlashChipIsStruct ? 1 : 0)}}                // 1: the flash chip itself is there (the ESP32's)
                {{chipDefines}}

                // The image's end in the flash, found at start-up when the ROM loaded the program (0 behind ESP-IDF's
                // bootloader): Storage's area starts after it.
                extern unsigned int chipsharp_flash_image_end;

                #endif

                """.ReplaceLineEndings("\n")),
            Source(FlashImageFileName),
        ]);
    }

    /// <summary>
    /// The RISC-V chips' (the C3's, C5's, C6's) start-up file of a program whose code runs from the flash: the cache
    /// and its MMU set up from the defines the chip puts in <see cref="CodeInFlashRuntime.HeaderFileName"/>.
    /// </summary>
    public const string FlashFileName = "espressif_flash.c";

    /// <summary>
    /// A RISC-V chip's files of a build whose program runs its code from the flash (<see cref="CodeInFlashRuntime.IsOn"/>):
    /// <see cref="CodeInFlash"/>'s with the chip's <paramref name="chipDefines"/> (its ROM's cache functions, its bus
    /// register, its MMU) and <see cref="FlashFileName"/>; none for every other build.
    /// </summary>
    public static IReadOnlyList<GeneratedFile> RiscvCodeInFlash(TargetDescription target, EspStorageRom rom, string chipDefines)
    {
        ArgumentNullException.ThrowIfNull(target);
        return CodeInFlashRuntime.IsOn(target) ? [.. CodeInFlash(rom, chipDefines).Files, Source(FlashFileName)] : [];
    }

    /// <summary>One of the layer's files by name, e.g. <see cref="RuntimeFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(EspressifRuntime), fileName));
}

/// <summary>
/// A chip's ROM, as espressif_storage.c calls it: where the ROM boots the image from, and the addresses of its SPI flash
/// functions and of its flash chip's data (ESP-IDF's components/esp_rom/&lt;chip&gt;/ld/&lt;chip&gt;.rom.ld).
/// </summary>
/// <param name="Chip">The chip's name, for the header's comment: "ESP32-C5".</param>
/// <param name="LinkerScript">The ROM's linker script in ESP-IDF's esp_rom, for the comment: "esp32c5/ld/esp32c5.rom.ld".</param>
/// <param name="ImageOffset">The flash offset the ROM boots the image from: 0x0, the C5's 0x2000.</param>
/// <param name="EraseSector">esp_rom_spiflash_erase_sector.</param>
/// <param name="Write">esp_rom_spiflash_write.</param>
/// <param name="Read">esp_rom_spiflash_read.</param>
/// <param name="Unlock">esp_rom_spiflash_unlock.</param>
/// <param name="LegacyData">rom_spiflash_legacy_data: where the pointer to the ROM's flash chip is.</param>
/// <param name="ConfigReadMode">
/// esp_rom_spiflash_config_readmode, which sets the ROM's reads to 03h before the first; 0 to leave them as the boot left
/// them.
/// </param>
public sealed record EspStorageRom(string Chip, string LinkerScript, uint ImageOffset, uint EraseSector, uint Write, uint Read,
    uint Unlock, uint LegacyData, uint ConfigReadMode)
{
    /// <summary>True when <see cref="LegacyData"/> is the ROM's flash chip itself (the ESP32's g_rom_flashchip).</summary>
    public bool FlashChipIsStruct { get; init; }

    /// <summary>
    /// The ROM's SPI_write_enable, for a chip whose <see cref="Write"/> must not be called (the ESP32's SPIWrite fills
    /// SPI1's buffer before the write enable, whose status reads can go through the buffer): espressif_storage.c then
    /// writes each piece itself, the write enable first, as ESP-IDF's own copy does; 0 to call <see cref="Write"/>.
    /// </summary>
    public uint WriteEnable { get; init; }

    /// <summary>The ROM's Wait_SPI_Idle, which the pieces <see cref="WriteEnable"/> says are written wait in.</summary>
    public uint WaitIdle { get; init; }

    /// <summary>
    /// g_rom_spiflash_dummy_len_plus, the ROM's extra dummy cycles for SPI0's and SPI1's reads (the ESP32's): Storage sets
    /// SPI1's for the clock SPI1 runs at (<see cref="Spi1Clock"/>, <see cref="ApbHertz"/>) before its first call, as
    /// ESP-IDF's bootloader sets it for the clock it ran SPI1 at; 0 for a chip whose runtime leaves the clock as it was.
    /// </summary>
    public uint DummyLenPlus { get; init; }

    /// <summary>SPI1's CLOCK register (CLK_EQU_SYSCLK, CLKDIV_PRE, CLKCNT_N), with <see cref="DummyLenPlus"/>.</summary>
    public uint Spi1Clock { get; init; }

    /// <summary>The APB's frequency the runtime runs at, which SPI1's clock divides, with <see cref="DummyLenPlus"/>.</summary>
    public uint ApbHertz { get; init; }

    /// <summary>
    /// How the cache is stopped around a flash call when the heap is in PSRAM: 0, no PSRAM; 1, the ESP32-S3's data cache
    /// suspended through the ROM (<see cref="SuspendDCache"/>, <see cref="ResumeDCache"/>); 2, the ESP32's PRO CPU cache
    /// switched off (<see cref="CacheCtrl"/>, <see cref="CacheEnable"/>). Either waits for the cache's state register to
    /// say idle, and takes the PSRAM's window.
    /// </summary>
    public int Cache { get; init; }

    /// <summary>rom_Cache_Suspend_DCache.</summary>
    public uint SuspendDCache { get; init; }

    /// <summary>DPORT_PRO_CACHE_CTRL.</summary>
    public uint CacheCtrl { get; init; }

    /// <summary>Its PRO_CACHE_ENABLE bit.</summary>
    public uint CacheEnable { get; init; }

    /// <summary>Cache_Resume_DCache.</summary>
    public uint ResumeDCache { get; init; }

    /// <summary>The cache's state register: the S3's EXTMEM_CACHE_STATE, the ESP32's DPORT_PRO_DCACHE_DBUG0.</summary>
    public uint CacheState { get; init; }

    /// <summary>Its state field: DCACHE_STATE, PRO_CACHE_STATE.</summary>
    public uint CacheStateMask { get; init; }

    /// <summary>The field once the cache is idle.</summary>
    public uint CacheStateIdle { get; init; }

    /// <summary>The data cache's window, where a heap in PSRAM is.</summary>
    public uint PsramWindow { get; init; }

    /// <summary>The window's end.</summary>
    public uint PsramWindowEnd { get; init; }
}

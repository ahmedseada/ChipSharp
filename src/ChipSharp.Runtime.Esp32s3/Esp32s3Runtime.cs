using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Runtime.Xtensa;

namespace ChipSharp.Runtime.Esp32s3;

/// <summary>
/// The runtime of Espressif ESP32-S3 programs (target "esp32s3" and its boards, e.g. "esp32s3-devkitc"): the Xtensa runtime
/// (<see cref="XtensaRuntime"/>: the vectors with the window handlers, the level-1 interrupt and exception entry and its
/// dispatch, the reset handler, the helpers, float math, the failure stop, the heap and garbage collector), the peripheral
/// layer it shares with the ESP32-C5 (<see cref="EspressifRuntime"/>: the start-up, the pins, SYSTIMER's delays, clock
/// and events, the console on the USB Serial/JTAG port, the failures, with this chip's data in
/// <see cref="ChipHeaderFileName"/>), and what is this chip's alone; together they implement the hardware contract
/// (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="BootFileName"/>: <c>chipsharp_chip_boot</c>, the chip's first steps (before .data and .bss): the
/// watchdogs the ROM leaves running stopped, core 1 kept in reset, and the CPU on the 40 MHz crystal (where the ROM leaves
/// it; ESP-IDF's bootloader leaves it on the PLL at 80 MHz).</item>
/// <item><see cref="AppDescFileName"/>: the 256-byte <c>esp_app_desc_t</c> that opens the image's lowest-addressed segment
/// (the target's "link.head", first in DRAM), which makes the image an app ESP-IDF's bootloader starts; the ROM ignores it.</item>
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupt sources and pins, as ChipSharp.Chips writes them from Espressif's SVD and chips/esp32s3.json
/// (src/ChipSharp.Chips/Generated).</item>
/// <item><see cref="ChipHeaderFileName"/>: what the runtime's C files share, and the chip's half of the shared layer:
/// GPIO 0-21 and 26-48 in two banks, the core interrupts the interrupt matrix routes the sources to (level 1, external,
/// level-triggered), the Xtensa core's interrupts off and on (PS.INTLEVEL, INTENABLE) and its wait (WAITI), SYSTIMER's
/// clock in SYSTEM_PERIP_CLK_EN0.</item>
/// <item>The shared layer's files (<see cref="EspressifRuntime.FileNames"/>): chip start-up (no interrupt the boot left,
/// SYSTIMER, interrupts on; the CPU's clock stays as it was found), <c>ChipSharp_Runtime_Pin*</c>,
/// <c>ChipSharp_Runtime_Delay*</c>, <c>ChipSharp_Runtime_Clock*</c> (SYSTIMER's 64-bit count),
/// <c>ChipSharp_Runtime_Register*</c>; the timer and pin events and the functions that clear them; the console
/// (Console.Write, Console.Read, the failure messages) on the USB Serial/JTAG port and, as this chip's header says, on
/// UART0 too (<see cref="ConsoleFileName"/> makes the text, shared with the other runtimes).</item>
/// <item><see cref="UartFileName"/>: UART0, the console's second port: 115200 baud from the crystal, set up on its first
/// use; the devkit's "UART" port.</item>
/// <item><see cref="SerialFileName"/>: ChipSharp.Hardware's Uart: UART0 (shared with the console), UART1 and UART2 (any pin
/// through the GPIO matrix), receive buffers and the uart event.</item>
/// <item>The shared layer's buses and outputs (<see cref="EspressifRuntime.BusFileNames"/>): I2C0 and I2C1, GP-SPI2 and
/// GP-SPI3, the LEDC's 8 channels, with this chip's data in <see cref="ChipHeaderFileName"/>.</item>
/// <item>The shared layer's pulse counters on the PCNT and bit streams on the RMT's 4 TX channels
/// (<see cref="EspressifRuntime.PulseCounterFileName"/>, <see cref="EspressifRuntime.BitstreamFileName"/>), which
/// <see cref="EspressifRuntime.PwmFileName"/> compiles in its object.</item>
/// <item><see cref="AdcFileName"/>: ChipSharp.Hardware's Adc: ADC1 and ADC2 one at a time through their RTC controllers,
/// and the temperature sensor.</item>
/// <item><see cref="I2sFileName"/>: ChipSharp.Hardware's I2s: I2S0 and I2S1, GDMA filling and emptying rings of
/// buffers.</item>
/// <item><see cref="PsramFileName"/>, for a board whose heap is in its octal PSRAM (<see cref="HeapInPsram"/>: the N16R8's
/// "link.heap", a memory region at <see cref="PsramWindow"/>) and a program that uses the heap: the PSRAM brought up and
/// mapped by the data cache before the heap starts (<c>chipsharp_heap_memory</c>, in place of the Xtensa runtime's, which
/// the header <see cref="XtensaRuntime.HeapMemoryHeader"/> leaves out). For a board whose PSRAM some of its modules carry
/// and others do not (<see cref="OptionalPsram"/>: the DevKitC-1's "link.heap" lists it after its SRAM), the same file
/// gives <c>chipsharp_heap_optional</c> instead: the PSRAM joins the heap when it answers, else the program runs on the
/// SRAM (the header <see cref="XtensaRuntime.HeapOptionalHeader"/> says so).</item>
/// <item><see cref="I2cTargetFileName"/>, and <see cref="DeviceHeaderFileName"/> with the shared layer's
/// espressif_spi_peripheral.c, for a program that uses ChipSharp.Hardware's I2cTarget or SpiPeripheral: I2C0 and I2C1,
/// GP-SPI2 and GP-SPI3 as another chip's device (<see cref="IDeviceModeRuntime"/>).</item>
/// </list>
/// The program runs from SRAM1, where the ROM loads it (the code at its instruction-bus addresses, the rest at its
/// data-bus ones): the image at flash offset 0x0, every segment loaded where it runs, its entry <c>chipsharp_reset</c>
/// (targets/chip/esp32s3.json says how and why).
/// </summary>
public sealed class Esp32s3Runtime : IArchRuntime, IStorageRuntime, IOptionalHeapRuntime, ISdBusRuntime, ICanRuntime,
    IDeviceModeRuntime
{
    /// <summary>The C file with the chip's first steps, chipsharp_chip_boot.</summary>
    public const string BootFileName = "esp32s3_boot.c";

    /// <summary>The C file with the application description (ESP-IDF's esp_app_desc_t), shared by the ESP32 and the ESP32-S3.</summary>
    public const string AppDescFileName = "esp32_app_desc.c";

    /// <summary>The chip's registers (ChipSharp.Chips, from Espressif's SVD and chips/esp32s3.json).</summary>
    public const string RegistersFileName = "esp32s3_registers.h";

    /// <summary>The chip's interrupt sources, which the interrupt matrix routes to the CPU's interrupts.</summary>
    public const string InterruptsFileName = "esp32s3_interrupts.h";

    /// <summary>The chip's pins, their IO MUX functions, the GPIO ports' registers.</summary>
    public const string PinsFileName = "esp32s3_pins.h";

    /// <summary>What the runtime's C files share, and the chip's data for the shared layer.</summary>
    public const string ChipHeaderFileName = "esp32s3_chip.h";

    /// <summary>The C file with UART0 as the console's second port.</summary>
    public const string UartFileName = "esp32s3_uart.c";

    /// <summary>The C file with Uart's ports (UART0 to UART2) and the uart event.</summary>
    public const string SerialFileName = "esp32s3_serial.c";

    /// <summary>The C file with the SAR ADCs and the temperature sensor (Adc).</summary>
    public const string AdcFileName = "esp32s3_adc.c";

    /// <summary>The file with the I2S buses (I2s): I2S0 and I2S1 in the standard mode, their rings filled and emptied by GDMA; compiled in <see cref="AdcFileName"/>'s object.</summary>
    public const string I2sFileName = "esp32s3_i2s.h";

    /// <summary>The C file with the heap in the board's octal PSRAM: its bring-up, the data cache's mapping and chipsharp_heap_memory.</summary>
    public const string PsramFileName = "esp32s3_psram.c";

    /// <summary>
    /// The C file of a program too big for the SRAM, whose code and constants are read from the flash through the caches
    /// (<see cref="CodeInFlashRuntime"/>): the start-up sets the caches up and maps them before the program runs.
    /// </summary>
    public const string FlashFileName = "esp32s3_flash.c";

    /// <summary>
    /// Where the ESP32-S3's data cache maps external memory, and how much of it: 0x3c000000, 32 MB in 512 pages of
    /// <see cref="PsramPage"/> (ESP-IDF's soc/esp32s3 ext_mem_defs.h: SOC_DRAM0_CACHE_ADDRESS_LOW and _HIGH,
    /// SOC_MMU_ENTRY_NUM). A board's heap is in its PSRAM when "link.heap" names a memory region that starts there.
    /// </summary>
    public const ulong PsramWindow = 0x3C00_0000;

    /// <inheritdoc cref="PsramWindow"/>
    public const ulong PsramWindowSize = 0x200_0000;

    /// <summary>The MMU's page, 64 KB: a heap in the PSRAM is whole pages (mmu_ll.h, MMU_PAGE_64KB).</summary>
    public const ulong PsramPage = 0x1_0000;

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    private readonly XtensaRuntime _xtensa = new();

    public string Name => "esp32s3";

    /// <summary>The ESP32-S3's half of the Espressif layer's TWAI file (Can), for a program that uses it (<see cref="Can"/>).</summary>
    public const string TwaiFileName = "esp32s3_twai.h";

    /// <summary>
    /// The CAN files (<see cref="ICanRuntime"/>), for a program that uses ChipSharp.Hardware.Can: the Espressif layer's
    /// espressif_twai.c (the TWAI controller, an SJA1000 in PeliCAN mode) with the ESP32-S3's half, <see cref="TwaiFileName"/>,
    /// as espressif_twai_chip.h.
    /// </summary>
    public RuntimeSources Can(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Twai(Source(TwaiFileName));
    }

    /// <summary>
    /// The storage area's files (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage: the
    /// shared layer's espressif_storage.c (the SPI flash after the image, through the ROM's functions) with the ESP32-S3's
    /// ROM (esp32s3/ld/esp32s3.rom.ld).
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Storage(Rom);
    }

    /// <summary>The C file of ChipSharp.Hardware.I2cTarget; only a program that uses it has it.</summary>
    public const string I2cTargetFileName = "esp32s3_i2c_target.c";

    /// <summary>This chip's half of ChipSharp.Hardware.SpiPeripheral: its controllers, their GDMA, pins and interrupt.</summary>
    public const string DeviceHeaderFileName = "esp32s3_device.h";

    /// <summary>I2cTarget's file (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources I2cTarget(TargetDescription target) => new([Source(I2cTargetFileName)]);

    /// <summary>SpiPeripheral's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources SpiPeripheral(TargetDescription target) => EspressifRuntime.SpiPeripheral(Source(DeviceHeaderFileName));

    /// <summary>
    /// The C file of the SD bus (ChipSharp.Hardware.SdBus): the SD/MMC host's first slot, on any pins through the GPIO
    /// matrix, its blocks by the host's own DMA; only a program that uses SdBus has it. What it shares with the ESP32's is the
    /// Espressif layer's (<see cref="EspressifRuntime.SdmmcFileName"/>).
    /// </summary>
    public const string SdBusFileName = "esp32s3_sdmmc.c";

    /// <summary>The SD bus's files (<see cref="ISdBusRuntime"/>), for a program that uses SdBus.</summary>
    public RuntimeSources SdBus(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.SdBus(Source(SdBusFileName));
    }

    /// <summary>The ESP32-S3's ROM, as the Espressif layer's storage and code-in-flash files call it (<see cref="Storage"/>).</summary>
    private static EspStorageRom Rom { get; } = new("ESP32-S3", "esp32s3/ld/esp32s3.rom.ld", ImageOffset: 0x0u,
        EraseSector: 0x400009FCu, Write: 0x40000A14u, Read: 0x40000A20u, Unlock: 0x40000A2Cu,
        LegacyData: 0x3FCEFFE4u, ConfigReadMode: 0x40000AA4u)
    {
        // a heap in the octal PSRAM (the board esp32s3-n16r8): the ROM's data cache functions (esp32s3.rom.ld),
        // EXTMEM_CACHE_STATE's DCACHE_STATE (bits 12-23, 1 when idle), the data bus's window 0x3C000000-0x3DFFFFFF
        Cache = 1, SuspendDCache = 0x400018B4u, ResumeDCache = 0x400018C0u, CacheState = 0x600C4130u, CacheStateMask = 0x00FFF000u,
        CacheStateIdle = 0x00001000u, PsramWindow = 0x3C000000u, PsramWindowEnd = 0x3E000000u,
    };

    /// <summary>
    /// What Storage takes of the S3's ROM besides, in a build whose code runs from the flash: the instruction cache
    /// suspended around its flash calls too (rom_Cache_Suspend_ICache, Cache_Resume_ICache; EXTMEM_CACHE_STATE's
    /// ICACHE_STATE, bits 0-11, 1 when idle).
    /// </summary>
    private const string FlashRomDefines =
        "#define ESP_FLASH_SUSPEND_ICACHE 0x4000189cu  // rom_Cache_Suspend_ICache\n" +
        "#define ESP_FLASH_RESUME_ICACHE 0x400018a8u   // Cache_Resume_ICache\n" +
        "#define ESP_FLASH_ICACHE_STATE_MASK 0x00000fffu // EXTMEM_CACHE_STATE's ICACHE_STATE\n" +
        "#define ESP_FLASH_ICACHE_STATE_IDLE 0x00000001u";

    /// <summary>
    /// The Xtensa start-up and helpers (with the heap, for a target with one), the chip's first steps and its headers, the
    /// shared Espressif layer with the chip's data, the console's text, the text of floats, UART0, the serial ports, the ADCs
    /// and the layer's buses and PWM (the linker leaves out of a program what it does not use; the events' handlers, only
    /// the program's own entries).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckClock(target);
        var psram = HeapInPsram(target) && target.HasHeap;
        // a PSRAM the board may not have: the same file, its bring-up the heap's optional region's
        var optional = target.HasHeap ? OptionalPsram(target) : null;
        // with a heap, the Xtensa runtime has the text of floats already (strings need it)
        var xtensa = _xtensa.Startup(target).Files;
        return new RuntimeSources(
        [
            .. xtensa,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(ChipHeaderFileName),
            .. EspressifRuntime.Sources(ChipHeaderFileName),
            Source(BootFileName), Source(AppDescFileName), Source(UartFileName), Source(ConsoleFileName),
            Source(SerialFileName), Source(AdcFileName), Source(I2sFileName), .. EspressifRuntime.BusFileNames.Select(EspressifRuntime.Source),
            EspressifRuntime.Source(EspressifRuntime.PulseCounterFileName),
            EspressifRuntime.Source(EspressifRuntime.BitstreamFileName),
            .. xtensa.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            .. psram ? new[] { Source(PsramFileName), XtensaRuntime.HeapMemoryHeader } : [],
            .. optional is { } region ? new[] { Source(PsramFileName), XtensaRuntime.HeapOptionalHeader(region) } : [],
            // a program too big for the SRAM: the caches set up and its code and constants mapped from the flash at start-up
            .. CodeInFlashRuntime.IsOn(target)
                ? [.. EspressifRuntime.CodeInFlash(Rom, FlashRomDefines).Files, Source(FlashFileName)]
                : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>
    /// The place in <paramref name="target"/>'s "link.heap" (1 or more) of the octal PSRAM that some of the board's modules
    /// carry and others do not: a memory region that starts at <see cref="PsramWindow"/>, listed after the first (the
    /// ESP32-S3-DevKitC-1's: "dram", "romstack", "sram2", then "psram"). The runtime then brings the PSRAM up when the heap
    /// starts (<see cref="PsramFileName"/>'s <c>chipsharp_heap_optional</c>): it joins the heap, as much of it as the
    /// PSRAM has, when it answers, and stays out when it does not, without an error. Null when there is none: a heap in
    /// SRAM, or in a PSRAM listed first, which the board must have (<see cref="HeapInPsram"/>). Stops the build when a
    /// region listed after the first is in the window but does not start there, is past its 32 MB or not whole 64 KB pages.
    /// </summary>
    public static int? OptionalPsram(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var names = target.HeapRegions;
        for (var i = 1; i < names.Count; i++)
        {
            if (!target.Memory.TryGetValue(names[i], out var region) || region.End <= PsramWindow
                || region.Origin >= PsramWindow + PsramWindowSize)
            {
                continue;
            }

            if (region.Origin != PsramWindow || region.Size == 0 || region.Size > PsramWindowSize || region.Size % PsramPage != 0)
            {
                throw new ChipSharpException($"Target '{target.Name}': 'link.heap' lists \"{names[i]}\", at 0x{region.Origin:x8}, " +
                    $"{region.Size} bytes, in the window the data cache maps the PSRAM at; a PSRAM the heap may take starts at " +
                    $"0x{PsramWindow:x8}, is 32 MB at most and whole 64 KB pages of the MMU, e.g. \"psram\": {{ \"origin\": " +
                    "\"0x3C000000\", \"size\": \"0x800000\" }.");
            }

            return i;
        }

        return null;
    }

    /// <summary><see cref="OptionalPsram"/>, for <c>chipsharp build</c>'s report (<see cref="IOptionalHeapRuntime"/>).</summary>
    public int? OptionalHeapRegion(TargetDescription target) => OptionalPsram(target);

    /// <summary>
    /// True when <paramref name="target"/>'s heap is in its octal PSRAM: its "link.heap" names (first, when it lists several:
    /// the chip's own list starts with "dram", the heap between the variables and the stack) a memory region other than
    /// "link.data"'s that starts at <see cref="PsramWindow"/> (the ESP32-S3 N16R8's "psram"), which the runtime then brings
    /// up and maps before the heap starts (<see cref="PsramFileName"/>). Stops the build when "link.heap" names a region the
    /// ESP32-S3 cannot have its heap in: anywhere else, past the window's 32 MB, or not whole 64 KB pages of the MMU.
    /// </summary>
    public static bool HeapInPsram(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var name = target.HeapRegions.FirstOrDefault();
        if (name is null || name == target.Setting("link.data") || !target.Memory.TryGetValue(name, out var region))
        {
            return false; // the heap in SRAM1, between the variables and the stack (a region that is missing: ChipSettings says so)
        }

        if (region.Origin != PsramWindow || region.Size == 0 || region.Size > PsramWindowSize || region.Size % PsramPage != 0)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'link.heap' is \"{name}\", at 0x{region.Origin:x8}, " +
                $"{region.Size} bytes; on the ESP32-S3 a heap of its own is in the PSRAM, in the window the data cache maps " +
                $"at 0x{PsramWindow:x8}: a region that starts there, 32 MB at most and whole 64 KB pages of the MMU, e.g. " +
                "\"psram\": { \"origin\": \"0x3C000000\", \"size\": \"0x800000\" }. Without one the heap is in SRAM1 (no " +
                "'link.heap').");
        }

        return true;
    }

    /// <summary>The Xtensa runtime's level-1 interrupt dispatch (the core's 32 interrupts, the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _xtensa.InterruptEntry(target);

    /// <summary>The Xtensa runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _xtensa.Atomics(target);

    /// <summary>The crystal's frequency, the CPU's clock the start-up sets: the one "clockHz" the runtime takes.</summary>
    public const long CrystalHertz = 40_000_000;

    /// <summary>
    /// Stops the build unless <paramref name="target"/>'s "clockHz" is <see cref="CrystalHertz"/>: the start-up puts the
    /// CPU on the crystal, undivided (where the ROM leaves it; ESP-IDF's bootloader leaves it on the PLL at 80 MHz), and
    /// raises it to no PLL frequency, which takes ESP-IDF's rtc_clk_cpu_freq_set_config (the BBPLL's configuration over the
    /// analog I2C, and for 240 MHz the digital core's voltage raised first: esp_hw_support's port/esp32s3/rtc_clk.c), not
    /// tried on a board. Its time does not depend on the CPU's clock (SYSTIMER counts from the crystal).
    /// </summary>
    public static void CheckClock(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("clockHz") ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'clockHz' is missing: the CPU's clock the board runs at, {CrystalHertz} (the crystal, as " +
            "the ROM leaves it).");
        if (text != CrystalHertz.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{text}\"; the esp32s3 runtime runs the CPU at " +
                $"{CrystalHertz} (the crystal, as the ROM leaves it and its start-up sets it) and raises it to no PLL frequency.");
        }
    }

    /// <summary>One of this runtime's source files by name, e.g. <see cref="BootFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Esp32s3Runtime), fileName));
}

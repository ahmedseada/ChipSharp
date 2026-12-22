using System.Text.Json;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Runtime.Xtensa;

namespace ChipSharp.Runtime.Esp32;

/// <summary>
/// The runtime of Espressif ESP32 programs (target "esp32" and its boards, e.g. "esp32-devkitc"): the Xtensa runtime
/// (<see cref="XtensaRuntime"/>: the vectors with the window handlers, the level-1 interrupt and exception entry and its
/// dispatch, the reset handler, the helpers, float math, the failure stop, and the heap and garbage collector) plus what
/// this chip needs, which implements the hardware contract (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="BootFileName"/>: <c>chipsharp_chip_boot</c>, the chip's first steps (before .data and .bss): the
/// watchdogs the ROM leaves running stopped, and core 1 kept in reset.</item>
/// <item><see cref="AppDescFileName"/>: the 256-byte <c>esp_app_desc_t</c> that opens the image's lowest-addressed segment
/// (the target's "link.head", first in DRAM), which makes the image an app ESP-IDF's bootloader starts; the ROM ignores it.</item>
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupt sources and pins, as ChipSharp.Chips writes them from Espressif's SVD and chips/esp32.json
/// (src/ChipSharp.Chips/Generated); <see cref="ChipHeaderFileName"/> has what the runtime's C files share.</item>
/// <item><see cref="SourceFileName"/>: chip start-up (the CPU and APB on the 40 MHz crystal whoever started the program,
/// UART0's speed for it, the interrupt matrix quiet, TIMG0's timer 0 counting) and the runtime functions programs call:
/// <c>ChipSharp_Runtime_Pin*</c> (GPIO 0-19, 21-23, 25-27, 32-39; the RTC pads' pulls in RTCIO),
/// <c>ChipSharp_Runtime_Delay*</c>, <c>ChipSharp_Runtime_Clock*</c> (TIMG0's timer 0), <c>ChipSharp_Runtime_Register*</c>.</item>
/// <item><see cref="InterruptsSourceFileName"/>: the timer and pin events of the program's <c>[Interrupt]</c> methods
/// (<c>ChipSharp_Runtime_Timer*</c> on TIMG0's timer 1, <c>ChipSharp_Runtime_Pin*Watch</c> on the GPIO's level
/// interrupts), and the functions that clear them, which the target's "interrupts" table names.</item>
/// <item><see cref="ConsoleSourceFileName"/>: the console on UART0, the DevKitC's USB-to-UART bridge (Console.Write,
/// Console.Read, the failure messages); <see cref="ConsoleFileName"/> makes the text, shared with the other runtimes.</item>
/// <item><see cref="FailuresFileName"/>: what the program does where .NET would throw, said on the console.</item>
/// <item>The peripherals of ChipSharp.Hardware (wave 2), each in its own file, which <see cref="BusHeaderFileName"/> (the
/// GPIO matrix, the peripherals' clocks, the FIFOs' AHB addresses) serves: <see cref="UartFileName"/> (<c>Uart</c> on UART0,
/// the console's, and UART1 and UART2 through the GPIO matrix, and the uart event), <see cref="I2cFileName"/> (<c>I2c</c> on
/// I2C0 and I2C1), <see cref="SpiFileName"/> (<c>Spi</c> on SPI2 and SPI3, on their IO MUX pins or through the matrix),
/// <see cref="AdcFileName"/> (<c>Adc</c> on the SAR ADCs' RTC controllers, and <c>Dac</c> on the two 8-bit DACs, GPIO 25
/// and 26), <see cref="PwmFileName"/> (<c>Pwm</c> on the LEDC's 16 channels), <see cref="PulseCounterFileName"/>
/// (<c>PulseCounter</c> on the PCNT's 8 units), <see cref="BitstreamFileName"/> (<c>Bitstream</c> on the RMT's 8
/// channels) and <see cref="I2sFileName"/> (<c>I2s</c> on I2S0 and I2S1 with their DMA).</item>
/// <item><see cref="PsramFileName"/>, for a board whose heap is in its PSRAM (<see cref="HeapInPsram"/>: the ESP32-CAM's
/// "link.heap", a memory region at <see cref="PsramWindow"/>) and a program that uses the heap: the PSRAM brought up and
/// mapped by the cache before the heap starts (<c>chipsharp_heap_memory</c>, in place of the Xtensa runtime's, which the
/// header <see cref="XtensaRuntime.HeapMemoryHeader"/> leaves out).</item>
/// <item><see cref="SdBusFileName"/> with the Espressif layer's espressif_sdmmc.h, for a program that uses <c>SdBus</c>.</item>
/// <item><see cref="DeviceHeaderFileName"/> with the Espressif layer's espressif_spi_peripheral.c, for a program that uses
/// <c>SpiPeripheral</c>: SPI2 and SPI3 as another chip's device (<see cref="IDeviceModeRuntime"/>).</item>
/// </list>
/// The program runs from IRAM and DRAM, where the ROM loads it: the image at flash offset 0x1000, every segment loaded where
/// it runs, its entry <c>chipsharp_reset</c> (targets/chip/esp32.json says how and why); behind ESP-IDF's bootloader the
/// same image as an app at 0x10000. The linker leaves out of a program what it does not use.
/// </summary>
public sealed class Esp32Runtime : IArchRuntime, IStorageRuntime, IOptionalHeapRuntime, ICanRuntime, ICameraBusRuntime, ISdBusRuntime, IDeviceModeRuntime
{
    /// <summary>The C file with the chip's first steps, chipsharp_chip_boot.</summary>
    public const string BootFileName = "esp32_boot.c";

    /// <summary>The C file with the application description (ESP-IDF's esp_app_desc_t), shared by the ESP32 and the ESP32-S3.</summary>
    public const string AppDescFileName = "esp32_app_desc.c";

    /// <summary>The chip's registers (ChipSharp.Chips, from Espressif's SVD and chips/esp32.json).</summary>
    public const string RegistersFileName = "esp32_registers.h";

    /// <summary>The chip's interrupt sources, which the interrupt matrix routes to the CPU's interrupts.</summary>
    public const string InterruptsFileName = "esp32_interrupts.h";

    /// <summary>The chip's pins, their IO MUX functions, the GPIO ports' registers.</summary>
    public const string PinsFileName = "esp32_pins.h";

    /// <summary>What the runtime's C files share: the interrupt routing, waiting for an interrupt, the pads, the timers.</summary>
    public const string ChipHeaderFileName = "esp32_chip.h";

    /// <summary>The C file with the chip's start-up and the pins, delays, clock and registers.</summary>
    public const string SourceFileName = "esp32_runtime.c";

    /// <summary>The C file with the events of <c>[Interrupt]</c> methods: the timer (TIMG0's timer 1) and pin changes.</summary>
    public const string InterruptsSourceFileName = "esp32_interrupts.c";

    /// <summary>The C file with the console on UART0, and Console.Read.</summary>
    public const string ConsoleSourceFileName = "esp32_console.c";

    /// <summary>The C file with what the program does where .NET would throw, said on the console.</summary>
    public const string FailuresFileName = "esp32_failures.c";

    /// <summary>What the peripherals' files share: the GPIO matrix, the peripherals' clocks and resets, the FIFOs' AHB addresses.</summary>
    public const string BusHeaderFileName = "esp32_bus.h";

    /// <summary>The C file with the serial ports (UART0-2) and the uart event.</summary>
    public const string UartFileName = "esp32_uart.c";

    /// <summary>The C file with the I2C buses (I2C0, I2C1).</summary>
    public const string I2cFileName = "esp32_i2c.c";

    /// <summary>The C file with the SPI buses (SPI2, SPI3).</summary>
    public const string SpiFileName = "esp32_spi.c";

    /// <summary>The C file with the analog inputs (ADC1, ADC2) and outputs (DAC1, DAC2).</summary>
    public const string AdcFileName = "esp32_adc.c";

    /// <summary>The C file with the PWM outputs (the LEDC).</summary>
    public const string PwmFileName = "esp32_pwm.c";

    /// <summary>The pulse counters (the PCNT), which <see cref="PwmFileName"/> includes: compiled in its object.</summary>
    public const string PulseCounterFileName = "esp32_pulse_counter.h";

    /// <summary>The bit streams (the RMT), which <see cref="PwmFileName"/> includes too: compiled in its object.</summary>
    public const string BitstreamFileName = "esp32_bitstream.h";

    /// <summary>The file with the I2S buses (I2s): I2S0 and I2S1, their rings filled and emptied by their own DMA; compiled in <see cref="PwmFileName"/>'s object.</summary>
    public const string I2sFileName = "esp32_i2s.h";

    /// <summary>
    /// The chip's PLL started for the I2S modules' 160 MHz clock, which <see cref="I2sFileName"/> includes (and the camera's
    /// bus and the SD bus share, started once for the three); the CPU stays on the crystal.
    /// </summary>
    public const string PllFileName = "esp32_pll.h";

    /// <summary>The C file with the heap in the board's PSRAM: its bring-up, the cache's mapping and chipsharp_heap_memory.</summary>
    public const string PsramFileName = "esp32_psram.c";

    /// <summary>
    /// The C file of a program too big for the SRAM, whose code and constants are read from the flash through the cache
    /// (<see cref="CodeInFlashRuntime"/>): the start-up maps them (and sets SPI0's reads) before the program runs.
    /// </summary>
    public const string FlashFileName = "esp32_flash.c";

    /// <summary>
    /// Where the ESP32's cache maps external RAM on the data bus, and how much of it: 0x3f800000, 4 MB (TRM v5.9, Table
    /// 3.3-4, "External SRAM"). A board's heap is in its PSRAM when "link.heap" names a memory region that starts there.
    /// </summary>
    public const ulong PsramWindow = 0x3F80_0000;

    /// <inheritdoc cref="PsramWindow"/>
    public const ulong PsramWindowSize = 0x40_0000;

    /// <summary>
    /// The clang flag of a board whose heap is in its PSRAM: Espressif's LLVM keeps the code clear of the PSRAM cache bug
    /// of ESP32 revisions 0 to 2 (a store to the PSRAM lost when an interrupt comes at the wrong time) with a MEMW after
    /// each store that a load follows, as GCC's flag of the same name does for ESP-IDF (CONFIG_SPIRAM_CACHE_WORKAROUND).
    /// </summary>
    public const string PsramCacheFixFlag = "-mfix-esp32-psram-cache-issue";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The crystal's frequency (the DevKitC's), the CPU's and APB's clock once the start-up has put them on it.</summary>
    public const long CrystalHertz = 40_000_000;

    private readonly XtensaRuntime _xtensa = new();

    public string Name => "esp32";

    /// <summary>The ESP32's half of the Espressif layer's TWAI file (Can), for a program that uses it (<see cref="Can"/>).</summary>
    public const string TwaiFileName = "esp32_twai.h";

    /// <summary>
    /// The CAN files (<see cref="ICanRuntime"/>), for a program that uses ChipSharp.Hardware.Can: the Espressif layer's
    /// espressif_twai.c (the TWAI controller, an SJA1000 in PeliCAN mode) with the ESP32's half, <see cref="TwaiFileName"/>,
    /// as espressif_twai_chip.h.
    /// </summary>
    public RuntimeSources Can(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Twai(Source(TwaiFileName));
    }

    /// <summary>
    /// The storage area's files (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage: the
    /// Espressif layer's espressif_storage.c (the SPI flash after the image at 0x1000, through the ROM's functions) with
    /// the ESP32's ROM: SPIEraseSector, SPIWrite and SPIRead (ESP-IDF names its own copies esp_rom_spiflash_*, so its
    /// esp32.rom.ld lists the ROM's no more: 0x40062CCC, 0x40062D50 and 0x40062ED8, each an ENTRY instruction in the
    /// ROM, as in ESP-IDF's earlier esp32.rom.spiflash.ld), no SPIUnlock (ESP-IDF replaces it: its status register write
    /// does not suit every flash), g_rom_flashchip (the flash chip itself), no read-mode function; SPIWrite's pages
    /// written by the runtime itself, through the ROM's SPI_write_enable and Wait_SPI_Idle (0x40062320 and 0x400622C0,
    /// as esp32.rom.spiflash.ld named them): SPIWrite puts the 32 bytes in SPI1's W0-W7 before its write enable, whose
    /// status reads go through W0 once ESP-IDF's bootloader has set g_rom_spiflash_dummy_len_plus[1] (a 40 or 80 MHz
    /// flash), so the first word of every 32 bytes would be written as the status; with the heap in the PSRAM (the
    /// ESP32-CAM), the PRO CPU's cache off around each call.
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Storage(Rom);
    }

    /// <summary>
    /// The camera's bus (ChipSharp.Hardware.CameraBus): I2S0 in its camera mode with its own DMA, compiled in
    /// <see cref="PwmFileName"/>'s object with the I2S buses; only a program that uses CameraBus has it, and the runtime's
    /// other files ask whether it is there.
    /// </summary>
    public const string CameraBusFileName = "esp32_camera.h";

    /// <summary>What a camera's frame is, from the words the DMA wrote: no registers, so it runs on a PC too.</summary>
    public const string CameraFrameFileName = "esp32_camera_frame.h";

    /// <summary>The camera's bus's files (<see cref="ICameraBusRuntime"/>), for a program that uses CameraBus.</summary>
    public RuntimeSources CameraBus(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(CameraBusFileName), Source(CameraFrameFileName)]);
    }

    /// <summary>
    /// The SD bus (ChipSharp.Hardware.SdBus): the SD/MMC host's second slot on its own pins, its blocks by the host's own DMA,
    /// its clock from the chip's PLL (<see cref="PllFileName"/>), so compiled in <see cref="PwmFileName"/>'s object with the
    /// I2S buses; only a program that uses SdBus has it. What it shares with the ESP32-S3's is the Espressif layer's
    /// (<see cref="EspressifRuntime.SdmmcFileName"/>).
    /// </summary>
    public const string SdBusFileName = "esp32_sdmmc.h";

    /// <summary>The SD bus's files (<see cref="ISdBusRuntime"/>), for a program that uses SdBus.</summary>
    public RuntimeSources SdBus(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.SdBus(Source(SdBusFileName));
    }

    /// <summary>The ESP32's ROM, as the Espressif layer's storage and code-in-flash files call it (<see cref="Storage"/>).</summary>
    private static EspStorageRom Rom { get; } = new("ESP32", "esp32/ld/esp32.rom.ld", ImageOffset: 0x1000u,
        EraseSector: 0x40062CCCu, Write: 0x40062D50u, Read: 0x40062ED8u, Unlock: 0u, LegacyData: 0x3FFAE270u,
        ConfigReadMode: 0u)
    {
        FlashChipIsStruct = true,
        WriteEnable = 0x40062320u,
        WaitIdle = 0x400622C0u,
        // the ROM's extra dummy cycles (esp32.rom.ld: g_rom_spiflash_dummy_len_plus), set by Storage for SPI1's clock at
        // the APB's 40 MHz (espressif_storage.c), and SPI1's CLOCK register
        DummyLenPlus = 0x3FFAE290u, Spi1Clock = 0x3FF42018u, ApbHertz = (uint)CrystalHertz,
        // a heap in the PSRAM: DPORT_PRO_CACHE_CTRL's PRO_CACHE_ENABLE, DPORT_PRO_DCACHE_DBUG0's PRO_CACHE_STATE (bits
        // 7-18, 1 when idle), the PSRAM's window 0x3F800000-0x3FBFFFFF (esp32_psram.c)
        Cache = 2, CacheCtrl = 0x3FF00040u, CacheEnable = 0x8u, CacheState = 0x3FF003F0u, CacheStateMask = 0x0007FF80u,
        CacheStateIdle = 0x00000080u, PsramWindow = 0x3F800000u, PsramWindowEnd = 0x3FC00000u,
    };

    /// <summary>This chip's half of ChipSharp.Hardware.SpiPeripheral: its controllers, pins and interrupt.</summary>
    public const string DeviceHeaderFileName = "esp32_device.h";

    /// <summary>
    /// None: the ESP32's I2C controller cannot hold the clock as a target (ESP-IDF v6.1.1, api-reference/peripherals/i2c:
    /// "does not support clock stretching when operating as a slave"), so a late answer would be lost, and ChipSharp has no
    /// I2cTarget on it: its target has no <c>"i2cTarget"</c>, and nothing asks for these.
    /// </summary>
    public RuntimeSources I2cTarget(TargetDescription target) => new([]);

    /// <summary>SpiPeripheral's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources SpiPeripheral(TargetDescription target) => EspressifRuntime.SpiPeripheral(Source(DeviceHeaderFileName));

    /// <summary>
    /// The Xtensa start-up and helpers (with the heap, for a target with one), the chip's first steps and its headers, its
    /// own start-up and runtime functions, the events', the console, the text of floats, the failures and the peripherals (the linker
    /// leaves out of a program what it does not use; the runtime's own interrupt handlers, which the dispatch names, are
    /// a few instructions each); and for a program that uses the heap on a board whose heap is in its PSRAM, the PSRAM's
    /// bring-up (<see cref="PsramFileName"/>).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckClock(target);
        var psram = HeapInPsram(target) && target.HasHeap;
        // a PSRAM the board may not have: the same file, its bring-up the heap's optional region's, which on revisions 0 to
        // 2 it leaves out unless the board builds with the cache bug's fix
        var optional = target.HasHeap ? OptionalPsram(target) : null;
        // with a heap, the Xtensa runtime has the text of floats already (strings need it)
        var xtensa = _xtensa.Startup(target).Files;
        return new RuntimeSources(
        [
            .. xtensa,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(ChipHeaderFileName),
            Source(BootFileName), Source(AppDescFileName), Source(SourceFileName), Source(InterruptsSourceFileName),
            Source(ConsoleSourceFileName), Source(FailuresFileName), Source(ConsoleFileName),
            Source(BusHeaderFileName), Source(UartFileName), Source(I2cFileName), Source(SpiFileName), Source(AdcFileName),
            Source(PwmFileName), Source(PulseCounterFileName), Source(BitstreamFileName), Source(PllFileName),
            Source(I2sFileName),
            .. xtensa.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            .. psram ? new[] { Source(PsramFileName), XtensaRuntime.HeapMemoryHeader } : [],
            .. optional is { } region
                ? new[]
                {
                    Source(PsramFileName),
                    XtensaRuntime.HeapOptionalHeader(region, ("CHIPSHARP_PSRAM_ANY_REVISION", HasCacheFix(target) ? 1 : 0)),
                }
                : [],
            // a program too big for the SRAM: its code and constants mapped from the flash at start-up
            .. CodeInFlashRuntime.IsOn(target) ? [.. EspressifRuntime.CodeInFlash(Rom).Files, Source(FlashFileName)] : Array.Empty<GeneratedFile>(),
        ]);
    }

    /// <summary>
    /// The place in <paramref name="target"/>'s "link.heap" (1 or more) of the PSRAM that some of the board's modules carry
    /// and others do not: a memory region that starts at <see cref="PsramWindow"/>, listed after the first (the
    /// ESP32-DevKitC's: "dram", then "psram": a WROVER has 4 or 8 MB, a WROOM-32 none). The runtime then brings the PSRAM
    /// up when the heap starts (<see cref="PsramFileName"/>'s <c>chipsharp_heap_optional</c>): it joins the heap, as much
    /// of it as the PSRAM has, when it answers, and stays out when it does not, without an error. On revisions 0 to 2 of the
    /// chip it stays out too, unless the board builds with <see cref="PsramCacheFixFlag"/>: a board whose every image
    /// would change with the flag (the DevKitC) takes the PSRAM on revision 3 alone. Null when there is none: a heap in
    /// DRAM, or in a PSRAM listed first, which the board must have (<see cref="HeapInPsram"/>). Stops the build when a
    /// region listed after the first is in the window but does not start there, or is past its 4 MB.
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

            if (region.Origin != PsramWindow || region.Size == 0 || region.Size > PsramWindowSize)
            {
                throw new ChipSharpException($"Target '{target.Name}': 'link.heap' lists \"{names[i]}\", at 0x{region.Origin:x8}, " +
                    $"{region.Size} bytes, in the 4 MB the cache maps the PSRAM at; a PSRAM the heap may take starts at " +
                    $"0x{PsramWindow:x8} and is 4 MB at most, e.g. \"psram\": {{ \"origin\": \"0x3F800000\", \"size\": " +
                    "\"0x400000\" }.");
            }

            return i;
        }

        return null;
    }

    /// <summary><see cref="OptionalPsram"/>, for <c>chipsharp build</c>'s report (<see cref="IOptionalHeapRuntime"/>).</summary>
    public int? OptionalHeapRegion(TargetDescription target) => OptionalPsram(target);

    /// <summary>True when <paramref name="target"/>'s "clang.flags" have <see cref="PsramCacheFixFlag"/>.</summary>
    private static bool HasCacheFix(TargetDescription target) =>
        target.Settings["clang"]?["flags"] is JsonArray flags
        && flags.Any(flag => flag?.GetValueKind() == JsonValueKind.String && (string?)flag == PsramCacheFixFlag);

    /// <summary>
    /// True when <paramref name="target"/>'s heap is in its PSRAM: its "link.heap" names (first, when it lists several: the
    /// ESP32-CAM's heap is its PSRAM and SRAM1) a memory region other than "link.data"'s that starts at
    /// <see cref="PsramWindow"/> (the AI-Thinker ESP32-CAM's "psram"), which the runtime then
    /// brings up and maps before the heap starts (<see cref="PsramFileName"/>). Stops the build when "link.heap" names a
    /// region the ESP32 cannot have its heap in (anywhere else, or past the window's 4 MB), or when the board does not
    /// build with <see cref="PsramCacheFixFlag"/> ("clang.flags"): the code of a heap in PSRAM must keep clear of the
    /// cache bug of revisions 0 to 2, which the ESP32-CAMs' chips may be.
    /// </summary>
    public static bool HeapInPsram(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var name = target.HeapRegions.FirstOrDefault();
        if (name is null || name == target.Setting("link.data") || !target.Memory.TryGetValue(name, out var region))
        {
            return false; // the heap in DRAM, between the variables and the stack (a region that is missing: ChipSettings says so)
        }

        if (region.Origin != PsramWindow || region.Size == 0 || region.Size > PsramWindowSize)
        {
            throw new ChipSharpException($"Target '{target.Name}': 'link.heap' is \"{name}\", at 0x{region.Origin:x8}, " +
                $"{region.Size} bytes; on the ESP32 a heap of its own is in the PSRAM, the 4 MB the cache maps at " +
                $"0x{PsramWindow:x8}: a region that starts there and is 4 MB at most, e.g. \"psram\": {{ \"origin\": " +
                "\"0x3F800000\", \"size\": \"0x400000\" }. Without one the heap is in DRAM (no 'link.heap').");
        }

        var flags = target.Settings["clang"]?["flags"] as JsonArray;
        if (flags is null || !flags.Any(flag => flag?.GetValueKind() == JsonValueKind.String
            && (string?)flag == PsramCacheFixFlag))
        {
            throw new ChipSharpException($"Target '{target.Name}': its heap is in the PSRAM ('link.heap' \"{name}\"), so " +
                $"its 'clang.flags' must have \"{PsramCacheFixFlag}\": ESP32 revisions 0 to 2 can lose a store to the " +
                "PSRAM when an interrupt comes at the wrong time, which code built with it does not do (ESP-IDF's " +
                "CONFIG_SPIRAM_CACHE_WORKAROUND). The list replaces the one it inherits: give all of them.");
        }

        return true;
    }

    /// <summary>
    /// Stops the build unless <paramref name="target"/>'s "clockHz" is <see cref="CrystalHertz"/>: the start-up puts the
    /// CPU on the crystal, whatever started the program (the ROM leaves it there; ESP-IDF's bootloader on the PLL at 80
    /// MHz), and raises it to no PLL frequency (ESP-IDF's rtc_clk_cpu_freq_set_config, with the voltage 240 MHz takes from
    /// the eFuses, is not done).
    /// </summary>
    public static void CheckClock(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("clockHz") ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'clockHz' is missing: the CPU's clock the board runs at, {CrystalHertz} (the crystal).");
        if (text != CrystalHertz.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{text}\"; the esp32 runtime runs the CPU at " +
                $"{CrystalHertz} (the 40 MHz crystal, where its start-up puts it whatever started the program) and raises it " +
                "to no PLL frequency.");
        }
    }

    /// <summary>The Xtensa runtime's level-1 interrupt dispatch (the core's 32 interrupts, the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _xtensa.InterruptEntry(target);

    /// <summary>The Xtensa runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _xtensa.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="BootFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Esp32Runtime), fileName));
}

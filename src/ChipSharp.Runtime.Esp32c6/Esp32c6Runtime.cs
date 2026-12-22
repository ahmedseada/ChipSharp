using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Runtime.Riscv32;

namespace ChipSharp.Runtime.Esp32c6;

/// <summary>
/// The runtime of Espressif ESP32-C6 programs (target "esp32c6" and its boards, e.g. "esp32c6-supermini"): the RISC-V
/// runtime (<see cref="Riscv32Runtime"/>: the reset handler, the trap entry and its dispatch, the vector table of a core
/// in vectored mode, the helpers, float math, the failure stop, and the heap and garbage collector), the peripheral layer
/// it shares with the ESP32-C5 and the ESP32-S3 (<see cref="EspressifRuntime"/>: the start-up, the pins, SYSTIMER's
/// delays, clock and events, the console on the USB Serial/JTAG port, the failures, I2C, SPI and PWM, with this chip's
/// data in <see cref="ChipHeaderFileName"/>), and what is this chip's alone; together they implement the hardware
/// contract (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="BootFileName"/>: <c>chipsharp_chip_boot</c>, the chip's first steps (before .data and .bss): the
/// watchdogs the ROM leaves running stopped (the RTC watchdog, both timer groups', the super watchdog set to feed
/// itself), and mtvec in vectored mode at the vector table (PLIC_MX's lines, not the C5's CLIC).</item>
/// <item><see cref="AppDescFileName"/>: the 256-byte <c>esp_app_desc_t</c> ESP-IDF's bootloader reads from the start of an
/// app image, the first bytes of the program (the target's "link.head"); the ROM ignores it.</item>
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupt sources and pins, as ChipSharp.Chips writes them from Espressif's SVD and chips/esp32c6.json
/// (src/ChipSharp.Chips/Generated); <see cref="ChipHeaderFileName"/> has what the runtime's C files share, and the chip's
/// half of the shared layer: GPIO0-GPIO30 in one bank (the C3's register layout), the CPU lines the interrupts go to and
/// PLIC_MX, the RISC-V core's interrupts off and on, SYSTIMER's clocks in PCR, the buses' clocks and signals.</item>
/// <item>The shared layer's files (<see cref="EspressifRuntime.FileNames"/>).</item>
/// <item>The shared layer's pulse counters on the PCNT and bit streams on the RMT's 2 TX channels
/// (<see cref="EspressifRuntime.PulseCounterFileName"/>, <see cref="EspressifRuntime.BitstreamFileName"/>), which
/// <see cref="EspressifRuntime.PwmFileName"/> compiles in its object.</item>
/// <item><see cref="SourceFileName"/>: the wait for an interrupt on this RISC-V core (the shared layer's esp_sleep).</item>
/// <item><see cref="UartFileName"/>: UART0 (ChipSharp.Hardware's Uart) with a receive buffer, and the uart event.</item>
/// <item><see cref="AdcFileName"/>: the SAR ADC1 (one-shot) and the temperature sensor, as ChipSharp.Hardware's Adc.</item>
/// </list>
/// The program runs from SRAM, where the ROM loads it: the image at flash offset 0x0, every segment in SRAM, its entry
/// <c>chipsharp_reset</c> (targets/chip/esp32c6.json says how and why). The interpreter engine and its live loader are not
/// here: the interpreter is frozen at the chips it has.
/// </summary>
public sealed class Esp32c6Runtime : IArchRuntime, IStorageRuntime, ICanRuntime
{
    /// <summary>The C file with the chip's first steps, chipsharp_chip_boot.</summary>
    public const string BootFileName = "esp32c6_boot.c";

    /// <summary>The C file with the application description (ESP-IDF's esp_app_desc_t) at the start of the image.</summary>
    public const string AppDescFileName = "esp32c6_app_desc.c";

    /// <summary>The chip's registers (ChipSharp.Chips, from Espressif's SVD and chips/esp32c6.json).</summary>
    public const string RegistersFileName = "esp32c6_registers.h";

    /// <summary>The chip's interrupt sources, which the interrupt matrix routes to the CPU's interrupt lines.</summary>
    public const string InterruptsFileName = "esp32c6_interrupts.h";

    /// <summary>The chip's pins: GPIO 0-30, their IO MUX functions, the GPIO port's registers.</summary>
    public const string PinsFileName = "esp32c6_pins.h";

    /// <summary>What the runtime's C files share: the interrupt routing and its helpers.</summary>
    public const string ChipHeaderFileName = "esp32c6_chip.h";

    /// <summary>The C file with the wait for an interrupt on the chip's RISC-V core.</summary>
    public const string SourceFileName = "esp32c6_runtime.c";

    /// <summary>The C file with UART0 (Uart) and the uart event.</summary>
    public const string UartFileName = "esp32c6_uart.c";

    /// <summary>The C file with the SAR ADC1 and the temperature sensor (Adc).</summary>
    public const string AdcFileName = "esp32c6_adc.c";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    private readonly Riscv32Runtime _riscv32 = new();

    public string Name => "esp32c6";

    /// <summary>The ESP32-C6's half of the Espressif layer's TWAI file (Can), for a program that uses it (<see cref="Can"/>).</summary>
    public const string TwaiFileName = "esp32c6_twai.h";

    /// <summary>
    /// The CAN files (<see cref="ICanRuntime"/>), for a program that uses ChipSharp.Hardware.Can: the Espressif layer's
    /// espressif_twai.c (the TWAI controllers, an SJA1000 in PeliCAN mode) with the ESP32-C6's half, <see cref="TwaiFileName"/>,
    /// as espressif_twai_chip.h.
    /// </summary>
    public RuntimeSources Can(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Twai(Source(TwaiFileName));
    }

    /// <summary>
    /// The storage area's files (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage: the
    /// shared layer's espressif_storage.c (the SPI flash after the image, through the ROM's functions) with the ESP32-C6's
    /// ROM (esp32c6/ld/esp32c6.rom.ld).
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Storage(Rom);
    }

    /// <summary>The chip's ROM, as the Espressif layer's storage and code-in-flash files call it (<see cref="Storage"/>).</summary>
    private static EspStorageRom Rom { get; } = new EspStorageRom("ESP32-C6", "esp32c6/ld/esp32c6.rom.ld", ImageOffset: 0x0u,
            EraseSector: 0x40000144u, Write: 0x4000014Cu, Read: 0x40000150u, Unlock: 0x40000154u,
            LegacyData: 0x4087FFECu, ConfigReadMode: 0x4000017Cu);

    /// <summary>
    /// The C6's cache and MMU, for a program whose code runs from the flash (espressif_flash.c): the ROM's L1 cache
    /// functions (esp32c6.rom.ld: Cache_Disable_ICache, Cache_Enable_ICache, Cache_Suspend_ICache, Cache_Resume_ICache,
    /// Cache_Invalidate_ICache_All), EXTMEM_L1_CACHE_CTRL's SHUT_IBUS and SHUT_DBUS (0x600c8004), the MMU's 256 entries
    /// written through SPI0's MMU_ITEM_INDEX and MMU_ITEM_CONTENT (bit 9 a valid one; ext_mem_defs.h), its page size in
    /// MMU_POWER_CTRL (bits 3-4, 0 for 64 KB), the one window's 16 MB.
    /// </summary>
    private const string FlashRomDefines = """
        #define ESP_FLASH_CACHE_DISABLE 0x40000690u
        #define ESP_FLASH_CACHE_ENABLE 0x40000694u
        #define ESP_FLASH_CACHE_SUSPEND 0x40000698u
        #define ESP_FLASH_CACHE_RESUME 0x4000069cu
        #define ESP_FLASH_CACHE_INVALIDATE 0x4000064cu
        #define ESP_FLASH_BUS 0x600c8004u
        #define ESP_FLASH_BUS_SHUT 0x3u
        #define ESP_FLASH_MMU_INDEX 0x60002380u
        #define ESP_FLASH_MMU_CONTENT 0x6000237cu
        #define ESP_FLASH_MMU_PAGE_SIZE 0x60002384u
        #define ESP_FLASH_MMU_PAGE_SIZE_MASK 0x18u
        #define ESP_FLASH_MMU_ENTRIES 256u
        #define ESP_FLASH_MMU_VALID 0x200u
        #define ESP_FLASH_MMU_INVALID 0x0u
        #define ESP_FLASH_WINDOW_MASK 0xffffffu
        """;

    /// <summary>
    /// The RISC-V start-up and helpers (with the heap, for a target with one), the chip's first steps and its registers, the
    /// shared Espressif layer (start-up, pins, time, the events' functions, the console, the failures) with the chip's data,
    /// the text of floats, UART0, the buses, the ADC and PWM (the linker leaves out of a program what it does not use).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckClock(target);
        // with a heap, the RISC-V runtime has the text of floats already (strings need it)
        var riscv32 = _riscv32.Startup(target).Files;
        return new RuntimeSources(
        [
            .. riscv32,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(ChipHeaderFileName),
            .. EspressifRuntime.Sources(ChipHeaderFileName),
            Source(BootFileName), Source(AppDescFileName), Source(SourceFileName), Source(UartFileName), Source(ConsoleFileName),
            EspressifRuntime.Source(EspressifRuntime.I2cFileName), EspressifRuntime.Source(EspressifRuntime.SpiFileName),
            Source(AdcFileName), EspressifRuntime.Source(EspressifRuntime.PwmFileName),
            EspressifRuntime.Source(EspressifRuntime.PulseCounterFileName),
            EspressifRuntime.Source(EspressifRuntime.BitstreamFileName),
            .. riscv32.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            // a program too big for the SRAM: its code and constants mapped from the flash at start-up
            .. EspressifRuntime.RiscvCodeInFlash(target, Rom, FlashRomDefines),
        ]);
    }

    /// <summary>
    /// The vector table of mtvec's vectored mode (the riscv32 runtime's, 32 entries, each the trap entry), then the trap
    /// entry and its dispatch (the CPU's 32 interrupt lines, the target's "vectors").
    /// </summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _riscv32.VectoredInterruptEntry(target);

    /// <summary>The RISC-V runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _riscv32.Atomics(target);

    /// <summary>The crystal's frequency, the CPU's clock as the ROM leaves it: the one "clockHz" the runtime takes.</summary>
    public const long CrystalHertz = 40_000_000;

    /// <summary>The CPU frequency of the PLL (160 MHz), which a board's "clockHz" may not ask for (yet).</summary>
    public const long PllHertz = 160_000_000;

    /// <summary>
    /// Stops the build unless <paramref name="target"/>'s "clockHz" is <see cref="CrystalHertz"/>: the runtime leaves the
    /// CPU's clock as it finds it (the crystal after the ROM; 80 MHz after ESP-IDF's bootloader) and raises it to no PLL
    /// frequency. ESP-IDF raises the CPU to 160 MHz only after pmu_init (components/esp_hw_support/port/esp32c6/pmu_init.c,
    /// from esp_rtc_init, before esp_clk_init switches the clock): the PMU's power states and the regulators' voltages. The
    /// runtime does none of that, so <see cref="PllHertz"/> is refused until that sequence is tried on a board.
    /// </summary>
    public static void CheckClock(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("clockHz") ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'clockHz' is missing: the CPU's clock the board runs at, {CrystalHertz} (the crystal, as " +
            "the ROM leaves it).");
        if (text == PllHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' {PllHertz} (the CPU on the PLL) is not supported " +
                "until it is tried on a board: ESP-IDF raises the CPU above its bootloader's 80 MHz only after pmu_init has set up " +
                "the chip's power management (esp_hw_support's port/esp32c6/pmu_init.c), which the esp32c6 runtime does not do. " +
                $"Use \"clockHz\": {CrystalHertz} (the crystal, as the ROM leaves it).");
        }

        if (text != CrystalHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{text}\"; the esp32c6 runtime runs the CPU at " +
                $"{CrystalHertz} (the crystal, as the ROM leaves it) and does not change its clock.");
        }
    }

    /// <summary>One of this runtime's source files by name, e.g. <see cref="BootFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Esp32c6Runtime), fileName));
}

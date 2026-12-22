using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Espressif;
using ChipSharp.Runtime.Riscv32;

namespace ChipSharp.Runtime.Esp32c3;

/// <summary>
/// The runtime of Espressif ESP32-C3 programs (target "esp32c3" and its boards, e.g. "esp32c3-supermini"): the RISC-V
/// runtime (<see cref="Riscv32Runtime"/>: the reset handler, the trap entry and its dispatch, the vector table of a core
/// in vectored mode, the helpers, float math, the failure stop, and the heap and garbage collector), the peripheral layer
/// it shares with the ESP32-C5, the ESP32-S3 and the ESP32-C6 (<see cref="EspressifRuntime"/>: the start-up, the pins,
/// SYSTIMER's delays, clock and events, the console, the failures, I2C, SPI and PWM, with this chip's data in
/// <see cref="ChipHeaderFileName"/>), and what is this chip's alone; together they implement the hardware contract
/// (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="BootFileName"/>: <c>chipsharp_chip_boot</c>, the chip's first steps (before .data and .bss): the
/// watchdogs the ROM leaves running stopped (the RTC watchdog, both timer groups', the super watchdog set to feed
/// itself), the CPU on the 40 MHz crystal, undivided, and mtvec in vectored mode at the vector table (INTC's lines).</item>
/// <item><see cref="AppDescFileName"/>: the 256-byte <c>esp_app_desc_t</c> that opens the image's lowest-addressed segment
/// (the target's "link.head", first in DRAM), which makes the image an app ESP-IDF's bootloader starts; the ROM ignores it.</item>
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupt sources and pins, as ChipSharp.Chips writes them from Espressif's SVD and chips/esp32c3.json
/// (src/ChipSharp.Chips/Generated); <see cref="ChipHeaderFileName"/> has what the runtime's C files share, and the chip's
/// half of the shared layer: GPIO0-GPIO21 in one bank (the C6's register layout), the CPU lines the interrupts go to and
/// INTC (no mie: the C3's core has none to set), the RISC-V core's interrupts off and on, the peripherals' clocks in
/// SYSTEM (the S3's way), the buses' clocks and signals.</item>
/// <item><see cref="ConfigFileName"/>: written for the target (<see cref="ConfigHeader"/>): where the console is, the
/// target's <see cref="ConsolePortSetting"/>.</item>
/// <item>The shared layer's files (<see cref="EspressifRuntime.FileNames"/>).</item>
/// <item>The shared layer's bit streams on the RMT's 2 TX channels (<see cref="EspressifRuntime.BitstreamFileName"/>),
/// which <see cref="EspressifRuntime.PwmFileName"/> compiles in its object.</item>
/// <item><see cref="SourceFileName"/>: the wait for an interrupt on this RISC-V core (the shared layer's esp_sleep).</item>
/// <item><see cref="UartFileName"/>: UART0 (ChipSharp.Hardware's Uart) with a receive buffer, and the uart event.</item>
/// <item><see cref="ConsoleUartFileName"/>: the console on UART0, for a target whose <see cref="ConsolePortSetting"/> is
/// <see cref="ConsoleOnUart0"/> (and only then).</item>
/// <item><see cref="AdcFileName"/>: the SAR ADC1 (one-shot) and the temperature sensor, as ChipSharp.Hardware's Adc.</item>
/// </list>
/// The program runs from SRAM1, where the ROM loads it: the image at flash offset 0x0, its code at the instruction bus's
/// addresses and the rest at the data bus's, its entry <c>chipsharp_reset</c> (targets/chip/esp32c3.json says how and
/// why). The interpreter engine and its live loader are not here: the interpreter is frozen at the chips it has.
/// </summary>
public sealed class Esp32c3Runtime : IArchRuntime, IStorageRuntime, ICanRuntime
{
    /// <summary>The C file with the chip's first steps, chipsharp_chip_boot.</summary>
    public const string BootFileName = "esp32c3_boot.c";

    /// <summary>The C file with the application description (ESP-IDF's esp_app_desc_t) at the start of the image.</summary>
    public const string AppDescFileName = "esp32c3_app_desc.c";

    /// <summary>The chip's registers (ChipSharp.Chips, from Espressif's SVD and chips/esp32c3.json).</summary>
    public const string RegistersFileName = "esp32c3_registers.h";

    /// <summary>The chip's interrupt sources, which the interrupt matrix routes to the CPU's interrupt lines.</summary>
    public const string InterruptsFileName = "esp32c3_interrupts.h";

    /// <summary>The chip's pins: GPIO 0-21, their IO MUX functions, the GPIO port's registers.</summary>
    public const string PinsFileName = "esp32c3_pins.h";

    /// <summary>What the runtime's C files share: the interrupt routing and its helpers.</summary>
    public const string ChipHeaderFileName = "esp32c3_chip.h";

    /// <summary>The header with the target's settings the runtime's C takes, which <see cref="ConfigHeader"/> writes.</summary>
    public const string ConfigFileName = "esp32c3_config.h";

    /// <summary>The C file with the wait for an interrupt on the chip's RISC-V core.</summary>
    public const string SourceFileName = "esp32c3_runtime.c";

    /// <summary>The C file with UART0 (Uart) and the uart event.</summary>
    public const string UartFileName = "esp32c3_uart.c";

    /// <summary>The C file with the console on UART0, for a target whose console is there.</summary>
    public const string ConsoleUartFileName = "esp32c3_console.c";

    /// <summary>The C file with the SAR ADC1 and the temperature sensor (Adc).</summary>
    public const string AdcFileName = "esp32c3_adc.c";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>
    /// The target setting that says where the console is: <see cref="ConsoleOnUsb"/> (the default, the chip's USB
    /// Serial/JTAG port) or <see cref="ConsoleOnUart0"/>.
    /// </summary>
    public const string ConsolePortSetting = "consolePort";

    /// <summary>The console on the USB Serial/JTAG controller (GPIO18 D-, GPIO19 D+): the SuperMini's USB-C port.</summary>
    public const string ConsoleOnUsb = "usb";

    /// <summary>
    /// The console on UART0 alone (GPIO21 TX, GPIO20 RX, 115200 baud), which the program's Uart port 0 then shares: for a
    /// USB-to-UART adapter on those pins, and for Espressif's QEMU, whose USB Serial/JTAG controller is a stub.
    /// </summary>
    public const string ConsoleOnUart0 = "uart0";

    private readonly Riscv32Runtime _riscv32 = new();

    public string Name => "esp32c3";

    /// <summary>The ESP32-C3's half of the Espressif layer's TWAI file (Can), for a program that uses it (<see cref="Can"/>).</summary>
    public const string TwaiFileName = "esp32c3_twai.h";

    /// <summary>
    /// The CAN files (<see cref="ICanRuntime"/>), for a program that uses ChipSharp.Hardware.Can: the Espressif layer's
    /// espressif_twai.c (the TWAI controller, an SJA1000 in PeliCAN mode) with the ESP32-C3's half, <see cref="TwaiFileName"/>,
    /// as espressif_twai_chip.h.
    /// </summary>
    public RuntimeSources Can(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Twai(Source(TwaiFileName));
    }

    /// <summary>
    /// The storage area's files (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage: the
    /// shared layer's espressif_storage.c (the SPI flash after the image, through the ROM's functions) with the ESP32-C3's
    /// ROM (esp32c3/ld/esp32c3.rom.ld).
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return EspressifRuntime.Storage(Rom);
    }

    /// <summary>The ESP32-C3's ROM, as the Espressif layer's storage and code-in-flash files call it (<see cref="Storage"/>).</summary>
    private static EspStorageRom Rom { get; } = new("ESP32-C3", "esp32c3/ld/esp32c3.rom.ld", ImageOffset: 0x0u,
        EraseSector: 0x40000128u, Write: 0x4000012Cu, Read: 0x40000130u, Unlock: 0x40000140u,
        LegacyData: 0x3FCDFFF0u, ConfigReadMode: 0x40000154u);

    /// <summary>
    /// The C3's cache and MMU, for a program whose code runs from the flash (espressif_flash.c): the ROM's ICache
    /// functions (esp32c3.rom.ld: Cache_Disable_ICache, Cache_Enable_ICache, Cache_Suspend_ICache, Cache_Resume_ICache,
    /// Cache_Invalidate_ICache_All), EXTMEM_ICACHE_CTRL1's SHUT_IBUS and SHUT_DBUS, the MMU's 128 entries at
    /// 0x600c5000 (bit 8 an invalid one; ext_mem_defs.h), the window's 8 MB, and SPI0's and SPI1's CTRL with FDUMMY_OUT,
    /// Q_POL and D_POL (bootloader_flash_set_dummy_out).
    /// </summary>
    private const string FlashRomDefines = """
        #define ESP_FLASH_CACHE_DISABLE 0x4000051cu
        #define ESP_FLASH_CACHE_ENABLE 0x40000520u
        #define ESP_FLASH_CACHE_SUSPEND 0x40000524u
        #define ESP_FLASH_CACHE_RESUME 0x40000528u
        #define ESP_FLASH_CACHE_INVALIDATE 0x400004d8u
        #define ESP_FLASH_BUS 0x600c4004u
        #define ESP_FLASH_BUS_SHUT 0x3u
        #define ESP_FLASH_MMU_TABLE 0x600c5000u
        #define ESP_FLASH_MMU_ENTRIES 128u
        #define ESP_FLASH_MMU_VALID 0x0u
        #define ESP_FLASH_MMU_INVALID 0x100u
        #define ESP_FLASH_WINDOW_MASK 0x7fffffu
        #define ESP_FLASH_SPI0_CTRL 0x60003008u
        #define ESP_FLASH_SPI1_CTRL 0x60002008u
        #define ESP_FLASH_DUMMY_OUT 0x000c0008u
        """;

    /// <summary>
    /// The RISC-V start-up and helpers (with the heap, for a target with one), the chip's first steps, its headers and its
    /// settings, the shared Espressif layer (start-up, pins, time, the events' functions, the console, the failures) with
    /// the chip's data, the text of floats, UART0 (and the console on it, when the target puts it there), the buses, the
    /// ADC and PWM (the linker leaves out of a program what it does not use).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckClock(target);
        var onUart0 = ConsolePort(target) == ConsoleOnUart0;
        // with a heap, the RISC-V runtime has the text of floats already (strings need it)
        var riscv32 = _riscv32.Startup(target).Files;
        return new RuntimeSources(
        [
            .. riscv32,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), ConfigHeader(target),
            Source(ChipHeaderFileName),
            .. EspressifRuntime.Sources(ChipHeaderFileName),
            Source(BootFileName), Source(AppDescFileName), Source(SourceFileName), Source(UartFileName),
            .. onUart0 ? [Source(ConsoleUartFileName)] : Array.Empty<GeneratedFile>(),
            Source(ConsoleFileName),
            EspressifRuntime.Source(EspressifRuntime.I2cFileName), EspressifRuntime.Source(EspressifRuntime.SpiFileName),
            Source(AdcFileName), EspressifRuntime.Source(EspressifRuntime.PwmFileName),
            EspressifRuntime.Source(EspressifRuntime.BitstreamFileName),
            .. riscv32.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            // a program too big for the SRAM: its code and constants mapped from the flash at start-up
            .. EspressifRuntime.RiscvCodeInFlash(target, Rom, FlashRomDefines),
        ]);
    }

    /// <summary>
    /// The vector table of mtvec's vectored mode (the riscv32 runtime's, 32 entries, each the trap entry), then the trap
    /// entry and its dispatch (the CPU's 32 interrupt lines, the target's "vectors"): the C6's.
    /// </summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _riscv32.VectoredInterruptEntry(target);

    /// <summary>The RISC-V runtime's: nothing (the C3 has no A: ChipSharp's few atomic steps turn interrupts off).</summary>
    public RuntimeSources Atomics(TargetDescription target) => _riscv32.Atomics(target);

    /// <summary>
    /// Where the target puts the console: its <see cref="ConsolePortSetting"/>, <see cref="ConsoleOnUsb"/> when it does
    /// not say.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is neither "usb" nor "uart0".</exception>
    public static string ConsolePort(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var port = target.Setting(ConsolePortSetting) ?? ConsoleOnUsb;
        return port is ConsoleOnUsb or ConsoleOnUart0
            ? port
            : throw new ChipSharpException($"Target '{target.Name}': '{ConsolePortSetting}' is \"{port}\"; the ESP32-C3's " +
                $"console is on \"{ConsoleOnUsb}\" (the USB Serial/JTAG port, GPIO18 and GPIO19) or \"{ConsoleOnUart0}\" " +
                "(UART0, GPIO21 TX and GPIO20 RX, at 115200 baud).");
    }

    /// <summary>
    /// <see cref="ConfigFileName"/> for <paramref name="target"/>: C3_CONSOLE_UART0, 1 when its console is on UART0
    /// (<see cref="ConsolePort"/>), else 0, which esp32c3_chip.h turns into the shared layer's ESP_CONSOLE_UART and
    /// ESP_CONSOLE_USB.
    /// </summary>
    public static GeneratedFile ConfigHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var port = ConsolePort(target);
        var onUart0 = port == ConsoleOnUart0;
        var where = onUart0
            ? "UART0 (GPIO21 TX, GPIO20 RX, 115200 baud), esp32c3_console.c"
            : "the USB Serial/JTAG port (GPIO18 D-, GPIO19 D+)";
        return new GeneratedFile(ConfigFileName, $$"""
            // ChipSharp runtime for the Espressif ESP32-C3: the settings of target '{{target.Name}}' the runtime's C takes,
            // written by the esp32c3 runtime (Esp32c3Runtime.ConfigHeader).
            #ifndef ESP32C3_CONFIG_H
            #define ESP32C3_CONFIG_H

            // "{{ConsolePortSetting}}": "{{port}}": the console on {{where}}
            #define C3_CONSOLE_UART0 {{(onUart0 ? 1 : 0)}}

            #endif

            """.ReplaceLineEndings("\n"));
    }

    /// <summary>The crystal's frequency, the CPU's clock the start-up sets: the one "clockHz" the runtime takes.</summary>
    public const long CrystalHertz = 40_000_000;

    /// <summary>
    /// Stops the build unless <paramref name="target"/>'s "clockHz" is <see cref="CrystalHertz"/>: the start-up puts the
    /// CPU on the crystal, undivided (where the ROM leaves it; ESP-IDF's bootloader leaves it on the PLL), and raises it to
    /// no PLL frequency, which takes ESP-IDF's rtc_clk_cpu_freq_set_config (the BBPLL enabled and configured over the
    /// analog I2C, then the CPU's source: esp_hw_support's port/esp32c3/rtc_clk.c), not tried on a board. Its time does
    /// not depend on the CPU's clock (SYSTIMER counts from the crystal).
    /// </summary>
    public static void CheckClock(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("clockHz") ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'clockHz' is missing: the CPU's clock the board runs at, {CrystalHertz} (the crystal, " +
            "as the start-up sets it).");
        if (text != CrystalHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{text}\"; the esp32c3 runtime runs the CPU " +
                $"at {CrystalHertz} (the crystal, undivided, as its start-up sets it) and raises it to no PLL frequency: " +
                "ESP-IDF's switch to the PLL (esp_hw_support's port/esp32c3/rtc_clk.c, rtc_clk_cpu_freq_set_config) is not " +
                "done yet.");
        }
    }

    /// <summary>One of this runtime's source files by name, e.g. <see cref="BootFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Esp32c3Runtime), fileName));
}

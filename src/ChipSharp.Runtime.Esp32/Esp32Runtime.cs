using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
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
/// <see cref="AdcFileName"/> (<c>Adc</c> on the SAR ADCs' RTC controllers), <see cref="PwmFileName"/> (<c>Pwm</c> on the
/// LEDC's 16 channels) and <see cref="PulseCounterFileName"/> (<c>PulseCounter</c> on the PCNT's 8 units).</item>
/// </list>
/// The program runs from IRAM and DRAM, where the ROM loads it: the image at flash offset 0x1000, every segment loaded where
/// it runs, its entry <c>chipsharp_reset</c> (targets/chip/esp32.json says how and why); behind ESP-IDF's bootloader the
/// same image as an app at 0x10000. The linker leaves out of a program what it does not use.
/// </summary>
public sealed class Esp32Runtime : IArchRuntime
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

    /// <summary>The C file with the analog inputs (ADC1, ADC2).</summary>
    public const string AdcFileName = "esp32_adc.c";

    /// <summary>The C file with the PWM outputs (the LEDC).</summary>
    public const string PwmFileName = "esp32_pwm.c";

    /// <summary>The pulse counters (the PCNT), which <see cref="PwmFileName"/> includes: compiled in its object.</summary>
    public const string PulseCounterFileName = "esp32_pulse_counter.h";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The crystal's frequency (the DevKitC's), the CPU's and APB's clock once the start-up has put them on it.</summary>
    public const long CrystalHertz = 40_000_000;

    private readonly XtensaRuntime _xtensa = new();

    public string Name => "esp32";

    /// <summary>
    /// The Xtensa start-up and helpers (with the heap, for a target with one), the chip's first steps and its headers, its
    /// own start-up and runtime functions, the events', the console, the text of floats, the failures and the peripherals (the linker
    /// leaves out of a program what it does not use; the runtime's own interrupt handlers, which the dispatch names, are
    /// a few instructions each).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckClock(target);
        // with a heap, the Xtensa runtime has the text of floats already (strings need it)
        var xtensa = _xtensa.Startup(target).Files;
        return new RuntimeSources(
        [
            .. xtensa,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(ChipHeaderFileName),
            Source(BootFileName), Source(AppDescFileName), Source(SourceFileName), Source(InterruptsSourceFileName),
            Source(ConsoleSourceFileName), Source(FailuresFileName), Source(ConsoleFileName),
            Source(BusHeaderFileName), Source(UartFileName), Source(I2cFileName), Source(SpiFileName), Source(AdcFileName),
            Source(PwmFileName), Source(PulseCounterFileName),
            .. xtensa.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
        ]);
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

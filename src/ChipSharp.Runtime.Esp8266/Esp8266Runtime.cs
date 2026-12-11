using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Xtensa;

namespace ChipSharp.Runtime.Esp8266;

/// <summary>
/// The runtime of Espressif ESP8266 programs (target "esp8266" and its boards, e.g. "d1-mini"): the xtensa-call0 runtime
/// (<see cref="XtensaCall0Runtime"/>: the reset handler, the vectors and the level-1 interrupt and exception entry and its
/// dispatch, the helpers a core without DIV32, MUL32_HIGH and FPU needs, float math, the failure stop, the heap and garbage
/// collector) plus what this chip needs, which implements the hardware contract
/// (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="BootFileName"/>: <c>chipsharp_chip_boot</c>, in IRAM, the chip's first steps (before the variables and
/// before any code in the flash): the watchdog the ROM leaves running stopped, the CPU at the bus's clock, the flash cache
/// on (the ROM's Cache_Read_Enable).</item>
/// <item><see cref="ChipHeaderFileName"/>: the registers the runtime uses, by hand from Espressif's SDKs' headers (there is
/// no SVD of the ESP8266), the CPU interrupts, and the helpers the runtime's C files share.</item>
/// <item><see cref="SourceFileName"/>: chip start-up (UART0 at 115200 baud at the bus's 52 MHz, CCOUNT from 0) and the
/// runtime functions programs call: <c>ChipSharp_Runtime_Pin*</c> (GPIO0-5, 9, 10, 12-15, and 16 through the RTC),
/// <c>ChipSharp_Runtime_Delay*</c> and <c>ChipSharp_Runtime_Clock*</c> (CCOUNT made 64 bits, CCOMPARE0's interrupt),
/// <c>ChipSharp_Runtime_Register*</c>.</item>
/// <item><see cref="EventsFileName"/>: the timer event (at the count's times, through CCOMPARE0) and the pin event (the
/// GPIO's edge interrupts), and the functions that clear them, which the target's "interrupts" table names.</item>
/// <item><see cref="ConsoleFileName"/>: the console and <c>Uart</c> port 0 on UART0, the D1 Mini's CH340 bridge, and the
/// uart event.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="PwmFileName"/>: I2C and SPI bus 0 and PWM, in
/// software (the ESP8266EX datasheet's are), the PWM on FRC1's interrupt.</item>
/// <item><see cref="FailuresFileName"/>: what the program does where .NET would throw, said on the console (the ESP32
/// runtime's file, chip-free C).</item>
/// </list>
/// The ROM loads the image's IRAM and DRAM segments from flash offset 0; the code runs from the flash through the cache,
/// from flash offset 0x10000 (targets/chip/esp8266.json says how and why). No analog input: the ESP8266's ADC is read only
/// through Espressif's closed PHY library. A program that uses ChipSharp.Hardware.Storage also gets
/// <see cref="StorageFileName"/> (<see cref="Storage"/>). Not yet tried on a real board.
/// </summary>
public sealed class Esp8266Runtime : IArchRuntime, IStorageRuntime
{
    /// <summary>The C file with the storage area in the SPI flash (Storage), for a program that uses it.</summary>
    public const string StorageFileName = "esp8266_storage.c";

    /// <summary>The assembly file with the chip's first steps, chipsharp_chip_boot.</summary>
    public const string BootFileName = "esp8266_boot.S";

    /// <summary>What the runtime's C files share: the registers, the CPU interrupts, the helpers.</summary>
    public const string ChipHeaderFileName = "esp8266_chip.h";

    /// <summary>The C file with the chip's start-up and the pins, delays, clock and registers.</summary>
    public const string SourceFileName = "esp8266_runtime.c";

    /// <summary>The C file with the events of <c>[Interrupt]</c> methods: the timer and pin changes.</summary>
    public const string EventsFileName = "esp8266_events.c";

    /// <summary>The C file with the console and the serial port on UART0, Console.Read, and the uart event.</summary>
    public const string ConsoleFileName = "esp8266_console.c";

    /// <summary>The C file with I2C bus 0, in software.</summary>
    public const string I2cFileName = "esp8266_i2c.c";

    /// <summary>The C file with SPI bus 0, in software.</summary>
    public const string SpiFileName = "esp8266_spi.c";

    /// <summary>The C file with the PWM outputs, in software on FRC1's interrupt.</summary>
    public const string PwmFileName = "esp8266_pwm.c";

    /// <summary>The C file with what the program does where .NET would throw, said on the console (the ESP32 runtime's).</summary>
    public const string FailuresFileName = "esp32_failures.c";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleTextFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>
    /// The CPU's and the bus's clock the runtime counts at: twice the D1 Mini's 26 MHz crystal, as the ROM leaves them (the
    /// SDKs' 80 MHz comes from the PHY's closed calibration, which ChipSharp does not have).
    /// </summary>
    public const long ClockHertz = 52_000_000;

    private readonly XtensaCall0Runtime _xtensa = new();

    public string Name => "esp8266";

    /// <summary>
    /// The xtensa-call0 start-up and helpers (with the heap, for a target with one), the chip's first steps and header, its
    /// own start-up and runtime functions, the events', the console, the buses, PWM, the text of floats and the failures (the
    /// linker leaves out of a program what it does not use).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CheckClock(target);
        // with a heap, the call0 runtime has the text of floats already (strings need it)
        var xtensa = _xtensa.Startup(target).Files;
        return new RuntimeSources(
        [
            .. xtensa,
            Source(ChipHeaderFileName), Source(BootFileName), Source(SourceFileName), Source(EventsFileName),
            Source(ConsoleFileName), Source(I2cFileName), Source(SpiFileName), Source(PwmFileName), Source(FailuresFileName),
            Source(ConsoleTextFileName),
            .. xtensa.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
        ]);
    }

    /// <summary>
    /// Stops the build unless <paramref name="target"/>'s "clockHz" is <see cref="ClockHertz"/>: the runtime counts time in
    /// the CPU's cycles at the clock the ROM leaves, and sets the PLL to no other frequency.
    /// </summary>
    public static void CheckClock(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var text = target.Setting("clockHz") ?? throw new ChipSharpException(
            $"Target '{target.Name}': 'clockHz' is missing: the CPU's clock the board runs at, {ClockHertz} (twice its 26 MHz crystal, as the ROM leaves it).");
        if (text != ClockHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{text}\"; the esp8266 runtime runs the CPU at " +
                $"{ClockHertz} (twice the 26 MHz crystal, where the ROM leaves it): the 80 and 160 MHz of Espressif's SDKs come " +
                "from the PHY library's closed PLL calibration, which ChipSharp does not have.");
        }
    }

    /// <summary>
    /// The storage area's file (<see cref="IStorageRuntime"/>), for a program that uses ChipSharp.Hardware.Storage:
    /// <see cref="StorageFileName"/>, the SPI flash after the program's code to the end of the flash, through the ROM's
    /// SPIRead, SPIWrite and SPIEraseSector, called from IRAM with the interrupts masked and the flash's cache off.
    /// </summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(StorageFileName)]);
    }

    /// <summary>The xtensa-call0 runtime's level-1 interrupt dispatch (the core's 15 interrupts, the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _xtensa.InterruptEntry(target);

    /// <summary>The xtensa-call0 runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _xtensa.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="BootFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Esp8266Runtime), fileName));
}

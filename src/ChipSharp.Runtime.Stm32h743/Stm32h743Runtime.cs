using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;

namespace ChipSharp.Runtime.Stm32h743;

/// <summary>
/// The runtime of STM32H743 programs (target "stm32h743vi" and its boards, e.g. "weact-h743"): the ARMv7-M runtime
/// (<see cref="ArmV7MRuntime"/>: the reset handler, the FPU on, the vector table, SysTick's microseconds and on them the
/// delays, the clock and the timer event, the helpers, the failures and their messages, the heap) plus what this chip
/// needs, which implements the rest of the hardware contract (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupts and pins, as ChipSharp.Chips writes them from ST's SVD and chips/stm32h743vi.json
/// (src/ChipSharp.Chips/Generated); <see cref="ChipHeaderFileName"/> has what the runtime's C files share.</item>
/// <item><see cref="SourceFileName"/>: start-up (the supply from the LDO, voltage scale 1, the clock from the 25 MHz
/// crystal through PLL1 at 400 MHz, the flash's wait states, the I-cache, SysTick, TIM5), the base's alarm on TIM5's
/// compare, and what runs before the program stops.</item>
/// <item><see cref="PinsSourceFileName"/>: <c>ChipSharp_Runtime_Pin*</c> by port * 16 + bit (PA0-PE15, PH0-PH1; PA13 and
/// PA14, the debug port, and PH0 and PH1, the crystal, are left alone), the pulls up and down, and the pin event on EXTI's
/// lines 0-15.</item>
/// <item><see cref="UsartFileName"/>: USART1 on PA9 and PA10 as the console (Console.Write, Console.Read, the failure
/// messages), ChipSharp.Hardware's Uart port 0 with a 64-byte receive buffer, and the uart event;
/// <see cref="ConsoleFileName"/> makes the text, shared with the other runtimes.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="AdcFileName"/> and <see cref="PwmFileName"/>:
/// ChipSharp.Hardware's I2c, Spi (two buses), Adc (ADC1's inputs and ADC3's temperature sensor) and Dac (DAC1's OUT1
/// and OUT2, in the Adc's file), and Pwm.</item>
/// <item>For a board whose "consolePort" is "usb" (<see cref="ConsoleOnUsb"/>: the board "weact-h743-usb"), and only
/// then, the console on the chip's own USB port (OTG_HS2 with its full-speed PHY, PA11 and PA12), a CDC serial port:
/// <see cref="UsbFileName"/>, <see cref="UsbConsoleHeaderFileName"/>, and the shared USB files (<see cref="UsbCdcConsole"/>:
/// the CDC function and the DWC2 core's driver, the STM32F411's too); USART1 is then Uart's port 0 alone. Not yet tried
/// on a real board.</item>
/// </list>
/// targets/chip/stm32h743vi.json says what the chip is and why the start-up is as it is; docs/targets/h743.md has the
/// rest, and docs/targets/bluepill.md the ARMv7-M base's design.
/// </summary>
public sealed class Stm32h743Runtime : IArchRuntime, IStorageRuntime, IExternalFlashRuntime, IUsbClassRuntime, ISdBusRuntime, ICanRuntime
{
    /// <summary>The chip's registers (ChipSharp.Chips, from ST's SVD and chips/stm32h743vi.json).</summary>
    public const string RegistersFileName = "stm32h743vi_registers.h";

    /// <summary>The chip's interrupts: the NVIC's IRQ numbers.</summary>
    public const string InterruptsFileName = "stm32h743vi_interrupts.h";

    /// <summary>The chip's pins: PA0-PE15, PH0-PH1, their ports' registers.</summary>
    public const string PinsFileName = "stm32h743vi_pins.h";

    /// <summary>What the runtime's C files share: the clocks, the ports' registers by pin, the events' entries.</summary>
    public const string ChipHeaderFileName = "stm32h743_chip.h";

    /// <summary>The C file with the start-up, the alarm on TIM5 and the program's end.</summary>
    public const string SourceFileName = "stm32h743_runtime.c";

    /// <summary>The C file with the pins, their pulls and the pin event.</summary>
    public const string PinsSourceFileName = "stm32h743_pins.c";

    /// <summary>The C file with USART1: the console both ways, Uart and the uart event.</summary>
    public const string UsartFileName = "stm32h743_usart.c";

    /// <summary>The C file with I2C1, ChipSharp.Hardware's I2C bus 0.</summary>
    public const string I2cFileName = "stm32h743_i2c.c";

    /// <summary>The C file with SPI1 and SPI4, ChipSharp.Hardware's SPI buses 0 and 1.</summary>
    public const string SpiFileName = "stm32h743_spi.c";

    /// <summary>The C file with ADC1's analog inputs, ADC3's temperature sensor and DAC1's analog outputs.</summary>
    public const string AdcFileName = "stm32h743_adc.c";

    /// <summary>The C file with the PWM outputs.</summary>
    public const string PwmFileName = "stm32h743_pwm.c";

    /// <summary>
    /// The C file with the console on the USB port (the USB supply, PLL3's 48 MHz, the core's clock, pins, PHY and
    /// interrupt, the shared DWC2 driver's start, the restart of the 1200-baud touch, the console's functions, the
    /// program's end), for a board whose console is there.
    /// </summary>
    public const string UsbFileName = "stm32h743_usb.c";

    /// <summary>The header that tells the runtime's other files the console is on the USB port (only in such a build).</summary>
    public const string UsbConsoleHeaderFileName = "stm32h743_usb_console.h";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The system clock the start-up sets: PLL1's P output, 400 MHz from the 25 MHz crystal, at voltage scale 1.</summary>
    public const long ClockHertz = 400_000_000;

    private readonly ArmV7MRuntime _armv7m = new();

    public string Name => "stm32h743";

    /// <summary>
    /// The C file of the storage area (ChipSharp.Hardware.Storage): the flash after the program, 128 KB sectors in either bank, written a 32-byte flash word at a time; only a program that uses Storage has it.
    /// </summary>
    public const string StorageFileName = "stm32h743_storage.c";

    /// <summary>The storage area's file (<see cref="IStorageRuntime"/>), for a program that uses Storage.</summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(StorageFileName)]);
    }

    /// <summary>
    /// The USB classes' files (<see cref="IUsbClassRuntime"/>), for a program that uses UsbKeyboard, UsbMidi or
    /// another of them on a board whose console is the USB port.
    /// </summary>
    public RuntimeSources UsbClasses(TargetDescription target, UsbClassSet classes) => UsbClassDevice.Sources(target, classes);

    /// <summary>
    /// The C file of the board's external flash (ChipSharp.Hardware.ExternalFlash): QUADSPI bank 1 on PB2, PB6, PD11-PD13
    /// and PE2, the flash mapped at 0x90000000, written and erased in indirect mode; only a program that uses
    /// ExternalFlash has it.
    /// </summary>
    public const string ExternalFlashFileName = "stm32h743_external_flash.c";

    /// <summary>The external flash's file (<see cref="IExternalFlashRuntime"/>), for a program that uses ExternalFlash.</summary>
    public RuntimeSources ExternalFlash(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(ExternalFlashFileName)]);
    }

    /// <summary>
    /// The C file of the SD bus (ChipSharp.Hardware.SdBus): SDMMC1 on PC12, PD2 and PC8 to PC11, the WeAct board's microSD
    /// slot, its blocks through the FIFO; only a program that uses SdBus has it.
    /// </summary>
    public const string SdBusFileName = "stm32h743_sdmmc.c";

    /// <summary>The SD bus's file (<see cref="ISdBusRuntime"/>), for a program that uses SdBus.</summary>
    public RuntimeSources SdBus(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(SdBusFileName)]);
    }

    /// <summary>
    /// The C file of FDCAN1 and FDCAN2 in classic CAN mode (ChipSharp.Hardware.Can, buses 0 and 1), their part of the
    /// message RAM; only a program that uses Can has it.
    /// </summary>
    public const string CanFileName = "stm32h743_can.c";

    /// <summary>The CAN file (<see cref="ICanRuntime"/>), for a program that uses Can.</summary>
    public RuntimeSources Can(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(CanFileName)]);
    }

    /// <summary>
    /// The ARMv7-M start-up, time and helpers, the chip's registers, interrupts and pins, its own runtime functions (the
    /// buses, the analog inputs and PWM among them), the console and the text of floats (the linker leaves out of a
    /// program what it does not use). A board's "clockHz", when it says one, must be the 400 MHz the start-up sets.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Setting("clockHz") is { } clock && clock != ClockHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{clock}\"; the stm32h743 runtime runs the " +
                $"CPU at {ClockHertz} (PLL1 from a 25 MHz crystal, at voltage scale 1).");
        }

        // with a heap, the ARMv7-M runtime has the text of floats already (strings need it)
        var armv7m = _armv7m.Startup(target).Files;
        return new RuntimeSources(
        [
            .. armv7m,
            Source(RegistersFileName), Source(InterruptsFileName), Source(PinsFileName), Source(ChipHeaderFileName),
            Source(SourceFileName), Source(PinsSourceFileName), Source(UsartFileName), Source(I2cFileName),
            Source(SpiFileName), Source(AdcFileName), Source(PwmFileName), Source(ConsoleFileName),
            .. armv7m.Any(file => file.FileName == FloatTextFileName) ? [] : new[] { Source(FloatTextFileName) },
            .. ConsoleOnUsb(target) ? UsbSources(target) : [],
        ]);
    }

    /// <summary>
    /// True when <paramref name="target"/>'s console is the chip's USB port ("consolePort": "usb"); USART1 (PA9 and PA10,
    /// 115200 baud) when it does not say.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is neither "uart0" nor "usb".</exception>
    public static bool ConsoleOnUsb(TargetDescription target) =>
        UsbCdcConsole.ConsolePort(target, "STM32H743", "USART1, PA9 TX and PA10 RX, at 115200 baud") == UsbCdcConsole.OnUsb;

    /// <summary>
    /// The USB console's files: the header, the descriptors, the CDC function, the DWC2 driver, the ARMv7-M chips'
    /// shared part (armv7m_usb.h, armv7m_usb_console.h, compiled in this chip's), this chip's part.
    /// </summary>
    private static GeneratedFile[] UsbSources(TargetDescription target) =>
    [
        Source(UsbConsoleHeaderFileName), UsbCdcConsole.DescriptorsFile(target), Source(UsbCdcConsole.CdcFileName),
        Source(UsbCdcConsole.Dwc2ControllerFileName), ArmV7MRuntime.Source(ArmV7MRuntime.UsbFileName),
        ArmV7MRuntime.Source(ArmV7MRuntime.UsbConsoleFileName), Source(UsbFileName),
    ];

    /// <summary>The ARMv7-M vector table for the chip's interrupts (the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _armv7m.InterruptEntry(target);

    /// <summary>The ARMv7-M runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _armv7m.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="SourceFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Stm32h743Runtime), fileName));
}

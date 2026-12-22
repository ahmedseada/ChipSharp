using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;

namespace ChipSharp.Runtime.Stm32f411;

/// <summary>
/// The runtime of STM32F411CE programs (target "stm32f411ce" and its boards, e.g. "blackpill-f411"): the ARMv7-M runtime
/// (<see cref="ArmV7MRuntime"/>: the reset handler, which turns the Cortex-M4's FPU on, the vector table, SysTick's
/// microseconds and on them the delays, the clock and the timer event, the helpers, float math for what the FPU does not
/// do, the failures and their messages, the heap) plus what this chip needs, which implements the rest of the hardware
/// contract (src/ChipSharp.Runtime.Shared/chipsharp_hardware.h):
/// <list type="bullet">
/// <item><see cref="RegistersFileName"/>, <see cref="InterruptsFileName"/>, <see cref="PinsFileName"/>: the chip's
/// registers, interrupts and pins, as ChipSharp.Chips writes them from ST's SVD and chips/stm32f411ce.json
/// (src/ChipSharp.Chips/Generated); <see cref="ChipHeaderFileName"/> has what the runtime's C files share.</item>
/// <item><see cref="SourceFileName"/>: start-up (the regulator's scale 1, the clock from the 25 MHz crystal through the
/// PLL at 96 MHz, the flash's wait states, the ports' and SYSCFG's clocks, SysTick, TIM5), the base's alarm on TIM5's
/// compare, and what runs before the program stops.</item>
/// <item><see cref="PinsSourceFileName"/>: <c>ChipSharp_Runtime_Pin*</c> by port * 16 + bit (PA0-PA15, PB0-PB15 but PB11,
/// PC13-PC15; PA13 and PA14, the debug port, and PH0 and PH1, the crystal, are left alone), the pulls up and down, and the
/// pin event on EXTI's lines 0-15.</item>
/// <item><see cref="UsartFileName"/>: USART1 on PA9 and PA10 as the console (Console.Write, Console.Read, the failure
/// messages), ChipSharp.Hardware's Uart port 0 with a 64-byte receive buffer, and the uart event;
/// <see cref="ConsoleFileName"/> makes the text, shared with the other runtimes.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="AdcFileName"/> and <see cref="PwmFileName"/>:
/// ChipSharp.Hardware's I2c (I2C1 as bus 0 on PB7 and PB6), Spi (SPI1 as bus 0 on PA5, PA7 and PA6), Adc (ADC1's IN0-IN9,
/// 0 to 4095 against VDDA, and the temperature sensor) and Pwm (TIM1's channels on PA8-PA11, TIM2's on PA0-PA3, TIM3's on
/// PA6, PA7, PB0 and PB1, TIM4's on PB6-PB9).</item>
/// <item>For a board whose "consolePort" is "usb" (<see cref="ConsoleOnUsb"/>: the board "blackpill-f411-usb"), and only
/// then, the console on the chip's own USB port (OTG_FS, PA11 and PA12), a CDC serial port: <see cref="UsbFileName"/>,
/// <see cref="UsbConsoleHeaderFileName"/>, and the shared USB files (<see cref="UsbCdcConsole"/>: the CDC function and the
/// DWC2 core's driver, the STM32H743's too); USART1 is then Uart's port 0 alone. Not yet tried on a real board.</item>
/// </list>
/// targets/chip/stm32f411ce.json says what the chip is and why the start-up is as it is; docs/targets/blackpill.md has
/// the board, and docs/targets/bluepill.md the ARMv7-M base's design.
/// </summary>
public sealed class Stm32f411Runtime : IArchRuntime, IStorageRuntime, IUsbClassRuntime, IDeviceModeRuntime, ISdBusRuntime
{
    /// <summary>The chip's registers (ChipSharp.Chips, from ST's SVD and chips/stm32f411ce.json).</summary>
    public const string RegistersFileName = "stm32f411ce_registers.h";

    /// <summary>The chip's interrupts: the NVIC's IRQ numbers.</summary>
    public const string InterruptsFileName = "stm32f411ce_interrupts.h";

    /// <summary>The chip's pins: PA0-PA15, PB0-PB15 but PB11, PC13-PC15, PH0-PH1, their ports' registers.</summary>
    public const string PinsFileName = "stm32f411ce_pins.h";

    /// <summary>What the runtime's C files share: the clocks, the ports' registers by pin, the events' entries.</summary>
    public const string ChipHeaderFileName = "stm32f411_chip.h";

    /// <summary>The C file with the start-up, the alarm on TIM5 and the program's end.</summary>
    public const string SourceFileName = "stm32f411_runtime.c";

    /// <summary>The C file with the pins, their pulls and the pin event.</summary>
    public const string PinsSourceFileName = "stm32f411_pins.c";

    /// <summary>The C file with USART1: the console both ways, Uart and the uart event.</summary>
    public const string UsartFileName = "stm32f411_usart.c";

    /// <summary>The C file with I2C1, ChipSharp.Hardware's I2C bus 0.</summary>
    public const string I2cFileName = "stm32f411_i2c.c";

    /// <summary>The C file with SPI1, ChipSharp.Hardware's SPI bus 0.</summary>
    public const string SpiFileName = "stm32f411_spi.c";

    /// <summary>The C file with ADC1's analog inputs and the temperature sensor.</summary>
    public const string AdcFileName = "stm32f411_adc.c";

    /// <summary>The C file with the PWM outputs on TIM1-TIM4.</summary>
    public const string PwmFileName = "stm32f411_pwm.c";

    /// <summary>
    /// The C file with the console on the USB port (OTG_FS's clock, pins, PHY and interrupt, the shared DWC2 driver's start,
    /// the restart of the 1200-baud touch, the console's functions, the program's end), for a board whose console is there.
    /// </summary>
    public const string UsbFileName = "stm32f411_usb.c";

    /// <summary>The header that tells the runtime's other files the console is on the USB port (only in such a build).</summary>
    public const string UsbConsoleHeaderFileName = "stm32f411_usb_console.h";

    /// <summary>The C file with Console.Write and Console.WriteLine, shared with the other runtimes (src/ChipSharp.Runtime.Shared).</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, shared with the other runtimes.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The system clock the start-up sets: the PLL, a 25 MHz crystal / 25 * 192 / 2.</summary>
    public const long ClockHertz = 96_000_000;

    private readonly ArmV7MRuntime _armv7m = new();

    public string Name => "stm32f411";

    /// <summary>
    /// The C file of the storage area (ChipSharp.Hardware.Storage): the flash after the program, 128 KB sectors (5-7), written a byte at a time; only a program that uses Storage has it.
    /// </summary>
    public const string StorageFileName = "stm32f411_storage.c";

    /// <summary>The storage area's file (<see cref="IStorageRuntime"/>), for a program that uses Storage.</summary>
    public RuntimeSources Storage(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(StorageFileName)]);
    }

    /// <summary>The C file of ChipSharp.Hardware.I2cTarget, the STM32F103's and the STM32F411's; only a program that uses it has it.</summary>
    public const string I2cTargetFileName = "chipsharp_stm32_i2c_target.c";

    /// <summary>The C file of ChipSharp.Hardware.SpiPeripheral, the STM32F103's and the STM32F411's; only a program that uses it has it.</summary>
    public const string SpiPeripheralFileName = "chipsharp_stm32_spi_peripheral.c";

    /// <summary>What those two files need of this chip: its pins, DMA and interrupts.</summary>
    public const string DeviceHeaderFileName = "stm32f411_device.h";

    /// <summary>I2cTarget's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources I2cTarget(TargetDescription target) =>
        new([Source(DeviceHeaderFileName), Source(I2cTargetFileName)]);

    /// <summary>SpiPeripheral's files (<see cref="IDeviceModeRuntime"/>), for a program that uses it.</summary>
    public RuntimeSources SpiPeripheral(TargetDescription target) =>
        new([Source(DeviceHeaderFileName), Source(SpiPeripheralFileName)]);

    /// <summary>
    /// The USB classes' files (<see cref="IUsbClassRuntime"/>), for a program that uses UsbKeyboard, UsbMidi or
    /// another of them on a board whose console is the USB port.
    /// </summary>
    public RuntimeSources UsbClasses(TargetDescription target, UsbClassSet classes) => UsbClassDevice.Sources(target, classes);

    /// <summary>
    /// The C file of the SD bus (ChipSharp.Hardware.SdBus): the SDIO host on PB15, PA6, PB7 or PB4, PA8, PA9 and PB5, its
    /// blocks through DMA2's stream 6; only a program that uses SdBus has it.
    /// </summary>
    public const string SdBusFileName = "stm32f411_sdio.c";

    /// <summary>The SD bus's file (<see cref="ISdBusRuntime"/>), for a program that uses SdBus.</summary>
    public RuntimeSources SdBus(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([Source(SdBusFileName)]);
    }

    /// <summary>
    /// The ARMv7-M start-up, time and helpers, the chip's registers, interrupts and pins, its own runtime functions (the
    /// buses, the analog inputs and PWM among them), the console and the text of floats (the linker leaves out of a
    /// program what it does not use). A board's "clockHz", when it says one, must be the 96 MHz the start-up sets.
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Setting("clockHz") is { } clock && clock != ClockHertz.ToString(CultureInfo.InvariantCulture))
        {
            throw new ChipSharpException($"Target '{target.Name}': 'clockHz' is \"{clock}\"; the stm32f411 runtime runs the " +
                $"CPU at {ClockHertz} (the PLL from a 25 MHz crystal).");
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
        UsbCdcConsole.ConsolePort(target, "STM32F411CE", "USART1, PA9 TX and PA10 RX, at 115200 baud") == UsbCdcConsole.OnUsb;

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

    /// <summary>The ARMv7-M vector table for the chip's 86 interrupts (the target's "vectors").</summary>
    public RuntimeSources InterruptEntry(TargetDescription target) => _armv7m.InterruptEntry(target);

    /// <summary>The ARMv7-M runtime's: nothing.</summary>
    public RuntimeSources Atomics(TargetDescription target) => _armv7m.Atomics(target);

    /// <summary>One of this runtime's source files by name, e.g. <see cref="SourceFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) => new(fileName, EmbeddedText.Read(typeof(Stm32f411Runtime), fileName));
}

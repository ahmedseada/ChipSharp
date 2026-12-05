using System.Globalization;

namespace ChipSharp.Tests.Renode;

/// <summary>A GPIO port of a Renode machine: its peripheral (sysbus.gpioPortA), its registers' address, its pins' numbers.</summary>
/// <param name="Peripheral">The peripheral's name in the platform, e.g. "gpioPortA".</param>
/// <param name="Address">Its registers' base address, which the pins' watch hooks.</param>
/// <param name="FirstPin">The target's number of its pin 0 (ChipSharp's numbering: the STM32F103's port * 16).</param>
/// <param name="Pins">How many pins it has.</param>
internal sealed record RenodePort(string Peripheral, ulong Address, int FirstPin, int Pins = 16);

/// <summary>A serial port of a Renode machine: ChipSharp's port number, the UART peripheral, and how to read its speed.</summary>
/// <param name="Port">ChipSharp's serial port number (0: the console's, on the Blue Pill).</param>
/// <param name="Peripheral">The UART's name in the platform, e.g. "usart1".</param>
/// <param name="BaudRegister">The register the speed is set in (the STM32's BRR), which the run watches.</param>
/// <param name="ClockHz">The UART's clock: the speed is it / BRR (the STM32's USARTDIV in sixteenths).</param>
internal sealed record RenodeUart(int Port, string Peripheral, ulong BaudRegister, long ClockHz)
{
    /// <summary>
    /// The Python function of <see cref="RenodeScript"/> that watches the speed register: the STM32's clock / BRR
    /// (<c>chipsharp_watch_baud</c>), or the nRF52840's BAUDRATE table (<c>chipsharp_watch_baud_nrf</c>, the
    /// <see cref="RenodeScript.NrfGpio"/> model's).
    /// </summary>
    public string Watch { get; init; } = "chipsharp_watch_baud";
}

/// <summary>
/// A board in Renode, as data: the platform Renode has for its chip and what ChipSharp adds over it (an overlay of the
/// same .repl syntax), the GPIO ports and the model of their registers the run watches the pins through, the serial
/// ports, and where the vector table is. A later chip adds one of these (the STM32F411 on Renode's stm32f412.repl with
/// its memory overridden, the nRF52840 on nrf52840.repl, the STM32H743 on stm32h743.repl), and, when its GPIO is not the
/// STM32F1's, a model of its pins' registers in <see cref="RenodeScript"/>: nothing else of the adapter changes.
/// </summary>
/// <param name="Target">ChipSharp's target, e.g. "bluepill".</param>
/// <param name="Platform">Renode's platform, from its own folder, e.g. "platforms/cpus/stm32f103.repl".</param>
/// <param name="Overlay">What ChipSharp's description of the board adds to the platform, in .repl syntax.</param>
/// <param name="GpioModel">The Python class of <see cref="RenodeScript"/> that models the GPIO's registers, e.g. "Stm32f1Gpio".</param>
/// <param name="Ports">The GPIO ports.</param>
/// <param name="Uarts">The serial ports; the console is port 0.</param>
/// <param name="VectorTable">Where the vector table is, which Renode's Cortex-M reads at reset (VTOR).</param>
/// <param name="Gaps">What the platform does not model, by the hardware contract's guards ("spi", "adc"), and why.</param>
internal sealed record RenodeMachine(
    string Target,
    string Platform,
    string Overlay,
    string GpioModel,
    IReadOnlyList<RenodePort> Ports,
    IReadOnlyList<RenodeUart> Uarts,
    ulong VectorTable,
    IReadOnlyDictionary<string, string> Gaps)
{
    /// <summary>
    /// The Blue Pill on Renode's STM32F103 (platforms/cpus/stm32f103.repl: USART1-5, GPIO A-G and AFIO, EXTI, TIM1-14,
    /// I2C1-2, DMA, the NVIC with SysTick at 72 MHz; no SPI and no ADC, and the RCC only as tags). The overlay makes the
    /// RCC's registers answer as the start-up waits for them (RCC_CR's HSERDY and PLLRDY, which the platform's tag has
    /// already, and RCC_CFGR's SWS = PLL), in place of the platform's init (which would fetch an SVD file over the network
    /// to name the registers it does not model), and the timers count 72 MHz, as TIM1-TIM4 do at the start-up's clocks
    /// (the platform says 10 MHz), and USART1 is clocked by 72 MHz, PCLK2 (the platform's default is 8 MHz: Renode's UART
    /// takes BRR's speed from it, and sends and receives at that speed).
    /// </summary>
    public static RenodeMachine BluePill { get; } = new(
        "bluepill",
        "platforms/cpus/stm32f103.repl",
        """
        sysbus:
            init:
                Tag <0x40021000, 0x40021003> "RCC_CR" 0x0A020083
                Tag <0x40021004, 0x40021007> "RCC_CFGR" 0x0000000A

        timer1:
            frequency: 72000000

        timer2:
            frequency: 72000000

        timer3:
            frequency: 72000000

        timer4:
            frequency: 72000000

        usart1:
            frequency: 72000000
        """,
        "Stm32f1Gpio",
        [
            new("gpioPortA", 0x40010800, 0),
            new("gpioPortB", 0x40010C00, 16),
            new("gpioPortC", 0x40011000, 32),
        ],
        [new(0, "usart1", 0x40013808, 72_000_000)],
        0x08000000,
        new Dictionary<string, string>
        {
            ["spi"] = "Renode's STM32F103 platform has no SPI controller: the Blue Pill's SPI1 is built and linked, not run.",
            ["adc"] = "Renode's STM32F103 platform has no ADC: the Blue Pill's ADC1 is built and linked, not run.",
            ["i2c"] = "Renode's STM32F103 has the I2C controller but none of the simulators' shared devices (the MPU-6050), " +
                "and says nothing of the bus's transfers: the Blue Pill's I2C1 is built and linked, not run against a device.",
        });

    /// <summary>
    /// The Black Pill on Renode's STM32F412 (platforms/cpus/stm32f412.repl over stm32f4.repl: the Cortex-M4F with its
    /// NVIC and SysTick, the STM32F4's RCC, PWR and flash interface, GPIO A-K with EXTI, USART1-6, TIM1-14, I2C1-3,
    /// SPI1-5, DMA; no ADC), the STM32F411's closest: the same GPIO, EXTI, SYSCFG, USART, I2C, SPI and timers at the same
    /// addresses. The overlay gives it the STM32F411CE's memory (512 KB of flash, 128 KB of SRAM, where the STM32F412 has
    /// 2 MB and 256 KB), SysTick's 96 MHz (the platform says 72), and the clocks the start-up sets: TIM1-TIM5 count
    /// 96 MHz (TIM1's PCLK2; TIM2-TIM5's PCLK1 * 2) and USART1 is clocked by PCLK2's 96 MHz (Renode's UART takes BRR's speed
    /// from it). The platform has no SYSCFG (every port's pin n reaches EXTI's line n): the overlay puts plain memory where
    /// it is, so that SYSCFG_EXTICR reads back the port the runtime wrote, which the pin event looks at.
    /// </summary>
    public static RenodeMachine BlackPill { get; } = new(
        "blackpill-f411",
        "platforms/cpus/stm32f412.repl",
        """
        sram:
            size: 0x20000

        flash:
            size: 0x80000

        nvic:
            systickFrequency: 96000000

        timer1:
            frequency: 96000000

        timer2:
            frequency: 96000000

        timer3:
            frequency: 96000000

        timer4:
            frequency: 96000000

        timer5:
            frequency: 96000000

        usart1:
            frequency: 96000000

        syscfg: Memory.ArrayMemory @ sysbus 0x40013800
            size: 0x400
        """,
        "Stm32Gpio",
        [
            new("gpioPortA", 0x40020000, 0),
            new("gpioPortB", 0x40020400, 16),
            new("gpioPortC", 0x40020800, 32),
        ],
        [new(0, "usart1", 0x40011008, 96_000_000)],
        0x08000000,
        new Dictionary<string, string>
        {
            ["spi"] = "Renode's STM32F4 has SPI1 but no device of the suite's on it (the loopback) and says nothing of the " +
                "bus's mode and clock: the Black Pill's SPI1 is built and linked, not run against a device.",
            ["adc"] = "Renode's STM32F412 platform has no ADC: the Black Pill's ADC1 is built and linked, not run.",
            ["i2c"] = "Renode's STM32F4 has the I2C controller but none of the simulators' shared devices (the MPU-6050), " +
                "and says nothing of the bus's transfers: the Black Pill's I2C1 is built and linked, not run against a device.",
        });

    /// The nRF52840 SuperMini on Renode's nRF52840 (platforms/cpus/nrf52840.repl: the Cortex-M4 with its NVIC, UARTE0
    /// and UARTE1 with EasyDMA, GPIO P0 and P1 with their pulls, GPIOTE, TIMER0-4, RTC0-2, the legacy TWI0 and TWI1,
    /// SPIM2, CLOCK, PPI, the watchdog; no SAADC, no TEMP, no PWM, no TWIM). The overlay makes the CPU Renode's
    /// "cortex-m4f", the M4 with the FPU, which the program's VFP instructions need (the platform says "cortex-m4"), and
    /// replaces the platform's init (which would fetch an SVD file over the network to name what it does not model) with
    /// its tags alone: FICR reads 0, so the start-up applies none of Nordic's workarounds, which are for a real chip's
    /// revision; UICR's PSELRESET reads 0, so P0.18 is a GPIO there. The program's .elf is linked at 0x26000, where its vector table is: no MBR, SoftDevice or bootloader
    /// runs before it.
    /// </summary>
    public static RenodeMachine Nrf52840SuperMini { get; } = new(
        "nrf52840-supermini",
        "platforms/cpus/nrf52840.repl",
        """
        cpu:
            cpuType: "cortex-m4f"

        sysbus:
            init:
                Tag <0x10000000, 0x10000FFF> "FICR"
                Tag <0x10001200, 0x10001203> "PSELRESET"
        """,
        "NrfGpio",
        [
            new("gpio0", 0x50000000, 0, 32),
            new("gpio1", 0x50000300, 32, 16),
        ],
        [new(0, "uart0", 0x40002524, 0) { Watch = "chipsharp_watch_baud_nrf" }],
        0x26000,
        new Dictionary<string, string>
        {
            ["spi"] = "Renode's nRF52840 has SPIM2 but nothing on its bus (no loopback): the SuperMini's SPI is built and " +
                "linked, not run against a device.",
            ["adc"] = "Renode's nRF52840 platform has no SAADC and no TEMP: the SuperMini's analog inputs are built and " +
                "linked, not run.",
            ["pwm"] = "Renode's nRF52840 platform has no PWM: the SuperMini's PWM0-PWM3 are built and linked, not run.",
            ["i2c"] = "Renode's nRF52840 models the legacy TWI, not the TWIM with EasyDMA the runtime uses, and has no " +
                "device of the suite's: the SuperMini's TWIM0 is built and linked, not run against a device.",
        });

    /// <summary>The boards with a Renode machine.</summary>
    public static IReadOnlyList<RenodeMachine> All { get; } = [BluePill, BlackPill, Nrf52840SuperMini];

    /// <summary>The platform file a run loads: Renode's, with the overlay over it (.repl's <c>using</c>, then updates).</summary>
    public string Description() => $"using \"{Platform}\"\n\n{Overlay.ReplaceLineEndings("\n")}\n";

    /// <summary>The port and bit of the target's pin <paramref name="pin"/>; null for a pin of no port here.</summary>
    public (RenodePort Port, int Bit)? PinOf(int pin) =>
        Ports.FirstOrDefault(port => pin >= port.FirstPin && pin < port.FirstPin + port.Pins) is { } port
            ? (port, pin - port.FirstPin)
            : null;

    /// <summary>The Python that sets the run's watches up: the GPIO ports' models and the serial ports' speeds.</summary>
    public string Script(string eventsFile)
    {
        var text = new System.Text.StringBuilder(RenodeScript.Common.Replace("EVENTS_FILE", eventsFile.Replace('\\', '/'),
            StringComparison.Ordinal));
        text.Append(RenodeScript.Model(GpioModel));
        foreach (var port in Ports)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"chipsharp_ports.append({GpioModel}('{port.Peripheral}', 0x{port.Address:x}, {port.FirstPin}, {port.Pins}))\n");
        }

        foreach (var uart in Uarts)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"{uart.Watch}({uart.Port}, 0x{uart.BaudRegister:x}, {uart.ClockHz})\n");
        }

        return text.ToString();
    }
}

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
internal sealed record RenodeUart(int Port, string Peripheral, ulong BaudRegister, long ClockHz);

/// <summary>An SPI bus of a Renode machine whose bytes the run watches: ChipSharp's bus number, the controller, its transmit register.</summary>
/// <param name="Bus">ChipSharp's SPI bus number (the STM32H743's 1: SPI4, its LCD's).</param>
/// <param name="Peripheral">The controller's name in the platform, e.g. "spi4".</param>
/// <param name="TransmitRegister">The register each byte sent is written to (the H7's TXDR, a byte at a time).</param>
internal sealed record RenodeSpi(int Bus, string Peripheral, ulong TransmitRegister);

/// <summary>An analog input of a Renode machine: the target's pin, the ADC that reads it and its channel there.</summary>
/// <param name="Pin">The target's pin number.</param>
/// <param name="Peripheral">The ADC's name in the platform, e.g. "adcM1S2".</param>
/// <param name="Channel">The pin's channel on that ADC (the STM32H743's PA0 is ADC1's INP16: 16).</param>
internal sealed record RenodeAnalogInput(int Pin, string Peripheral, int Channel);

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
    /// The WeAct MiniSTM32H743 on Renode's STM32H743 (platforms/cpus/stm32h743.repl, which is stm32h7.repl with SysTick at
    /// 480 MHz until the RCC sets it: the Cortex-M7, the RCC as a model that computes the clocks from the program's settings, PWR as a
    /// script answering ACTVOSRDY and VOSRDY, the flash controller keeping ACR's wait states, SYSCFG and EXTI, GPIO A-K,
    /// USART1-6 and the UARTs, TIM1-TIM17, I2C1-4, SPI4 and QUADSPI, ADC1/2 and ADC3; SPI1-3, 5 and 6 only as tags, no
    /// DBGMCU). The overlay:
    /// <list type="bullet">
    /// <item>the RCC's HSE at 25 MHz, the board's crystal (the model's default is 8 MHz), as Renode's own H7 boards set it:
    /// PLL1 then makes the 400 MHz the start-up asks for, and SysTick's and the timers' clocks follow from it</item>
    /// <item>USART1 clocked by 100 MHz, its kernel clock rcc_pclk2 (the platform says 200 MHz, and Renode's USART takes
    /// its speed from that and BRR, not from the RCC)</item>
    /// <item>TIM1-TIM5 at 200 MHz, their clock at the start-up's settings: the RCC sets their counters' clock, but their
    /// compare channels keep the platform's 250 MHz, so that a compare comes at 4/5 of its time (the alarm's TIM5 early,
    /// a PWM pulse short)</item>
    /// <item>SPI1, the board's second W25Q64's bus, as the H7's SPI model at 0x40013000 (the platform has only a tag
    /// there, which reads 0: a transfer would wait for TXP for ever): no device on it, as a board without the flash</item>
    /// </list>
    /// The pins are the Stm32Gpio model's, on ports A-E (pins 0-79); SPI4's bytes (the LCD's bus) and SPI1's are watched;
    /// ADC1's inputs take the voltages a run gives them (its SetVoltage, in microvolts, by channel). DBGMCU_IDC reads 0
    /// (unmapped), so the runtime takes revision Y's ways (ES0392 2.2.10's write to the AXI's GPV, a tag here; ADC
    /// BOOST 0), and TS_CAL1 and TS_CAL2 read 0, so Adc.Temperature is NaN.
    /// </summary>
    public static RenodeMachine H743 { get; } = new(
        "weact-h743",
        "platforms/cpus/stm32h743.repl",
        """
        rcc:
            hseFrequency: 25000000

        usart1:
            frequency: 100000000

        timer1:
            frequency: 200000000

        timer2:
            frequency: 200000000

        timer3:
            frequency: 200000000

        timer4:
            frequency: 200000000

        timer5:
            frequency: 200000000

        spi1: SPI.STM32H7_SPI @ {
                sysbus 0x40013000;
                rcc RegistrationPeripheralAlias.SPI1
            }
        """,
        "Stm32Gpio",
        [
            new("gpioPortA", 0x58020000, 0),
            new("gpioPortB", 0x58020400, 16),
            new("gpioPortC", 0x58020800, 32),
            new("gpioPortD", 0x58020C00, 48),
            new("gpioPortE", 0x58021000, 64),
        ],
        [new(0, "usart1", 0x4001100C, 100_000_000)],
        0x08000000,
        new Dictionary<string, string>
        {
            ["spi"] = "Renode's STM32H743 has the H7's SPI model (SPI4, and SPI1 from ChipSharp's overlay) but none of the " +
                "simulators' shared devices (the loopback, the 74HC595), and the model takes no notice of the mode or the clock " +
                "(CPOL, CPHA and MBR are tags): the STM32H743's SPI runs against nothing there (its LCD's and flash's examples).",
            ["i2c"] = "Renode's STM32H743 has the I2C controller (I2C1-4) but none of the simulators' shared devices (the " +
                "MPU-6050), and says nothing of the bus's transfers: the STM32H743's I2C1 is built and linked, not run against " +
                "a device.",
        })
    {
        Spis = [new(0, "spi1", 0x40013020), new(1, "spi4", 0x40013420)],
        AnalogInputs =
        [
            new(0, "adcM1S2", 16), new(1, "adcM1S2", 17), new(2, "adcM1S2", 14), new(3, "adcM1S2", 15),
            new(4, "adcM1S2", 18), new(5, "adcM1S2", 19), new(6, "adcM1S2", 3), new(7, "adcM1S2", 7),
            new(16, "adcM1S2", 9), new(17, "adcM1S2", 5), new(32, "adcM1S2", 10), new(33, "adcM1S2", 11),
            new(36, "adcM1S2", 4), new(37, "adcM1S2", 8),
        ],
    };

    /// <summary>The SPI buses whose bytes the run watches (<see cref="RenodeScript.SpiWatch"/>); none by default.</summary>
    public IReadOnlyList<RenodeSpi> Spis { get; init; } = [];

    /// <summary>The analog inputs a run can give voltages to (<see cref="RenodeVoltage"/>); none by default.</summary>
    public IReadOnlyList<RenodeAnalogInput> AnalogInputs { get; init; } = [];

    /// <summary>The boards with a Renode machine.</summary>
    public static IReadOnlyList<RenodeMachine> All { get; } = [BluePill, H743];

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
                $"chipsharp_watch_baud({uart.Port}, 0x{uart.BaudRegister:x}, {uart.ClockHz})\n");
        }

        if (Spis.Count > 0)
        {
            text.Append(RenodeScript.SpiWatch);
        }

        foreach (var spi in Spis)
        {
            text.Append(CultureInfo.InvariantCulture, $"chipsharp_watch_spi({spi.Bus}, 0x{spi.TransmitRegister:x})\n");
        }

        return text.ToString();
    }
}

using System.Globalization;

namespace ChipSharp.Tests.Renode;

/// <summary>A GPIO port of a Renode machine: its peripheral (sysbus.gpioPortA), its registers' address, its pins' numbers.</summary>
/// <param name="Peripheral">The peripheral's name in the platform, e.g. "gpioPortA".</param>
/// <param name="Address">Its registers' base address, which the pins' watch hooks.</param>
/// <param name="FirstPin">The target's number of its pin 0 (ChipSharp's numbering: the STM32F103's port * 16).</param>
/// <param name="Pins">How many pins it has.</param>
internal sealed record RenodePort(string Peripheral, ulong Address, int FirstPin, int Pins = 16);

/// <summary>
/// A serial port of a Renode machine: ChipSharp's port number, the UART peripheral, and how to read its speed. The USB
/// console's (<see cref="RenodeMachine.WithUsbConsole"/>) is Renode's USB host terminal, which has no speed: no watch.
/// </summary>
/// <param name="Port">ChipSharp's serial port number (0: the console's, on the Blue Pill).</param>
/// <param name="Peripheral">The UART's name in the platform, e.g. "usart1".</param>
/// <param name="BaudRegister">The register the speed is set in (the STM32's BRR), which the run watches.</param>
/// <param name="ClockHz">The UART's clock: the speed is it / BRR (the STM32's USARTDIV in sixteenths).</param>
internal sealed record RenodeUart(int Port, string Peripheral, ulong BaudRegister, long ClockHz)
{
    /// <summary>
    /// The Python function of <see cref="RenodeScript"/> that watches the speed register: the STM32's clock / BRR
    /// (<c>chipsharp_watch_baud</c>), or the nRF52840's BAUDRATE table (<c>chipsharp_watch_baud_nrf</c>, the
    /// <see cref="RenodeScript.NrfGpio"/> model's); empty for none.
    /// </summary>
    public string Watch { get; init; } = "chipsharp_watch_baud";
}

/// <summary>An SPI bus of a Renode machine whose bytes the run watches: ChipSharp's bus number, the controller, its transmit register.</summary>
/// <param name="Bus">ChipSharp's SPI bus number (the STM32H743's 1: SPI4, its LCD's).</param>
/// <param name="Peripheral">The controller's name in the platform, e.g. "spi4".</param>
/// <param name="TransmitRegister">The register each byte sent is written to (the H7's TXDR, a byte at a time; the STM32F4's DR, 32 bits).</param>
internal sealed record RenodeSpi(int Bus, string Peripheral, ulong TransmitRegister);

/// <summary>An analog input of a Renode machine: the target's pin, the ADC that reads it and its channel there.</summary>
/// <param name="Pin">The target's pin number.</param>
/// <param name="Peripheral">The ADC's name in the platform, e.g. "adcM1S2".</param>
/// <param name="Channel">The pin's channel on that ADC (the STM32H743's PA0 is ADC1's INP16: 16).</param>
internal sealed record RenodeAnalogInput(int Pin, string Peripheral, int Channel);

/// <summary>A DAC of a Renode machine whose outputs the run watches (<see cref="RenodeScript.DacWatch"/>).</summary>
/// <param name="Address">Its registers' base address (the STM32H743's DAC1: 0x40007400).</param>
/// <param name="Pins">The target's pin of channel 1, then of channel 2 (PA4 and PA5: 4 and 5).</param>
/// <param name="ReferenceVolts">The volts 4096 steps are (VREF+: the WeAct board's 3.3 V).</param>
internal sealed record RenodeDac(ulong Address, IReadOnlyList<int> Pins, double ReferenceVolts);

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
    /// I2C1-2, DMA, the NVIC with SysTick at 72 MHz; no SPI, no ADC and no CAN, and the RCC only as tags). The overlay makes the
    /// RCC's registers answer as the start-up waits for them (RCC_CR's HSERDY and PLLRDY, which the platform's tag has
    /// already, and RCC_CFGR's SWS = PLL), in place of the platform's init (which would fetch an SVD file over the network
    /// to name the registers it does not model), and the timers count 72 MHz, as TIM1-TIM4 do at the start-up's clocks
    /// (the platform says 10 MHz), and USART1 is clocked by 72 MHz, PCLK2 (the platform's default is 8 MHz: Renode's UART
    /// takes BRR's speed from it, and sends and receives at that speed). The platform has no flash interface: the overlay
    /// puts a small Python model at 0x40022000 for the storage area (KEYR's keys, CR's LOCK, PER and STRT erasing a 1 KB
    /// page of the flash to 0xFF, SR's EOP; a half-word programmed goes straight into the flash's memory).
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

        flashController: Python.PythonPeripheral @ sysbus 0x40022000
            size: 0x400
            initable: true
            script: '''
        if request.IsInit:
            regs = {0x10: 0x80}
            keys = [0]
        elif request.IsWrite:
            if request.Offset == 0x04:
                if request.Value == 0x45670123:
                    keys[0] = 1
                elif request.Value == 0xCDEF89AB and keys[0] == 1:
                    regs[0x10] = regs.get(0x10, 0) & ~0x80
                    keys[0] = 0
                else:
                    keys[0] = 0
            elif request.Offset == 0x0C:
                regs[0x0C] = regs.get(0x0C, 0) & ~(request.Value & 0x34)
            elif request.Offset == 0x10:
                value = request.Value
                if (regs.get(0x10, 0) & 0x80) == 0 and (value & 0x42) == 0x42:
                    from Antmicro.Renode.Core import EmulationManager
                    bus = list(EmulationManager.Instance.CurrentEmulation.Machines)[0].SystemBus
                    page = regs.get(0x14, 0) & ~0x3FF
                    for address in range(page, page + 0x400, 4):
                        bus.WriteDoubleWord(address, 0xFFFFFFFF)
                    regs[0x0C] = regs.get(0x0C, 0) | 0x20
                    value = value & ~0x40
                regs[0x10] = value | (regs.get(0x10, 0) & 0x80)
            else:
                regs[request.Offset] = request.Value
        else:
            request.Value = regs.get(request.Offset, 0)
        '''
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
            ["can"] = "Renode's STM32F103 platform has no CAN controller (no bxCAN at 0x40006400; its STM32F4 has STMCAN, its " +
                "STM32H7 the MCAN): the Blue Pill's CAN is built and linked, not run (BluePillCanRenodeTests).",
        });

    /// <summary>
    /// The Black Pill on Renode's STM32F412 (platforms/cpus/stm32f412.repl over stm32f4.repl: the Cortex-M4F with its
    /// NVIC and SysTick, the STM32F4's RCC, PWR and flash interface, GPIO A-K with EXTI, USART1-6, TIM1-14, I2C1-3,
    /// SPI1-5, DMA; no ADC), the STM32F411's closest: the same GPIO, EXTI, SYSCFG, USART, I2C, SPI and timers at the same
    /// addresses. The overlay gives it the STM32F411CE's memory (512 KB of flash, 128 KB of SRAM, where the STM32F412 has
    /// 2 MB and 256 KB), SysTick's 96 MHz (the platform says 72), and the clocks the start-up sets: TIM1-TIM5 count
    /// 96 MHz (TIM1's PCLK2; TIM2-TIM5's PCLK1 * 2) and USART1 is clocked by PCLK2's 96 MHz (Renode's UART takes BRR's speed
    /// from it). The platform has no SYSCFG (every port's pin n reaches EXTI's line n): the overlay puts plain memory where
    /// it is, so that SYSCFG_EXTICR reads back the port the runtime wrote, which the pin event looks at. SPI1's bytes are
    /// watched (RM0383's SPI_DR, at 0x4001300C, which the runtime writes as the whole 32-bit register): nothing is on
    /// its bus, but what the program sends is seen (examples/blackpill-spi-shift-register).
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
        })
    {
        Spis = [new(0, "spi1", 0x4001300C)],
    };

    /// The nRF52840 SuperMini on Renode's nRF52840 (platforms/cpus/nrf52840.repl: the Cortex-M4 with its NVIC, UARTE0
    /// and UARTE1 with EasyDMA, GPIO P0 and P1 with their pulls, GPIOTE, TIMER0-4, RTC0-2, the legacy TWI0 and TWI1,
    /// SPIM2, CLOCK, PPI, the watchdog; no SAADC, no TEMP, no PWM, no TWIM). The overlay makes the CPU Renode's
    /// "cortex-m4f", the M4 with the FPU, which the program's VFP instructions need (the platform says "cortex-m4"), and
    /// replaces the platform's init (which would fetch an SVD file over the network to name what it does not model) with
    /// its tags alone: FICR reads 0, so the start-up applies none of Nordic's workarounds, which are for a real chip's
    /// revision; UICR's PSELRESET reads 0, so P0.18 is a GPIO there. The program's .elf is linked at 0x26000, where its vector table is: no MBR, SoftDevice or bootloader
    /// runs before it (a program that uses Ble runs on <see cref="WithSoftDeviceStandIn"/>, ChipSharp's stand-in for them). The platform has no NVMC: the overlay puts a small Python model at 0x4001E000 for the storage area
    /// (READY always 1, ERASEPAGE with CONFIG's EEN erasing a 4 KB page of the flash to 0xFF; a word written goes straight
    /// into the flash's memory).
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

        nvmc: Python.PythonPeripheral @ sysbus 0x4001E000
            size: 0x1000
            initable: true
            script: '''
        if request.IsInit:
            regs = {}
        elif request.IsWrite:
            regs[request.Offset] = request.Value
            if request.Offset == 0x508 and (regs.get(0x504, 0) & 3) == 2:
                from Antmicro.Renode.Core import EmulationManager
                bus = list(EmulationManager.Instance.CurrentEmulation.Machines)[0].SystemBus
                page = request.Value & ~0xFFF
                for address in range(page, page + 0x1000, 4):
                    bus.WriteDoubleWord(address, 0xFFFFFFFF)
        elif request.Offset == 0x400:
            request.Value = 1
        else:
            request.Value = regs.get(request.Offset, 0)
        '''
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
    /// <item>DAC1 at 0x40007400 as a Python peripheral that keeps what is written (the platform has only a tag there,
    /// which reads 0, so a read-modify-write of DAC_CR would lose the other channel's bits): DOR1 and DOR2 read the
    /// steps DHR12R1 and DHR12R2 (or DHR12RD) hold, as the DAC moves them over without a trigger, at once here; the
    /// other holding registers (left-aligned, 8-bit), the triggers, waves, DMA and the calibration are not modelled.
    /// The run watches its outputs (<see cref="Dac"/>)</item>
    /// <item>the board's W25Q64 on QUADSPI (the platform has the H7's QUADSPI model, nothing behind it): Renode's
    /// GenericSpiFlash with the W25Q64's JEDEC ID (EFh 40h 17h, 8 MB), its memory at 0x90000000, where the QUADSPI's
    /// memory-mapped mode reads (the model maps no memory itself: its flash's memory is the window). It runs the
    /// commands ExternalFlash sends in indirect mode (06h, 05h, 9Fh, 02h, 20h, D8h); it has no second status register
    /// (35h and 31h fail to decode and read 0), so the runtime finds QE clear and maps the flash with one-line reads</item>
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

        dac1: Python.PythonPeripheral @ sysbus 0x40007400
            size: 0x400
            initable: true
            script: '''
        if request.IsInit:
            regs = {}
            steps = [0, 0]
        elif request.IsWrite:
            regs[request.Offset] = request.Value
            if request.Offset == 0x08:
                steps[0] = request.Value & 0xFFF
            elif request.Offset == 0x14:
                steps[1] = request.Value & 0xFFF
            elif request.Offset == 0x20:
                steps[0] = request.Value & 0xFFF
                steps[1] = (request.Value >> 16) & 0xFFF
        elif request.Offset in (0x08, 0x2C):
            request.Value = steps[0]
        elif request.Offset in (0x14, 0x30):
            request.Value = steps[1]
        elif request.Offset in (0x48, 0x4C):
            request.Value = regs.get(request.Offset, 0x00010001)
        else:
            request.Value = regs.get(request.Offset, 0)
        '''

        qspiFlashMemory: Memory.MappedMemory @ sysbus 0x90000000
            size: 0x800000

        qspiFlash: SPI.GenericSpiFlash @ qspi
            underlyingMemory: qspiFlashMemory
            manufacturerId: 0xEF
            memoryType: 0x40
            capacityCode: 0x17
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
        Dac = new(0x40007400, [4, 5], 3.3),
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

    /// <summary>
    /// Models a run brings for the platform, C# files Renode compiles before it loads the description that names them (its
    /// monitor's <c>include</c>); none by default.
    /// </summary>
    public IReadOnlyList<string> Models { get; init; } = [];

    /// <summary>The analog inputs a run can give voltages to (<see cref="RenodeVoltage"/>); none by default.</summary>
    public IReadOnlyList<RenodeAnalogInput> AnalogInputs { get; init; } = [];

    /// <summary>The DAC whose outputs the run watches (<see cref="RenodeScript.DacWatch"/>); null for none.</summary>
    public RenodeDac? Dac { get; init; }

    /// <summary>
    /// The DWC2 core (Renode's USB.DesignWare_USB_OTG) the machine's USB host terminal is registered on (RenodeRun's
    /// <c>usb_uart Register</c>): the board's console is the chip's own USB port; null for a console on a UART.
    /// </summary>
    public string? UsbController { get; init; }

    /// <summary>The name of Renode's USB host terminal in a machine with a USB console (<see cref="WithUsbConsole"/>).</summary>
    public const string UsbTerminal = "usb_uart";

    /// <summary>
    /// The machine as the board whose console is the chip's own USB port, a CDC serial port (the board
    /// <paramref name="target"/>, "consolePort": "usb"): <paramref name="controllerOverlay"/> adds the DWC2 core when the
    /// platform has none, and the overlay adds Renode's USB host terminal (USB.USB_UART, as Renode's own test of the
    /// STM32H753's usb2 has it: tests/platforms/nucleo_h753zi.robot, "Should Communicate Over USB"), which RenodeRun
    /// registers on the core named <paramref name="controller"/>. The terminal enumerates the device through its
    /// descriptors (SET_ADDRESS, SET_CONFIGURATION, GET_DESCRIPTOR of the configuration), opens the port
    /// (SET_CONTROL_LINE_STATE with DTR on; it never sends SET_LINE_CODING, so the 1200-baud touch cannot run there) and
    /// moves the bytes on the CDC data endpoints: it is serial port 0 of the run, with no speed to watch; the UARTs are
    /// left out (their port 0, USART1, is the program's Uart, which these runs do not use). Model limits a test keeps to:
    /// the core's model takes an OUT packet whatever the endpoint's arming (no NAK while the console's buffer is full: a
    /// test types after the prompt), and drops one longer than the endpoint's size.
    /// </summary>
    public RenodeMachine WithUsbConsole(string target, string controller, string controllerOverlay = "") => this with
    {
        Target = target,
        Overlay = Overlay + (controllerOverlay.Length > 0 ? "\n\n" + controllerOverlay : "") + $"\n\n{UsbTerminal}: USB.USB_UART @ sysbus\n",
        Uarts = [new(0, UsbTerminal, 0, 0) { Watch = "" }],
        UsbController = controller,
    };

    /// <summary>
    /// The Black Pill with its console on its USB-C port (the board "blackpill-f411-usb"): <see cref="BlackPill"/> with
    /// Renode's DWC2 core where the STM32F411's OTG_FS is, at 0x50000000 with its interrupt on NVIC line 67 (RM0383 Table
    /// 37: OTG_FS; the STM32F412 platform has only a tag there), and the USB host terminal on it.
    /// </summary>
    public static RenodeMachine BlackPillUsb { get; } = BlackPill.WithUsbConsole("blackpill-f411-usb", "usb", """
        usb: USB.DesignWare_USB_OTG @ sysbus 0x50000000
            IRQ -> nvic@67
        """);

    /// <summary>
    /// The WeAct H743 with its console on its USB-C port (the board "weact-h743-usb"): <see cref="H743"/>, whose platform
    /// has the chip's second core already (stm32h7.repl's usb2, at 0x40080000, NVIC line 101) and whose PWR script
    /// answers USB33RDY, with the USB host terminal on usb2.
    /// </summary>
    public static RenodeMachine H743Usb { get; } = H743.WithUsbConsole("weact-h743-usb", "usb2");

    /// <summary>
    /// What the board keeps below the program, when a run has it (<see cref="WithSoftDeviceStandIn"/>): ChipSharp's stand-in
    /// for the SuperMini's MBR and SoftDevice; null for none, the program alone from its own table.
    /// </summary>
    public SoftDeviceStandIn? SoftDevice { get; init; }

    /// <summary>
    /// The nRF52840 SuperMini with what its bootloader keeps below the program (Bluetooth LE step 3; the specification is
    /// the first comment of Nrf52840BleRenodeTests.cs): ChipSharp's own stand-in for Nordic's MBR at 0x0, whose table the
    /// core starts with (the machine's VTOR is 0, as on the board) and which forwards each exception to the program's table
    /// at 0x26000 (or into the erased flash at 0x1000, with no SoftDevice), and answers the SoftDevice's calls as S140
    /// 6.1.1's headers say, writing a line for each into the run's events (<see cref="SoftDeviceStandIn"/>);
    /// <paramref name="info"/> at 0x3000, the SoftDevice's information structure (null: none, the flash erased);
    /// <paramref name="ramBase"/> the least APP_RAM_BASE its sd_ble_enable accepts; <paramref name="phone"/> a phone's
    /// script for the GATT peripheral (Bluetooth LE step 4: the PC stand-in's format, CHIPSHARP_BLE_SCRIPT's, and a few
    /// steps of the SoftDevice's own; <see cref="SoftDeviceStandIn.Phone"/>), null for no phone. A run loads it before the
    /// program.
    /// </summary>
    public RenodeMachine WithSoftDeviceStandIn(byte[]? info, uint ramBase, string? phone = null) => this with
    {
        Overlay = Overlay + "\n\n" + SoftDeviceStandIn.Overlay,
        VectorTable = 0,
        SoftDevice = new SoftDeviceStandIn(info, ramBase) { Phone = phone },
    };

    /// <summary>The boards with a Renode machine.</summary>
    public static IReadOnlyList<RenodeMachine> All { get; } = [BluePill, BlackPill, Nrf52840SuperMini, H743];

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

        foreach (var uart in Uarts.Where(uart => uart.Watch.Length > 0))
        {
            text.Append(CultureInfo.InvariantCulture,
                $"{uart.Watch}({uart.Port}, 0x{uart.BaudRegister:x}, {uart.ClockHz})\n");
        }

        if (Spis.Count > 0)
        {
            text.Append(RenodeScript.SpiWatch);
        }

        foreach (var spi in Spis)
        {
            text.Append(CultureInfo.InvariantCulture, $"chipsharp_watch_spi({spi.Bus}, 0x{spi.TransmitRegister:x})\n");
        }

        if (Dac is { } dac)
        {
            text.Append(RenodeScript.DacWatch);
            text.Append(CultureInfo.InvariantCulture,
                $"chipsharp_dac = ChipSharpDac(0x{dac.Address:x}, {dac.Pins[0]}, {dac.Pins[1]}, {dac.ReferenceVolts})\n");
        }

        if (SoftDevice is { } softDevice)
        {
            text.Append(softDevice.Script());
        }

        return text.ToString();
    }
}

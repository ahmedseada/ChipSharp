using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.Bus;
using ChipSharp.Simulators.Renode.Peripherals.DMA;
using ChipSharp.Simulators.Renode.Peripherals.GPIOPort;
using ChipSharp.Simulators.Renode.Peripherals.I2C;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Renode.Peripherals.Memory;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;
using ChipSharp.Simulators.Renode.Peripherals.MTD;
using ChipSharp.Simulators.Renode.Peripherals.SPI;
using ChipSharp.Simulators.Renode.Peripherals.Timers;
using ChipSharp.Simulators.Renode.Peripherals.UART;
using ChipSharp.Simulators.Renode.Peripherals.USB;

namespace ChipSharp.Simulators.Stm32.F411;

/// <summary>
/// The STM32F411's models, where they sit and how their lines meet, as Renode 1.17.1 makes the Black Pill: its
/// platforms/cpus/stm32f4.repl, then stm32f412.repl over it (Renode has no STM32F411 platform; ChipSharp's runs use its
/// STM32F412's), then ChipSharp's overlay (tests/scenarios/armv7m/machines/blackpill-f411.repl, and
/// blackpill-f411-usb.repl for the board whose console is the USB port; RenodeMachine.BlackPill and BlackPillUsb). Each
/// model is made in the order its entry is first declared in those files, a later declaration of the same name changing
/// the first (Renode's platform loader), so that the clock entries the models add as they are made run in Renode's order
/// when they fall due together. The connections then follow the same order (each entry's lines, each line's targets),
/// and where several sources reach one input the loader puts a CombinedInput between them, its inputs in that order
/// (<see cref="Stm32F411Connections"/>). ChipSharp's own code: the platform files' facts, cited by entry.
/// </summary>
internal sealed class Stm32F411Platform
{
    // the memories and the peripherals the core and the models reach, in the order they were made
    private readonly List<(string Name, IBusPeripheral Model, ulong Address, ulong Size)> _mappings = [];
    private readonly List<(string Name, IPeripheral Model)> _models = [];
    private readonly Machine _machine;

    /// <summary>
    /// The models of the Black Pill (<paramref name="usb"/>: of the board whose console is the USB port), on
    /// <paramref name="machine"/>, their interrupt lines reaching <paramref name="nvic"/>; <paramref name="memory"/> makes
    /// a memory of the given size (Renode's MappedMemory: bytes that read 0 until written, every width answered).
    /// </summary>
    public Stm32F411Platform(Machine machine, NVIC nvic, bool usb, Func<long, IMemory> memory)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(nvic);
        ArgumentNullException.ThrowIfNull(memory);
        _machine = machine;
        var m = machine;

        // stm32f4.repl, its entries in order
        Map("fsmcBank1", memory(0x10000000), 0x60000000);
        // the overlay: the STM32F411CE's 128 KB of SRAM and 512 KB of flash (the F412's 256 KB and 2 MB)
        Sram = Map("sram", memory(0x20000), 0x20000000);
        Flash = Map("flash", memory(0x80000), 0x08000000);
        FlashController = Map("flash_controller", new STM32F4_FlashController(m, Flash), 0x40023C00);
        // its second region, "optionBytes" (a Bus.BusMultiRegistration of 256 bytes)
        Map("flash_controller.optionBytes", new Stm32F4OptionBytes(FlashController), 0x1FFFC000, 0x100);
        // the overlay: USART1 clocked at 96 MHz (PCLK2); the others at the model's 8 MHz
        Usart1 = Map("usart1", new STM32_UART(m, 96000000), 0x40011000, 0x100);
        var usart2 = Map("usart2", new STM32_UART(m), 0x40004400, 0x100);
        var usart3 = Map("usart3", new STM32_UART(m), 0x40004800, 0x100);
        var uart4 = Map("uart4", new STM32_UART(m), 0x40004C00, 0x100);
        var uart5 = Map("uart5", new STM32_UART(m), 0x40005000, 0x100);
        // can1 and can2 (CAN.STMCAN at 0x40006400 and 0x40006800): not ported, no run reaches them; their addresses read 0
        // nvic: the chip's (NVIC at 0xE000E000, priorityMask 0xF0, SysTick at the overlay's 96 MHz); cpu: the core
        // (cortex-m4f, stm32f412.repl)
        var pwr = Map("pwr", new STM32_PWR(m), 0x40007000);
        // crc (STM32_CRC at 0x40023000): not ported
        Exti = Map("exti", new STM32F4_EXTI(m, numberOfOutputLines: 24), 0x40013C00);
        var nvicInput23 = Add("nvicInput23", new CombinedInput(5));
        var nvicInput40 = Add("nvicInput40", new CombinedInput(6));
        Ports =
        [
            Map("gpioPortA", new STM32_GPIOPort(m, 0xA8000000, 0x0C000000, 0x64000000, 16, [[5, 3], [7, 1, 3]]), 0x40020000, 0x400),
            Map("gpioPortB", new STM32_GPIOPort(m, 0x00000280, 0x000000C0, 0x00000100, 16,
                [[0, 1, 3], [1, 1, 3], [13, 1], [14, 1, 3], [15, 1, 3]]), 0x40020400, 0x400),
            Map("gpioPortC", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40020800, 0x400),
            Map("gpioPortD", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40020C00, 0x400),
            Map("gpioPortE", new STM32_GPIOPort(m, numberOfAFs: 16, invertedAFPins: [[8, 1], [10, 1], [12, 1]]), 0x40021000, 0x400),
            Map("gpioPortF", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40021400, 0x400),
            Map("gpioPortG", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40021800, 0x400),
            Map("gpioPortH", new STM32_GPIOPort(m, numberOfAFs: 16, invertedAFPins: [[13, 3], [14, 3], [15, 3]]), 0x40021C00, 0x400),
            Map("gpioPortI", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40022000, 0x400),
            Map("gpioPortJ", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40022400, 0x400),
            Map("gpioPortK", new STM32_GPIOPort(m, numberOfAFs: 16), 0x40022800, 0x400),
        ];
        // ethernet (SynopsysEthernetMAC at 0x40028000): not ported
        Map("rom1", memory(0xC000), 0x1FFF0000);
        Map("rom2", memory(0x3C00), 0x1FFFC400);
        var spi1 = Map("spi1", new STM32SPI(m, STM32Series.F4), 0x40013000);
        var spi2 = Map("spi2", new STM32SPI(m, STM32Series.F4), 0x40003800);
        var spi3 = Map("spi3", new STM32SPI(m, STM32Series.F4), 0x40003C00);
        var i2c1 = Map("i2c1", new STM32F1_I2C(m), 0x40005400);
        var i2c2 = Map("i2c2", new STM32F1_I2C(m), 0x40005800);
        var i2c3 = Map("i2c3", new STM32F1_I2C(m), 0x40005C00);
        var dma1 = Map("dma1", new STM32DMA(m), 0x40026000);
        var dma2 = Map("dma2", new STM32DMA(m), 0x40026400);
        // rng (STM32_RNG at 0x50060800): not ported
        Map("iwdg", new STM32_IndependentWatchdog(m, 32000, windowOption: false, defaultPrescaler: 0x4), 0x40003000);
        var rtc = Map("rtc", new STM32F4_RTC(m), 0x40002800);
        var rcc = Map("rcc", new STM32F4_RCC(m, rtc), 0x40023800);
        // TIM1 to TIM5 at the overlay's 96 MHz (TIM1's PCLK2, TIM2 to TIM5's PCLK1 times 2), TIM6, TIM7 and TIM12 to TIM14
        // at stm32f412.repl's 50 MHz, TIM8 to TIM11 at stm32f4.repl's 10 MHz; TIM2 and TIM5 of 32 bits (initialLimit)
        var timers = new (ulong Address, ulong Frequency, uint Limit)[]
        {
            (0x40010000, 96000000, 0xFFFF), (0x40000000, 96000000, 0xFFFFFFFF), (0x40000400, 96000000, 0xFFFF),
            (0x40000800, 96000000, 0xFFFF), (0x40000C00, 96000000, 0xFFFFFFFF), (0x40001000, 50000000, 0xFFFF),
            (0x40001400, 50000000, 0xFFFF), (0x40010400, 10000000, 0xFFFF), (0x40014000, 10000000, 0xFFFF),
            (0x40014400, 10000000, 0xFFFF), (0x40014800, 10000000, 0xFFFF), (0x40001800, 50000000, 0xFFFF),
            (0x40001C00, 50000000, 0xFFFF), (0x40002000, 50000000, 0xFFFF),
        };
        var timer = new STM32_Timer[timers.Length + 1];
        for (var i = 0; i < timers.Length; i++)
        {
            timer[i + 1] = Map($"timer{i + 1}", new STM32_Timer(m, timers[i].Frequency, timers[i].Limit), timers[i].Address);
        }

        // bitbandPeripherals and bitbandSram (Miscellaneous.BitBanding): not ported
        // stm32f412.repl's own entries
        var usart6 = Map("usart6", new STM32_UART(m), 0x40011400, 0x400);
        var spi5 = Map("spi5i2s5", new STM32SPI(m, STM32Series.F4), 0x40015000);
        var fmpi2c = Map("i2cfmp1", new STM32F7_I2C(m), 0x40006000);
        // the overlay: plain memory where the STM32F411's SYSCFG is.
        // Kept from Renode: Renode's STM32F412 platform has no SYSCFG, and ChipSharp's overlay puts an ArrayMemory there
        // (RenodeMachine.BlackPill: "syscfg: Memory.ArrayMemory @ sysbus 0x40013800", "size: 0x400"), so EXTICR reads
        // back what the runtime wrote and routes nothing: every port's pin n reaches EXTI's line n whatever it says (the
        // chip's EXTICR selects each line's port, RM0383 7.2.3 to 7.2.6).
        Map("syscfg", new ArrayMemory(0x400), 0x40013800);
        if (usb)
        {
            // blackpill-f411-usb.repl: Renode's DWC2 core where the STM32F411's OTG_FS is, and its USB host terminal on
            // the system bus with no address (the run registers it on the core at time 0: "usb_uart Register usb 0")
            Usb = Map("usb", new DesignWare_USB_OTG(m), 0x50000000);
            UsbUart = Add("usb_uart", new USB_UART(m));
        }

        // stm32f412.repl's init, which replaces stm32f4.repl's (its ApplySVD and three tags): seven tags, none with a value,
        // so each reads 0 and drops writes, as an address no model answers; USB_OTG_FS only where no model is (Renode
        // looks a tag up only when no peripheral answers)
        foreach (var (name, first, last) in Tags)
        {
            if (!(usb && name == "USB_OTG_FS"))
            {
                Map(name, new BusTag(name, (long)(last - first + 1), 0), first);
            }
        }

        // the connections, in the platform files' order
        var c = new Stm32F411Connections();
        c.Line(Usart1.IRQ, nvic, 37);
        c.Line(usart2.IRQ, nvic, 38);
        c.Line(usart3.IRQ, nvic, 39);
        c.Line(uart4.IRQ, nvic, 52);
        c.Line(uart5.IRQ, nvic, 53);
        // exti: [0-4] -> nvic@[6-10], [5-9] -> nvicInput23@[0-4], [10-15] -> nvicInput40@[0-5],
        // [16, 17, 18, 22] -> nvic@[1, 41, 42, 3]
        for (var i = 0; i <= 4; i++)
        {
            c.Line(Exti.Connections[i], nvic, 6 + i);
        }

        for (var i = 5; i <= 9; i++)
        {
            c.Line(Exti.Connections[i], nvicInput23, i - 5);
        }

        for (var i = 10; i <= 15; i++)
        {
            c.Line(Exti.Connections[i], nvicInput40, i - 10);
        }

        c.Line(Exti.Connections[16], nvic, 1);
        c.Line(Exti.Connections[17], nvic, 41);
        c.Line(Exti.Connections[18], nvic, 42);
        c.Line(Exti.Connections[22], nvic, 3);
        c.Line(nvicInput23.OutputLine, nvic, 23);
        c.Line(nvicInput40.OutputLine, nvic, 40);
        // each port: [0-15] -> exti@[0-15], then the timers' inputs its pins reach (stm32f4.repl's later block of the
        // same entry: the alternate functions' map)
        for (var p = 0; p < Ports.Length; p++)
        {
            for (var pin = 0; pin < 16; pin++)
            {
                c.Line(Ports[p].Connections[pin], Exti, pin);
            }

            foreach (var (pin, timerNumber, input) in TimerInputs[p])
            {
                c.Line(Ports[p].Connections[pin], timer[timerNumber], input);
            }
        }

        c.Line(spi1.IRQ, nvic, 35);
        c.Line(spi2.IRQ, nvic, 36);
        c.Line(spi2.DMAReceive, dma1, 3);
        c.Line(spi3.IRQ, nvic, 51);
        c.Line(i2c1.EventInterrupt, nvic, 31);
        c.Line(i2c1.ErrorInterrupt, nvic, 32);
        c.Line(i2c2.EventInterrupt, nvic, 33);
        c.Line(i2c2.ErrorInterrupt, nvic, 34);
        c.Line(i2c3.EventInterrupt, nvic, 72);
        c.Line(i2c3.ErrorInterrupt, nvic, 73);
        // dma1: [0-7] -> nvic@[11-17, 47]; dma2: [0-7] -> nvic@[56-60, 68-70]
        int[] dma1Lines = [11, 12, 13, 14, 15, 16, 17, 47];
        int[] dma2Lines = [56, 57, 58, 59, 60, 68, 69, 70];
        for (var i = 0; i < 8; i++)
        {
            c.Line(dma1.Connections[i], nvic, dma1Lines[i]);
        }

        for (var i = 0; i < 8; i++)
        {
            c.Line(dma2.Connections[i], nvic, dma2Lines[i]);
        }

        // rtc: AlarmIRQ -> nvic@41, where EXTI's line 17 is too (a CombinedInput); its WakeupIRQ is not connected
        c.Line(rtc.AlarmIRQ, nvic, 41);
        c.Line(rcc.Timer9Reset, timer[9], 255);
        // the timers: their interrupts, then the outputs of their channels to the pins' alternate functions (the later
        // block of the same entry)
        foreach (var (number, lines) in TimerInterrupts)
        {
            var t = timer[number];
            if (lines.Length == 1)
            {
                c.Line(t.IRQ, nvic, lines[0]);
            }
            else
            {
                // Break, Update, [Trigger, Commutation], CaptureCompare
                c.Line(t.BreakInterrupt, nvic, lines[0]);
                c.Line(t.UpdateInterrupt, nvic, lines[1]);
                c.Line(t.TriggerInterrupt, nvic, lines[2]);
                c.Line(t.CommutationInterrupt, nvic, lines[2]);
                c.Line(t.CaptureCompareInterrupt, nvic, lines[3]);
            }

            foreach (var (channel, port, pin, function) in TimerOutputs.Where(o => o.Timer == number).Select(o => (o.Channel, o.Port, o.Pin, o.Function)))
            {
                c.Line(t.Connections[channel], Ports[port], pin, function);
            }
        }

        c.Line(usart6.IRQ, nvic, 71);
        c.Line(spi5.IRQ, nvic, 85);
        c.Line(fmpi2c.EventInterrupt, nvic, 95);
        c.Line(fmpi2c.ErrorInterrupt, nvic, 96);
        if (Usb is not null)
        {
            c.Line(Usb.IRQ, nvic, 67);
        }

        c.Connect();
        _ = pwr;
    }

    /// <summary>The memories and the peripherals on the system bus, in the order they were made: name, model, address, size.</summary>
    public IReadOnlyList<(string Name, IBusPeripheral Model, ulong Address, ulong Size)> Mappings => _mappings;

    /// <summary>Every model, in the order it was made (the bus's and the ones on no address: the CombinedInputs, the USB host).</summary>
    public IReadOnlyList<(string Name, IPeripheral Model)> Models => _models;

    /// <summary>The SRAM: 128 KB at 0x20000000.</summary>
    public IMemory Sram { get; }

    /// <summary>The flash: 512 KB at 0x08000000.</summary>
    public IMemory Flash { get; }

    /// <summary>The flash interface (FLASH_ACR and the rest, at 0x40023C00), with the option bytes at 0x1FFFC000.</summary>
    public STM32F4_FlashController FlashController { get; }

    /// <summary>USART1, the console of the board <c>blackpill-f411</c> (PA9 TX, PA10 RX).</summary>
    public STM32_UART Usart1 { get; }

    /// <summary>EXTI, 24 lines.</summary>
    public STM32F4_EXTI Exti { get; }

    /// <summary>GPIO A to K, in order.</summary>
    public STM32_GPIOPort[] Ports { get; }

    /// <summary>The DWC2 USB core of the board <c>blackpill-f411-usb</c>; null on <c>blackpill-f411</c>.</summary>
    public DesignWare_USB_OTG? Usb { get; }

    /// <summary>Renode's USB host terminal on <see cref="Usb"/>, serial port 0 of <c>blackpill-f411-usb</c>; null on <c>blackpill-f411</c>.</summary>
    public USB_UART? UsbUart { get; }

    // stm32f412.repl's sysbus init: the tags' names and first and last addresses
    private static readonly (string Name, ulong First, ulong Last)[] Tags =
    [
        ("QuadSPI_control_register", 0xA0001000, 0xA0001FFF),
        ("FSMC_control_register", 0xA0000000, 0xA0000FFF),
        ("QuadSPI", 0x90000000, 0x9FFFFFFF),
        ("USB_OTG_FS", 0x50000000, 0x5003FFFF),
        ("DFSDM1", 0x40016000, 0x400163FF),
        ("SDIO", 0x40012C00, 0x40012FFF),
        ("WWDG", 0x40002C00, 0x40002FFF),
    ];

    // stm32f4.repl's timer entries: a timer's interrupt line, or TIM1's and TIM8's four (Break, Update, Trigger and
    // Commutation on one, CaptureCompare)
    private static readonly (int Timer, int[] Lines)[] TimerInterrupts =
    [
        (1, [24, 25, 26, 27]), (2, [28]), (3, [29]), (4, [30]), (5, [50]), (6, [54]), (7, [55]), (8, [43, 44, 45, 46]),
        (9, [24]), (10, [25]), (11, [26]), (12, [43]), (13, [44]), (14, [45]),
    ];

    // stm32f4.repl's alternate-function map, the timers' side: a timer's channel to a pin's alternate function (port 0
    // for A; "timerN: channel -> gpioPortX#pin@function | ..."), in the file's order
    private static readonly (int Timer, int Channel, int Port, int Pin, int Function)[] TimerOutputs =
    [
        (1, 0, 0, 8, 1), (1, 0, 4, 9, 1), (1, 0, 0, 7, 1), (1, 0, 1, 13, 1), (1, 0, 4, 8, 1),
        (1, 1, 0, 9, 1), (1, 1, 4, 11, 1), (1, 1, 1, 0, 1), (1, 1, 1, 14, 1), (1, 1, 4, 10, 1),
        (1, 2, 0, 10, 1), (1, 2, 4, 13, 1), (1, 2, 1, 1, 1), (1, 2, 1, 15, 1), (1, 2, 4, 12, 1),
        (1, 3, 0, 11, 1), (1, 3, 4, 14, 1),
        (2, 0, 0, 0, 1), (2, 0, 0, 5, 1), (2, 0, 0, 15, 1),
        (2, 1, 0, 1, 1), (2, 1, 1, 3, 1),
        (2, 2, 0, 2, 1), (2, 2, 1, 10, 1),
        (2, 3, 0, 3, 1), (2, 3, 1, 11, 1),
        (3, 0, 0, 6, 2), (3, 0, 1, 4, 2), (3, 0, 2, 6, 2),
        (3, 1, 0, 7, 2), (3, 1, 1, 5, 2), (3, 1, 2, 7, 2),
        (3, 2, 1, 0, 2), (3, 2, 2, 8, 2),
        (3, 3, 1, 1, 2), (3, 3, 2, 9, 2),
        (4, 0, 1, 6, 2), (4, 0, 3, 12, 2),
        (4, 1, 1, 7, 2), (4, 1, 3, 13, 2),
        (4, 2, 1, 8, 2), (4, 2, 3, 14, 2),
        (4, 3, 1, 9, 2), (4, 3, 3, 15, 2),
        (5, 0, 0, 0, 2), (5, 0, 7, 10, 2),
        (5, 1, 0, 1, 2), (5, 1, 7, 11, 2),
        (5, 2, 0, 2, 2), (5, 2, 7, 12, 2),
        (5, 3, 0, 3, 2), (5, 3, 8, 0, 2),
        (8, 0, 2, 6, 3), (8, 0, 8, 5, 3), (8, 0, 0, 5, 3), (8, 0, 0, 7, 3), (8, 0, 7, 13, 3),
        (8, 1, 2, 7, 3), (8, 1, 8, 6, 3), (8, 1, 1, 0, 3), (8, 1, 1, 14, 3), (8, 1, 7, 14, 3),
        (8, 2, 2, 8, 3), (8, 2, 8, 7, 3), (8, 2, 1, 1, 3), (8, 2, 1, 15, 3), (8, 2, 7, 15, 3),
        (8, 3, 2, 9, 3), (8, 3, 8, 2, 3),
        (9, 0, 0, 2, 3), (9, 0, 4, 5, 3),
        (9, 1, 0, 3, 3), (9, 1, 4, 6, 3),
        (10, 0, 1, 8, 3), (10, 0, 5, 6, 3),
        (11, 0, 1, 9, 3), (11, 0, 5, 7, 3),
        (12, 0, 1, 14, 9), (12, 0, 7, 6, 9),
        (12, 1, 1, 15, 9), (12, 1, 7, 9, 9),
        (13, 0, 0, 6, 9), (13, 0, 5, 8, 9),
        (14, 0, 0, 7, 9), (14, 0, 5, 9, 9),
    ];

    // stm32f4.repl's alternate-function map, the pins' side, by port (A to K): a pin to a timer's input ("gpioPortX: pin
    // -> timerN@input | ..."), in the file's order
    private static readonly (int Pin, int Timer, int Input)[][] TimerInputs =
    [
        // A
        [
            (0, 2, 0), (0, 5, 0), (1, 2, 1), (1, 5, 1), (2, 2, 2), (2, 5, 2), (2, 9, 0), (3, 2, 3), (3, 5, 3), (3, 9, 1),
            (5, 2, 0), (5, 8, 0), (6, 3, 0), (6, 13, 0), (7, 1, 0), (7, 3, 1), (7, 8, 0), (7, 14, 0), (8, 1, 0),
            (9, 1, 1), (10, 1, 2), (11, 1, 3), (15, 2, 0),
        ],
        // B
        [
            (0, 1, 1), (0, 3, 2), (0, 8, 1), (1, 1, 2), (1, 3, 3), (1, 8, 2), (3, 2, 1), (4, 3, 0), (5, 3, 1), (6, 4, 0),
            (7, 4, 1), (8, 4, 2), (8, 10, 0), (9, 4, 3), (9, 11, 0), (10, 2, 2), (11, 2, 3), (13, 1, 0), (14, 1, 1),
            (14, 8, 1), (14, 12, 0), (15, 1, 2), (15, 8, 2), (15, 12, 1),
        ],
        // C
        [(6, 3, 0), (6, 8, 0), (7, 3, 1), (7, 8, 1), (8, 3, 2), (8, 8, 2), (9, 3, 3), (9, 8, 3)],
        // D
        [(12, 4, 0), (13, 4, 1), (14, 4, 2), (15, 4, 3)],
        // E
        [(5, 9, 0), (6, 9, 1), (8, 1, 0), (9, 1, 0), (10, 1, 1), (11, 1, 1), (12, 1, 2), (13, 1, 2), (14, 1, 3)],
        // F
        [(6, 10, 0), (7, 11, 0), (8, 13, 0), (9, 14, 0)],
        // G
        [],
        // H
        [(6, 12, 0), (9, 12, 1), (10, 5, 0), (11, 5, 1), (12, 5, 2), (13, 8, 0), (14, 8, 1), (15, 8, 2)],
        // I
        [(0, 5, 3), (2, 8, 3), (5, 8, 0), (6, 8, 1), (7, 8, 2)],
        // J
        [],
        // K
        [],
    ];

    private T Map<T>(string name, T model, ulong address) where T : IBusPeripheral, IKnownSize =>
        Map(name, model, address, (ulong)model.Size);

    private T Map<T>(string name, T model, ulong address, ulong size) where T : IBusPeripheral
    {
        _mappings.Add((name, model, address, size));
        _models.Add((name, model));
        return model;
    }

    private T Add<T>(string name, T model) where T : IPeripheral
    {
        _models.Add((name, model));
        return model;
    }
}

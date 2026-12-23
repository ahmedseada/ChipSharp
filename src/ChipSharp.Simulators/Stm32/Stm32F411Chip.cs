using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Renode.Peripherals;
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
using ChipSharp.Simulators.Stm32.F411;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// The STM32F411CE of the Black Pill as ChipSharp's Renode machines have it (tests/scenarios/armv7m/machines/
/// blackpill-f411.repl and blackpill-f411-usb.repl; tests/ChipSharp.Tests/Renode/RenodeMachine.cs, BlackPill and
/// BlackPillUsb). Renode 1.17.1 has no STM32F411 platform: the machine is its STM32F412 (platforms/cpus/stm32f412.repl
/// over stm32f4.repl) with ChipSharp's overlay, and this chip is that machine, model for model, at the same addresses,
/// made in the order the platform files first declare each entry (so the clock entries the models add as they are made
/// run in Renode's order when they fall due together) and wired the same way:
/// <list type="bullet">
/// <item>the memories: the FSMC's bank 1 (256 MB from 60000000, hexadecimal), the SRAM (the overlay's 128 KB from
/// 20000000, the F411's), the flash (the overlay's 512 KB from 08000000, the F411's) with the F4's flash interface and its
/// option bytes, and the platform's two system memories (48 KB from 1FFF0000, 15 KB from 1FFFC400), all reading 0 until
/// written;</item>
/// <item>USART1 to UART5 (USART1 clocked at 96 MHz by the overlay, the others at the model's 8 MHz), the NVIC (SysTick
/// at the overlay's 96 MHz, 4 priority bits) and the Cortex-M4F, PWR, the EXTI (24 lines) and its two CombinedInputs,
/// GPIO A to K, SPI1 to SPI3, I2C1 to I2C3, DMA1 and DMA2, the IWDG (32 kHz, no window, a prescaler of 4 at reset; its
/// reset of the machine at the next synced state), the RTC (whose alarm reaches NVIC 41 with EXTI's line 17) and the RCC
/// that switches it, TIM1 to TIM14 (TIM1 to TIM5 at the overlay's 96 MHz, TIM6, TIM7 and TIM12 to TIM14 at the F412's
/// 50 MHz, TIM8 to TIM11 at the F4's 10 MHz; TIM2 and TIM5 of 32 bits), the F412's USART6, SPI5 and FMPI2C, and their
/// connections in the platform files' order (<see cref="Connections"/>);</item>
/// <item>the F412's tags (QuadSPI, FSMC, USB OTG FS, DFSDM1, SDIO, WWDG), which read 0;</item>
/// <item>the overlay's SYSCFG, plain memory (ArrayMemory, 1 KB from 40013800);</item>
/// <item>on the board blackpill-f411-usb (blackpill-f411-usb.repl), Renode's DWC2 USB core where the F411's OTG FS is
/// (50000000, its interrupt on NVIC 67) in place of the tag, and Renode's USB host terminal on it, registered at time 0
/// (the run's <c>usb_uart Register usb 0</c>), which is serial port 0.</item>
/// </list>
/// Not ported, as no run reaches them (their addresses read 0): the F4's two bxCAN controllers, CRC, Ethernet and RNG, and
/// its bit-banding. The watches are blackpill-f411.py's (GPIO A, B and C, USART1's BRR) or blackpill-f411-usb.py's (the
/// same ports), and on both SPI1's transmit register (RenodeMachine.BlackPill's Spis). Serial port 0 is USART1, or the USB
/// host terminal on blackpill-f411-usb.
/// <para>
/// Where Renode's F412 machine differs from the STM32F411 (ST's RM0383 Rev 4 and DS10314), kept from Renode, as the
/// recorded runs have it: the F411 has no FSMC (RM0383 2.3, Table 1), its system memory is 30 KB from 1FFF0000 and holds
/// ST's bootloader, there is nothing at 1FFFC400, and its option bytes are 16 bytes (Table 4); it has no USART3, UART4,
/// UART5, TIM6, TIM7, TIM8, TIM12, TIM13, TIM14, GPIO F, G, I, J or K, and no FMPI2C, QuadSPI or DFSDM1 (Table 1); it
/// has an SPI4 at 40013400, an ADC at 40012000 and a CRC unit, which read 0 here, and an SDIO and a WWDG, which are tags;
/// its EXTI has 23 lines, line 21 (the RTC's tamper and time stamp) reaching NVIC 2 and line 22 (the RTC's wakeup)
/// reaching NVIC 3 from the RTC (RM0383 10.2.5, Table 37: Renode connects neither source), and the RTC's alarm reaches
/// NVIC 41 only through EXTI's line 17 (Renode's reaches it directly, whatever EXTI's masks say); SYSCFG's EXTICR picks
/// each line's port (RM0383 7.2.3 to 7.2.6: here every port's pin n reaches line n, ORed); TIM9 to TIM11 count at
/// PCLK2's 96 MHz with the start-up's clocks, USART2 at PCLK1's 48 MHz and USART6 at PCLK2's 96 MHz (RM0383 6.2), not
/// 10 and 8 MHz; the OTG FS (blackpill-f411) is a peripheral, not a tag. The models' own departures from RM0383 are the
/// contract's (docs/contributing/chipsim-arm.md).
/// </para>
/// </summary>
public sealed class Stm32F411Chip : Stm32Chip
{
    /// <summary>The boards this chip runs: blackpill-f411 (its console on USART1) and blackpill-f411-usb (on the USB port).</summary>
    public static IReadOnlyList<string> Boards { get; } = ["blackpill-f411", "blackpill-f411-usb"];

    // platforms/cpus/stm32f4.repl's connection lines, then stm32f412.repl's, in their order (a later block of an entry
    // joins its first declaration: Stm32Wiring), the NVIC's "IRQ -> cpu@0" left out (the core reads the NVIC's line
    // itself), and so are those of can1, can2, ethernet and rng, which are not ported
    private const string Connections = """
        usart1:
            -> nvic@37
        usart2:
            -> nvic@38
        usart3:
            -> nvic@39
        uart4:
            -> nvic@52
        uart5:
            -> nvic@53
        exti:
            [0-4] -> nvic@[6-10]
            [5-9] -> nvicInput23@[0-4]
            [10-15] -> nvicInput40@[0-5]
            [16, 17, 18, 22] -> nvic@[1, 41, 42, 3]
        nvicInput23:
            -> nvic@23
        nvicInput40:
            -> nvic@40
        gpioPortA:
            [0-15] -> exti@[0-15]
        gpioPortB:
            [0-15] -> exti@[0-15]
        gpioPortC:
            [0-15] -> exti@[0-15]
        gpioPortD:
            [0-15] -> exti@[0-15]
        gpioPortE:
            [0-15] -> exti@[0-15]
        gpioPortF:
            [0-15] -> exti@[0-15]
        gpioPortG:
            [0-15] -> exti@[0-15]
        gpioPortH:
            [0-15] -> exti@[0-15]
        gpioPortI:
            [0-15] -> exti@[0-15]
        gpioPortJ:
            [0-15] -> exti@[0-15]
        gpioPortK:
            [0-15] -> exti@[0-15]
        spi1:
            IRQ->nvic@35
        spi2:
            IRQ->nvic@36
            DMAReceive->dma1@3
        spi3:
            IRQ->nvic@51
        i2c1:
            EventInterrupt -> nvic@31
            ErrorInterrupt -> nvic@32
        i2c2:
            EventInterrupt -> nvic@33
            ErrorInterrupt -> nvic@34
        i2c3:
            EventInterrupt -> nvic@72
            ErrorInterrupt -> nvic@73
        dma1:
            [0-7] -> nvic@[11-17,47]
        dma2:
            [0-7] -> nvic@[56-60,68-70]
        rtc:
            AlarmIRQ -> nvic@41
        rcc:
            Timer9Reset -> timer9@255
        timer1:
            BreakInterrupt -> nvic@24
            UpdateInterrupt -> nvic@25
            [TriggerInterrupt, CommutationInterrupt] -> nvic@[26, 26]
            CaptureCompareInterrupt -> nvic@27
        timer2:
            -> nvic@28
        timer3:
            -> nvic@29
        timer4:
            -> nvic@30
        timer5:
            -> nvic@50
        timer6:
            -> nvic@54
        timer7:
            -> nvic@55
        timer8:
            BreakInterrupt -> nvic@43
            UpdateInterrupt -> nvic@44
            [TriggerInterrupt, CommutationInterrupt] -> nvic@[45, 45]
            CaptureCompareInterrupt -> nvic@46
        timer9:
            -> nvic@24
        timer10:
            -> nvic@25
        timer11:
            -> nvic@26
        timer12:
            -> nvic@43
        timer13:
            -> nvic@44
        timer14:
            -> nvic@45
        timer1:
            0 -> gpioPortA#08@01 | gpioPortE#09@01 | gpioPortA#07@01 | gpioPortB#13@01 | gpioPortE#08@01
            1 -> gpioPortA#09@01 | gpioPortE#11@01 | gpioPortB#00@01 | gpioPortB#14@01 | gpioPortE#10@01
            2 -> gpioPortA#10@01 | gpioPortE#13@01 | gpioPortB#01@01 | gpioPortB#15@01 | gpioPortE#12@01
            3 -> gpioPortA#11@01 | gpioPortE#14@01
        timer2:
            0 -> gpioPortA#00@01 | gpioPortA#05@01 | gpioPortA#15@01
            1 -> gpioPortA#01@01 | gpioPortB#03@01
            2 -> gpioPortA#02@01 | gpioPortB#10@01
            3 -> gpioPortA#03@01 | gpioPortB#11@01
        timer3:
            0 -> gpioPortA#06@02 | gpioPortB#04@02 | gpioPortC#06@02
            1 -> gpioPortA#07@02 | gpioPortB#05@02 | gpioPortC#07@02
            2 -> gpioPortB#00@02 | gpioPortC#08@02
            3 -> gpioPortB#01@02 | gpioPortC#09@02
        timer4:
            0 -> gpioPortB#06@02 | gpioPortD#12@02
            1 -> gpioPortB#07@02 | gpioPortD#13@02
            2 -> gpioPortB#08@02 | gpioPortD#14@02
            3 -> gpioPortB#09@02 | gpioPortD#15@02
        timer5:
            0 -> gpioPortA#00@02 | gpioPortH#10@02
            1 -> gpioPortA#01@02 | gpioPortH#11@02
            2 -> gpioPortA#02@02 | gpioPortH#12@02
            3 -> gpioPortA#03@02 | gpioPortI#00@02
        timer8:
            0 -> gpioPortC#06@03 | gpioPortI#05@03 | gpioPortA#05@03 | gpioPortA#07@03 | gpioPortH#13@3
            1 -> gpioPortC#07@03 | gpioPortI#06@03 | gpioPortB#00@03 | gpioPortB#14@03 | gpioPortH#14@3
            2 -> gpioPortC#08@03 | gpioPortI#07@03 | gpioPortB#01@03 | gpioPortB#15@03 | gpioPortH#15@3
            3 -> gpioPortC#09@03 | gpioPortI#02@03
        timer9:
            0 -> gpioPortA#02@03 | gpioPortE#05@03
            1 -> gpioPortA#03@03 | gpioPortE#06@03
        timer10:
            0 -> gpioPortB#08@03 | gpioPortF#06@03
        timer11:
            0 -> gpioPortB#09@03 | gpioPortF#07@03
        timer12:
            0 -> gpioPortB#14@09 | gpioPortH#06@09
            1 -> gpioPortB#15@09 | gpioPortH#09@09
        timer13:
            0 -> gpioPortA#06@09 | gpioPortF#08@09
        timer14:
            0 -> gpioPortA#07@09 | gpioPortF#09@09
        gpioPortA:
            0 -> timer2@00 | timer5@00
            1 -> timer2@01 | timer5@01
            2 -> timer2@02 | timer5@02 | timer9@00
            3 -> timer2@03 | timer5@03 | timer9@01
            5 -> timer2@00 | timer8@00
            6 -> timer3@00 | timer13@00
            7 -> timer1@00 | timer3@01 | timer8@00 | timer14@00
            8 -> timer1@00
            9 -> timer1@01
            10 -> timer1@02
            11 -> timer1@03
            15 -> timer2@00
        gpioPortB:
            0 -> timer1@01 | timer3@02 | timer8@01
            1 -> timer1@02 | timer3@03 | timer8@02
            3 -> timer2@01
            4 -> timer3@00
            5 -> timer3@01
            6 -> timer4@00
            7 -> timer4@01
            8 -> timer4@02 | timer10@00
            9 -> timer4@03 | timer11@00
            10 -> timer2@02
            11 -> timer2@03
            13 -> timer1@00
            14 -> timer1@01 | timer8@01 | timer12@00
            15 -> timer1@02 | timer8@02 | timer12@01
        gpioPortC:
            6 -> timer3@00 | timer8@00
            7 -> timer3@01 | timer8@01
            8 -> timer3@02 | timer8@02
            9 -> timer3@03 | timer8@03
        gpioPortD:
            12 -> timer4@00
            13 -> timer4@01
            14 -> timer4@02
            15 -> timer4@03
        gpioPortE:
            5 -> timer9@00
            6 -> timer9@01
            8 -> timer1@00
            9 -> timer1@00
            10 -> timer1@01
            11 -> timer1@01
            12 -> timer1@02
            13 -> timer1@02
            14 -> timer1@03
        gpioPortF:
            6 -> timer10@00
            7 -> timer11@00
            8 -> timer13@00
            9 -> timer14@00
        gpioPortH:
            6 -> timer12@00
            9 -> timer12@01
            10 -> timer5@00
            11 -> timer5@01
            12 -> timer5@02
            13 -> timer8@00
            14 -> timer8@01
            15 -> timer8@02
        gpioPortI:
            0 -> timer5@03
            2 -> timer8@03
            5 -> timer8@00
            6 -> timer8@01
            7 -> timer8@02
        usart6:
            -> nvic@71
        spi5i2s5:
            IRQ -> nvic@85
        i2cfmp1:
            EventInterrupt -> nvic@95
            ErrorInterrupt -> nvic@96
        """;

    // blackpill-f411-usb.repl's own connection
    private const string UsbConnections = """
        usb:
            IRQ -> nvic@67
        """;

    // stm32f412.repl's sysbus init (which replaces stm32f4.repl's: its ApplySVD and its three tags are not Renode's for
    // this machine, read from Renode 1.17.1 itself: 50000010 reads 0, not stm32f4.repl's 80000000): the tags' names and
    // their first and last addresses, none with a value
    private static readonly (string Name, uint First, uint Last)[] Tags =
    [
        ("QuadSPI_control_register", 0xA0001000, 0xA0001FFF),
        ("FSMC_control_register", 0xA0000000, 0xA0000FFF),
        ("QuadSPI", 0x90000000, 0x9FFFFFFF),
        ("USB_OTG_FS", 0x50000000, 0x5003FFFF),
        ("DFSDM1", 0x40016000, 0x400163FF),
        ("SDIO", 0x40012C00, 0x40012FFF),
        ("WWDG", 0x40002C00, 0x40002FFF),
    ];

    private readonly STM32_GPIOPort[] _watched;
    private readonly bool _usb;

    /// <summary>The Black Pill's STM32F411 for <paramref name="board"/>, one of <see cref="Boards"/>.</summary>
    public Stm32F411Chip(string board = "blackpill-f411")
        : base(CortexMProfile.CortexM4F, systickFrequency: 96_000_000, vectorTable: 0x08000000)
    {
        if (!Boards.Contains(board))
        {
            throw new ArgumentException($"The STM32F411 runs the boards {string.Join(", ", Boards)}, not '{board}'.", nameof(board));
        }

        Board = board;
        var usb = _usb = board == "blackpill-f411-usb";
        var m = Machine;

        // stm32f4.repl's entries in order, with stm32f412.repl's and the overlay's changes
        AddMemory("fsmcBank1", 0x60000000, 0x10000000);
        AddMemory("sram", 0x20000000, 0x20000);
        var flash = AddMemory("flash", 0x08000000, 0x80000);
        var flashController = Add("flash_controller", new STM32F4_FlashController(m, flash), 0x40023C00);
        // its second region (a Bus.BusMultiRegistration "optionBytes" of 256 bytes)
        Add("flash_controller_optionBytes", new Stm32F4OptionBytes(flashController), 0x1FFFC000, 0x100);
        var usart1 = Add("usart1", new STM32_UART(m, 96_000_000), 0x40011000, 0x100);
        Add("usart2", new STM32_UART(m), 0x40004400, 0x100);
        Add("usart3", new STM32_UART(m), 0x40004800, 0x100);
        Add("uart4", new STM32_UART(m), 0x40004C00, 0x100);
        Add("uart5", new STM32_UART(m), 0x40005000, 0x100);
        Add("nvic", Nvic, NvicAddress, 0x1000);
        AddCpu("cpu");
        Add("pwr", new STM32_PWR(m), 0x40007000);
        Add("exti", new STM32F4_EXTI(m, numberOfOutputLines: 24), 0x40013C00);
        Add("nvicInput23", new CombinedInput(5));
        Add("nvicInput40", new CombinedInput(6));
        var ports = new STM32_GPIOPort[11];
        for (var i = 0; i < ports.Length; i++)
        {
            var model = (char)('A' + i) switch
            {
                'A' => new STM32_GPIOPort(m, 0xA8000000, 0x0C000000, 0x64000000, 16, [[5, 3], [7, 1, 3]]),
                'B' => new STM32_GPIOPort(m, 0x00000280, 0x000000C0, 0x00000100, 16, [[0, 1, 3], [1, 1, 3], [13, 1], [14, 1, 3], [15, 1, 3]]),
                'E' => new STM32_GPIOPort(m, numberOfAFs: 16, invertedAFPins: [[8, 1], [10, 1], [12, 1]]),
                'H' => new STM32_GPIOPort(m, numberOfAFs: 16, invertedAFPins: [[13, 3], [14, 3], [15, 3]]),
                _ => new STM32_GPIOPort(m, numberOfAFs: 16),
            };
            ports[i] = Add($"gpioPort{(char)('A' + i)}", model, 0x40020000 + (ulong)(0x400 * i), 0x400);
        }

        AddMemory("rom1", 0x1FFF0000, 0xC000);
        AddMemory("rom2", 0x1FFFC400, 0x3C00);
        Add("spi1", new STM32SPI(m, STM32Series.F4), 0x40013000);
        Add("spi2", new STM32SPI(m, STM32Series.F4), 0x40003800);
        Add("spi3", new STM32SPI(m, STM32Series.F4), 0x40003C00);
        Add("i2c1", new STM32F1_I2C(m), 0x40005400);
        Add("i2c2", new STM32F1_I2C(m), 0x40005800);
        Add("i2c3", new STM32F1_I2C(m), 0x40005C00);
        Add("dma1", new STM32DMA(m), 0x40026000);
        Add("dma2", new STM32DMA(m), 0x40026400);
        Add("iwdg", new STM32_IndependentWatchdog(m, 32000, windowOption: false, defaultPrescaler: 0x4), 0x40003000);
        var rtc = Add("rtc", new STM32F4_RTC(m), 0x40002800);
        Add("rcc", new STM32F4_RCC(m, rtc), 0x40023800);
        // TIM1 to TIM5 at the overlay's 96 MHz, TIM6, TIM7 and TIM12 to TIM14 at stm32f412.repl's 50 MHz, TIM8 to TIM11 at
        // stm32f4.repl's 10 MHz; initialLimit 0xFFFFFFFF for TIM2 and TIM5, 0xFFFF for the others
        var timers = new (ulong Address, ulong Frequency, uint Limit)[]
        {
            (0x40010000, 96_000_000, 0xFFFF), (0x40000000, 96_000_000, 0xFFFFFFFF), (0x40000400, 96_000_000, 0xFFFF),
            (0x40000800, 96_000_000, 0xFFFF), (0x40000C00, 96_000_000, 0xFFFFFFFF), (0x40001000, 50_000_000, 0xFFFF),
            (0x40001400, 50_000_000, 0xFFFF), (0x40010400, 10_000_000, 0xFFFF), (0x40014000, 10_000_000, 0xFFFF),
            (0x40014400, 10_000_000, 0xFFFF), (0x40014800, 10_000_000, 0xFFFF), (0x40001800, 50_000_000, 0xFFFF),
            (0x40001C00, 50_000_000, 0xFFFF), (0x40002000, 50_000_000, 0xFFFF),
        };
        for (var i = 0; i < timers.Length; i++)
        {
            Add($"timer{i + 1}", new STM32_Timer(m, timers[i].Frequency, timers[i].Limit), timers[i].Address);
        }

        // stm32f412.repl's own entries
        Add("usart6", new STM32_UART(m), 0x40011400, 0x400);
        Add("spi5i2s5", new STM32SPI(m, STM32Series.F4), 0x40015000);
        Add("i2cfmp1", new STM32F7_I2C(m), 0x40006000);

        // the overlay's SYSCFG.
        // Kept from Renode: Renode's STM32F412 platform has no SYSCFG, and ChipSharp's overlay puts plain memory there
        // (RenodeMachine.BlackPill: "syscfg: Memory.ArrayMemory @ sysbus 0x40013800", "size: 0x400"), so that EXTICR
        // reads back what the runtime wrote, which its pin event looks at; it routes nothing: every port's pin n reaches
        // EXTI's line n whatever it says (the chip's EXTICR picks each line's port, RM0383 7.2.3 to 7.2.6).
        Add("syscfg", new ArrayMemory(0x400), 0x40013800);
        DesignWare_USB_OTG? usbCore = null;
        USB_UART? usbUart = null;
        if (usb)
        {
            // blackpill-f411-usb.repl: Renode's DWC2 core where the F411's OTG FS is, and its USB host terminal on the
            // system bus with no address
            usbCore = Add("usb", new DesignWare_USB_OTG(m), 0x50000000);
            usbUart = Add("usb_uart", new USB_UART(m));
        }

        // the tags (a tag answers only where no model does: Renode looks one up when no peripheral answers, so the USB
        // core takes USB_OTG_FS's place on blackpill-f411-usb)
        foreach (var (name, first, last) in Tags.Where(tag => !(usb && tag.Name == "USB_OTG_FS")))
        {
            Add(name, new BusTag(name, last - first + 1L, 0), first);
        }

        Wire(usb ? Connections + "\n" + UsbConnections : Connections);
        _watched = [ports[0], ports[1], ports[2]];
        if (usbUart is not null)
        {
            // the run's "usb_uart Register usb 0", which Renode's monitor gives once the platform is wired, after the
            // include of the watches: here at the same time 0, before any instruction, as neither the program's load nor
            // the watches touch the USB models
            usbUart.Register(usbCore!, 0);
        }

        AddSerialPort(0, usbUart is not null ? usbUart : usart1);
    }

    /// <summary>The board: blackpill-f411 or blackpill-f411-usb.</summary>
    public string Board { get; }

    public override string Name => "STM32F411";

    // tests/scenarios/armv7m/machines/blackpill-f411.py: GPIO A, B and C (pins 0 to 47), then USART1's BRR with its 96 MHz;
    // blackpill-f411-usb.py: the same ports, no speed register (its console is the USB port); then, on both, SPI1's DR,
    // its transmit register (RenodeMachine.BlackPill's Spis: bus 0)
    protected override void AttachWatches(Stm32Watches watches)
    {
        ArgumentNullException.ThrowIfNull(watches);
        watches.Port(_watched[0], 0x40020000, 0);
        watches.Port(_watched[1], 0x40020400, 16);
        watches.Port(_watched[2], 0x40020800, 32);
        if (!_usb)
        {
            watches.Baud(0, 0x40011008, 96_000_000);
        }

        watches.Spi(0, 0x4001300C);
    }
}

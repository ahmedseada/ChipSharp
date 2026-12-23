using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Peripherals.DMA;
using ChipSharp.Simulators.Renode.Peripherals.GPIOPort;
using ChipSharp.Simulators.Renode.Peripherals.I2C;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Renode.Peripherals.Miscellaneous;
using ChipSharp.Simulators.Renode.Peripherals.Timers;
using ChipSharp.Simulators.Renode.Peripherals.UART;
using ChipSharp.Simulators.Stm32.Peripherals;

namespace ChipSharp.Simulators.Stm32;

/// <summary>
/// The STM32F103 of the Blue Pill as ChipSharp's Renode machine has it (tests/scenarios/armv7m/machines/bluepill.repl:
/// Renode 1.17.1's platforms/cpus/stm32f103.repl with ChipSharp's overlay, tests/ChipSharp.Tests/Renode/RenodeMachine.cs,
/// BluePill), model for model, at the same addresses, wired the same way:
/// <list type="bullet">
/// <item>the memories: the FSMC's bank 1 (256 MB from 60000000, hexadecimal), the SRAM (256 MB from 20000000, not the
/// chip's 20 KB) and the flash (512 MB from address 0: the program's flash at 08000000 is in it, but address 0 is not the
/// same bytes; the core's vector table is the program's, at 08000000);</item>
/// <item>USART1 to USART5 (USART1 clocked at 72 MHz by the overlay, the others at the platform's 8 MHz), the Cortex-M3
/// with the NVIC (SysTick at 72 MHz, 4 priority bits), I2C1 and I2C2, the EXTI (19 lines) and its two CombinedInputs,
/// GPIO A to G with the AFIO, TIM1 to TIM14 (TIM1 to TIM4 at 72 MHz by the overlay, the others at 10 MHz; all 16
/// bits), DMA1 (7 channels) and DMA2 (5), and their connections in the platform's order;</item>
/// <item>the overlay's RCC (two tags, <see cref="BusTag.Stm32F103Rcc"/>: the platform has no RCC model) and its flash
/// interface (<see cref="Stm32F103FlashInterface"/>, ChipSharp's own model of the overlay's Python peripheral);</item>
/// <item>nothing at the USB device's place (40005C00): Renode's STM32F103 has no USB device, so a program built for the
/// board bluepill-usb waits for its port for ever, as its Renode runs do; nor at the CAN's, the SPIs' or the RTC's.</item>
/// </list>
/// Beyond Renode, ChipSharp's own: ADC1 and ADC2 (<see cref="Stm32F1Adc"/>, from RM0008 chapter 11) at 40012400 and
/// 40012800, their interrupts together on NVIC line 18 (ADC1_2, RM0008 Table 63), ADC1's DMA request on DMA1's channel 1
/// (RM0008 Table 78), the EXTI lines 11 and 15 and the timers' channel outputs as their external triggers (RM0008 Tables
/// 67 and 68; TIM3's, TIM1's, TIM2's and TIM4's TRGO are not lines of Renode's timer and stay unwired); no recorded run
/// reaches them. The watches are bluepill.py's: GPIO A, B and C, and USART1's BRR. Serial port 0 is USART1.
/// </summary>
public sealed class Stm32F103Chip : Stm32Chip, IStm32F103FlashBus
{
    /// <summary>The boards this chip runs: their machines are the same (RenodeMachine's BluePill, under another name for bluepill-usb).</summary>
    public static IReadOnlyList<string> Boards { get; } = ["bluepill", "bluepill-usb"];

    // platforms/cpus/stm32f103.repl's connections, in its order (its line "IRQ -> cpu@0" of the NVIC left out: the core
    // reads the NVIC's IRQ line itself), then ChipSharp's ADCs
    private const string Connections = """
        usart1:
            -> nvic@37
            DMARequest -> dma1@4 | dma1@5
        usart2:
            -> nvic@38
            DMARequest -> dma1@6 | dma1@7
        usart3:
            -> nvic@39
            DMARequest -> dma1@2 | dma1@3
        usart4:
            -> nvic@52
            DMARequest -> dma2@3 | dma2@5
        usart5:
            -> nvic@53
        nvic:
        cpu:
        i2c1:
            EventInterrupt -> nvic@31
            ErrorInterrupt -> nvic@32
            TxDMARequest -> dma1@6
            RxDMARequest -> dma1@7
        i2c2:
            EventInterrupt -> nvic@33
            ErrorInterrupt -> nvic@34
            TxDMARequest -> dma1@4
            RxDMARequest -> dma1@5
        exti:
            [0-4] -> nvic@[6-10]
            [5-9] -> nvicInput23@[0-4]
            [10-15] -> nvicInput40@[0-5]
        nvicInput23:
            -> nvic@23
        nvicInput40:
            -> nvic@40
        gpioPortA:
        gpioPortB:
        gpioPortC:
        gpioPortD:
        gpioPortE:
        gpioPortF:
        gpioPortG:
        timer1:
            BreakInterrupt -> nvic@24
            UpdateInterrupt -> nvic@25 | dma1@5
            TriggerInterrupt -> nvic@26 | dma1@4
            CommutationInterrupt -> nvic@26 | dma1@4
            CaptureCompareInterrupt -> nvic@27 | dma1@2
        timer2:
            IRQ -> nvic@28
            UpdateInterrupt -> dma1@2
        timer3:
            IRQ -> nvic@29
            UpdateInterrupt -> dma1@3
            TriggerInterrupt -> dma1@6
        timer4:
            IRQ -> nvic@30
            UpdateInterrupt -> dma1@7
            [0-2] -> dma1@[1, 4, 5]
        timer5:
            IRQ -> nvic@50
            TriggerInterrupt -> dma2@1
            UpdateInterrupt -> dma2@2
            [0-2] -> dma2@[5, 4, 2]
        timer6:
            IRQ -> nvic@54
            UpdateInterrupt -> dma2@3
        timer7:
            IRQ -> nvic@55
            UpdateInterrupt -> dma2@4
        timer8:
            BreakInterrupt -> nvic@43
            UpdateInterrupt -> nvic@44 | dma2@1
            TriggerInterrupt -> nvic@45 | dma2@2
            CommutationInterrupt -> nvic@45 | dma2@2
            CaptureCompareInterrupt -> nvic@46
            [0-3] -> dma2@[3, 5, 1, 2]
        timer9:
            IRQ -> nvic@24
        timer10:
            IRQ -> nvic@25
        timer11:
            IRQ -> nvic@26
        timer12:
            IRQ -> nvic@43
        timer13:
            IRQ -> nvic@44
        timer14:
            IRQ -> nvic@45
        dma1:
            [0-6] -> nvic@[11-17]
        dma2:
            [0-4] -> nvic@[56-60]
        afio:
            [0-15] -> exti@[0-15]
        timer1:
            0 -> gpioPortA#08@01 | gpioPortE#09@01 | gpioPortB#13@01 | gpioPortA#07@01 | gpioPortE#08@01 | dma1@2
            1 -> gpioPortA#09@01 | gpioPortE#11@01 | gpioPortB#14@01 | gpioPortB#00@01 | gpioPortE#10@01
            2 -> gpioPortA#10@01 | gpioPortE#13@01 | gpioPortB#15@01 | gpioPortB#01@01 | gpioPortE#12@01 | dma1@6
            3 -> gpioPortA#11@01 | gpioPortE#14@01 | dma1@4
        timer2:
            0 -> gpioPortA#00@02 | gpioPortA#15@02 | dma1@5
            1 -> gpioPortA#01@02 | gpioPortB#03@02 | dma1@7
            2 -> gpioPortA#02@02 | gpioPortB#10@02 | dma1@1
            3 -> gpioPortA#03@02 | gpioPortB#11@02 | dma1@7
        timer3:
            0 -> gpioPortA#06@03 | gpioPortB#04@03 | gpioPortC#06@03 | dma1@6
            1 -> gpioPortA#07@03 | gpioPortB#05@03 | gpioPortC#07@03
            2 -> gpioPortB#00@03 | gpioPortC#08@03 | dma1@2
            3 -> gpioPortB#01@03 | gpioPortC#09@03 | dma1@3
        timer4:
            0 -> gpioPortB#06@04 | gpioPortD#12@04
            1 -> gpioPortB#07@04 | gpioPortD#13@04
            2 -> gpioPortB#08@04 | gpioPortD#14@04
            3 -> gpioPortB#09@04 | gpioPortD#15@04
        timer5:
            3 -> gpioPortA#03@05 | dma2@1
        timer9:
            0 -> gpioPortA#02@09 | gpioPortE#05@09
            1 -> gpioPortA#03@09 | gpioPortE#06@09
        timer10:
            0 -> gpioPortB#08@10 | gpioPortF#06@10
        timer11:
            0 -> gpioPortB#09@11 | gpioPortF#07@11
        timer13:
            0 -> gpioPortA#06@13 | gpioPortF#08@13
        timer14:
            0 -> gpioPortA#07@14 | gpioPortF#09@14
        gpioPortA:
            0 -> timer2@00
            1 -> timer2@01
            2 -> timer2@02 | timer9@00
            3 -> timer2@03 | timer5@03 | timer9@01
            6 -> timer3@00 | timer13@00
            7 -> timer1@00 | timer3@01 | timer14@00
            8 -> timer1@00
            9 -> timer1@01
            10 -> timer1@02
            11 -> timer1@03
            15 -> timer2@00
        gpioPortB:
            0 -> timer1@01 | timer3@02
            1 -> timer1@02 | timer3@03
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
            14 -> timer1@01
            15 -> timer1@02
        gpioPortC:
            6 -> timer3@00
            7 -> timer3@01
            8 -> timer3@02
            9 -> timer3@03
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
        adc1:
            IRQ -> nvic@18
            DMARequest -> dma1@1
        adc2:
            IRQ -> nvic@18
        """;

    /// <summary>The Blue Pill's STM32F103 for <paramref name="board"/>, one of <see cref="Boards"/>.</summary>
    public Stm32F103Chip(string board = "bluepill")
        : base(CortexMProfile.CortexM3, systickFrequency: 72_000_000, vectorTable: 0x08000000)
    {
        if (!Boards.Contains(board))
        {
            throw new ArgumentException($"The STM32F103 runs the boards {string.Join(", ", Boards)}, not '{board}'.", nameof(board));
        }

        Board = board;
        var m = Machine;
        AddMemory("fsmcBank1", 0x60000000, 0x10000000);
        AddMemory("sram", 0x20000000, 0x10000000);
        AddMemory("flash", 0x00000000, 0x20000000);
        var usart1 = Add("usart1", new STM32_UART(m, 72_000_000), 0x40013800, 0x100);
        Add("usart2", new STM32_UART(m), 0x40004400, 0x100);
        Add("usart3", new STM32_UART(m), 0x40004800, 0x100);
        Add("usart4", new STM32_UART(m), 0x40004C00, 0x100);
        Add("usart5", new STM32_UART(m), 0x40005000, 0x100);
        Add("nvic", Nvic, NvicAddress, 0x1000);
        AddCpu("cpu");
        Add("i2c1", new STM32F1_I2C(m), 0x40005400);
        Add("i2c2", new STM32F1_I2C(m), 0x40005800);
        Add("exti", new STM32F4_EXTI(m, numberOfOutputLines: 19), 0x40010400);
        Add("nvicInput23", new CombinedInput(5));
        Add("nvicInput40", new CombinedInput(6));
        var inverted = new Dictionary<string, List<List<int>>>
        {
            ["gpioPortA"] = [[7, 1]],
            ["gpioPortB"] = [[13, 1], [14, 1], [15, 1], [0, 1], [1, 1]],
            ["gpioPortE"] = [[8, 1], [10, 1], [12, 1]],
        };
        var ports = new STM32F1GPIOPort[7];
        for (var i = 0; i < ports.Length; i++)
        {
            var name = $"gpioPort{(char)('A' + i)}";
            ports[i] = Add(name, new STM32F1GPIOPort(m, inverted.GetValueOrDefault(name)), 0x40010800 + (ulong)(0x400 * i), 0x400);
        }

        // TIM1 to TIM4 at 72 MHz (the overlay), the others at the platform's 10 MHz; initialLimit 0xFFFF
        var timers = new (ulong Address, ulong Frequency)[]
        {
            (0x40012C00, 72_000_000), (0x40000000, 72_000_000), (0x40000400, 72_000_000), (0x40000800, 72_000_000),
            (0x40000C00, 10_000_000), (0x40001000, 10_000_000), (0x40001400, 10_000_000), (0x40013400, 10_000_000),
            (0x40014C00, 10_000_000), (0x40015000, 10_000_000), (0x40015400, 10_000_000), (0x40001800, 10_000_000),
            (0x40001C00, 10_000_000), (0x40002000, 10_000_000),
        };
        var timer = new STM32_Timer[timers.Length];
        for (var i = 0; i < timers.Length; i++)
        {
            timer[i] = Add($"timer{i + 1}", new STM32_Timer(m, timers[i].Frequency, 0xFFFF), timers[i].Address);
        }

        Add("dma1", new STM32G0DMA(m, numberOfChannels: 7), 0x40020000);
        Add("dma2", new STM32G0DMA(m, numberOfChannels: 5), 0x40020400);
        var afio = Add("afio", new STM32F1AFIO(m, ports), 0x40010000);
        foreach (var (address, tag) in BusTag.Stm32F103Rcc)
        {
            Add(tag.Name, tag, address);
        }

        Add("flashController", new Stm32F103FlashInterface(this), 0x40022000);

        // ChipSharp's own, beyond Renode: ADC1 and ADC2 (RM0008 Table 3: 40012400 and 40012800)
        var adc1 = Add("adc1", new Stm32F1Adc(m, master: true), 0x40012400);
        var adc2 = Add("adc2", new Stm32F1Adc(m, master: false), 0x40012800);
        Wire(Connections);
        foreach (var adc in new[] { adc1, adc2 })
        {
            // RM0008 Table 67 (EXTSEL): TIM1_CC1, TIM1_CC2, TIM1_CC3, TIM2_CC2, TIM3_TRGO, TIM4_CC4, EXTI line 11; Table
            // 68 (JEXTSEL): TIM1_TRGO, TIM1_CC4, TIM2_TRGO, TIM2_CC1, TIM3_CC4, TIM4_TRGO, EXTI line 15. A channel's
            // event is its output's rising edge; the TRGOs are not lines of Renode's timer
            Trigger(timer[0].Connections[0], adc.RegularTriggerEdge, 0);
            Trigger(timer[0].Connections[1], adc.RegularTriggerEdge, 1);
            Trigger(timer[0].Connections[2], adc.RegularTriggerEdge, 2);
            Trigger(timer[1].Connections[1], adc.RegularTriggerEdge, 3);
            Trigger(timer[3].Connections[3], adc.RegularTriggerEdge, 5);
            Trigger(afio.Connections[11], adc.RegularTriggerEdge, 6);
            Trigger(timer[0].Connections[3], adc.InjectedTriggerEdge, 1);
            Trigger(timer[1].Connections[0], adc.InjectedTriggerEdge, 3);
            Trigger(timer[2].Connections[3], adc.InjectedTriggerEdge, 4);
            Trigger(afio.Connections[15], adc.InjectedTriggerEdge, 6);
        }

        AddSerialPort(0, usart1);
    }

    /// <summary>The board: bluepill or bluepill-usb.</summary>
    public string Board { get; }

    public override string Name => "STM32F103";

    // the system bus's double-word write, which the flash interface erases a page through
    void IStm32F103FlashBus.WriteDoubleWord(ulong address, uint value) => Machine.Bus.WriteDoubleWord(address, value);

    // tests/scenarios/armv7m/machines/bluepill.py: GPIO A, B and C (pins 0 to 47), USART1's BRR with its 72 MHz
    protected override void AttachWatches(Stm32Watches watches)
    {
        ArgumentNullException.ThrowIfNull(watches);
        watches.F1Port((STM32F1GPIOPort)Models["gpioPortA"], 0x40010800, 0);
        watches.F1Port((STM32F1GPIOPort)Models["gpioPortB"], 0x40010C00, 16);
        watches.F1Port((STM32F1GPIOPort)Models["gpioPortC"], 0x40011000, 32);
        watches.Baud(0, 0x40013808, 72_000_000);
    }

    private static void Trigger(IGPIO line, Action<int> edge, int source) => line.Connect(new RisingEdge(edge, source), 0);

    // an ADC's external trigger: the line's rising edge
    private sealed class RisingEdge(Action<int> edge, int source) : IGPIOReceiver
    {
        private bool _level;

        public void OnGPIO(int number, bool value)
        {
            if (value && !_level)
            {
                edge(source);
            }

            _level = value;
        }

        public void Reset() => _level = false;
    }
}

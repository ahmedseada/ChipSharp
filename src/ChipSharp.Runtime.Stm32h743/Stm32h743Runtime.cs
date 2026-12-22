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
public sealed class Stm32h743Runtime : IArchRuntime, IStorageRuntime, IExternalFlashRuntime, IUsbClassRuntime, ISdBusRuntime, ICanRuntime,
    IEthernetRuntime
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
    /// The C file of the Ethernet MAC (ETH) with the board's RMII PHY, the driver chipsharp_eth.h asks for, under lwIP
    /// (native Ethernet B); only a program that uses Ethernet or Net on a board whose file names its port has it
    /// (<see cref="EthernetRuntime"/>), with <see cref="EthernetBoardHeaderFileName"/>.
    /// </summary>
    public const string EthernetFileName = "stm32h743_eth.c";

    /// <summary>The header of the board's Ethernet pins, PHY address and DMA memory (<see cref="EthernetBoardHeader"/>).</summary>
    public const string EthernetBoardHeaderFileName = "stm32h743_eth_board.h";

    /// <summary>
    /// The header of a board that differs from the WeAct MiniSTM32H743 the runtime's defaults are (<see cref="BoardHeader"/>);
    /// stm32h743_chip.h includes it where the build has it.
    /// </summary>
    public const string BoardHeaderFileName = "stm32h743_board.h";

    /// <summary>The bytes the Ethernet driver's descriptors and buffers take of the board's DMA memory: 8 of 16 and 8 of 1536.</summary>
    private const ulong EthernetMemoryBytes = 8 * 16 + 8 * 1536;

    /// <summary>The Ethernet files (<see cref="IEthernetRuntime"/>), for a program that uses Ethernet or Net.</summary>
    public RuntimeSources Ethernet(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources([EthernetBoardHeader(target), Source(EthernetFileName)]);
    }

    /// <summary>
    /// <see cref="EthernetBoardHeaderFileName"/> from the board's <c>"ethernet"</c> block: the RMII lines' pins (by
    /// number, port * 16 + bit), the PHY's MDIO address (<c>"auto"</c>: the driver asks each), and the memory region the DMA's
    /// descriptors and buffers are in (one the board's "link.heap" leaves out, which the DMA reaches):
    /// <code>
    /// "ethernet": { "phy": "LAN8742A", "phyAddress": "auto", "mdc": 33, "mdio": 2, "refClk": 1, "crsDv": 7, "rxd0": 36,
    ///               "rxd1": 37, "txEn": 107, "txd0": 109, "txd1": 29, "dmaMemory": "sram3" }
    /// </code>
    /// </summary>
    /// <exception cref="ChipSharpException">The board names no port, or the block is not of that shape.</exception>
    public static GeneratedFile EthernetBoardHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        string Where(string key) => $"Target '{target.Name}': 'ethernet{(key.Length > 0 ? "." + key : "")}'";
        if (target.Settings["ethernet"] is not System.Text.Json.Nodes.JsonObject ethernet)
        {
            throw new ChipSharpException($"{Where("")} is missing: a board whose Ethernet runs under lwIP names its pins.");
        }

        int Pin(string key) => ethernet[key] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue(out int pin)
            && pin >= 0 && pin <= 111
                ? pin
                : throw new ChipSharpException($"{Where(key)} must be a pin's number, port * 16 + bit (PG11 is 107).");
        var address = ethernet["phyAddress"] is System.Text.Json.Nodes.JsonValue a && a.TryGetValue(out string? text) && text == "auto"
            ? -1
            : ethernet["phyAddress"] is System.Text.Json.Nodes.JsonValue b && b.TryGetValue(out int number) && number >= 0 && number <= 31
                ? number
                : throw new ChipSharpException($"{Where("phyAddress")} must be the PHY's MDIO address, 0 to 31, or \"auto\".");
        var memoryName = target.Setting("ethernet.dmaMemory")
            ?? throw new ChipSharpException($"{Where("dmaMemory")} must name the memory region of the DMA's descriptors.");
        if (!target.Memory.TryGetValue(memoryName, out var memory) || memory.Size < EthernetMemoryBytes)
        {
            throw new ChipSharpException($"{Where("dmaMemory")} names \"{memoryName}\", which must be one of the board's " +
                $"memory regions of at least {EthernetMemoryBytes} bytes.");
        }

        var builder = new System.Text.StringBuilder()
            .Append("// The board's Ethernet port (Stm32h743Runtime.EthernetBoardHeader, from its file's \"ethernet\")\n");
        foreach (var (name, key) in new[] { ("MDC", "mdc"), ("MDIO", "mdio"), ("REF_CLK", "refClk"), ("CRS_DV", "crsDv"),
                     ("RXD0", "rxd0"), ("RXD1", "rxd1"), ("TX_EN", "txEn"), ("TXD0", "txd0"), ("TXD1", "txd1") })
        {
            builder.Append(CultureInfo.InvariantCulture, $"#define STM32H743_ETH_{name} {Pin(key)}\n");
        }

        builder.Append(CultureInfo.InvariantCulture, $"#define STM32H743_ETH_PHY_ADDRESS {address}\n")
            .Append(CultureInfo.InvariantCulture, $"#define STM32H743_ETH_RAM 0x{memory.Origin:X8}u\n");
        return new GeneratedFile(EthernetBoardHeaderFileName, builder.ToString());
    }

    /// <summary>
    /// <see cref="BoardHeaderFileName"/> for a board that differs from the WeAct MiniSTM32H743 (null for every other: its
    /// build has no such file, and its code is as it was): its package's ports (<c>"gpioPorts": "A-G"</c>, the LQFP144's), its
    /// HSE (<c>"hse": { "hz": 8000000, "bypass": true }</c>: a clock from outside, PLL1's divider and multiplier for it so
    /// that the VCO is at 800 MHz from 4 to 8 MHz in, as with the crystal's 25 MHz / 5), and its serial port 0
    /// (<c>"uart0": { "usart": 3 }</c>: USART3 on PD8 and PD9).
    /// </summary>
    /// <exception cref="ChipSharpException">A setting is not of that shape, or the HSE has no such divider.</exception>
    public static GeneratedFile? BoardHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var lines = new List<string>();
        switch (target.Setting("gpioPorts"))
        {
            case null or "A-E":
                break;
            case "A-G":
                lines.Add("#define STM32H743_PIN_LAST 111");
                lines.Add("#define STM32H743_GPIO_FG 1");
                break;
            case var other:
                throw new ChipSharpException($"Target '{target.Name}': 'gpioPorts' is \"{other}\"; it is \"A-E\" (LQFP100) or \"A-G\" (LQFP144).");
        }

        if (target.Setting("hse.hz") is { } hz)
        {
            var hertz = long.Parse(hz, CultureInfo.InvariantCulture);
            if (hertz != 25_000_000)
            {
                // the largest divider that gives PLL1 4 to 8 MHz in and the VCO 800 MHz (8 MHz: / 2, 4 MHz in, * 200)
                var m = Enumerable.Range(1, 63).Reverse().FirstOrDefault(m => hertz % m == 0
                    && hertz / m is >= 4_000_000 and <= 8_000_000 && 800_000_000 % (hertz / m) == 0);
                if (m == 0)
                {
                    throw new ChipSharpException($"Target '{target.Name}': an HSE of {hz} Hz cannot bring PLL1's VCO to 800 MHz " +
                        "from 4 to 8 MHz in.");
                }

                lines.Add(FormattableString.Invariant($"#define STM32H743_BOARD_PLL_M {m}u"));
                lines.Add(FormattableString.Invariant($"#define STM32H743_BOARD_PLL_N {800_000_000 / (hertz / m)}u"));
            }
        }

        if (target.Setting("hse.bypass") == "true")
        {
            lines.Add("#define STM32H743_HSE_BYPASS 1");
        }

        switch (target.Setting("uart0.usart"))
        {
            case null or "1":
                break;
            case "3":
                lines.Add("#define STM32H743_UART0_USART3 1");
                break;
            case var other:
                throw new ChipSharpException($"Target '{target.Name}': 'uart0.usart' is {other}; serial port 0 is USART1 or USART3.");
        }

        return lines.Count == 0
            ? null
            : new GeneratedFile(BoardHeaderFileName, "// The board's differences from the WeAct MiniSTM32H743 (Stm32h743Runtime.BoardHeader, " +
                "from its file)\n" + string.Concat(lines.Select(line => line + "\n")));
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
                $"CPU at {ClockHertz} (PLL1 from the board's HSE, at voltage scale 1).");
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
            // a board that differs from the WeAct's (native Ethernet B: the Nucleo-H743ZI2), and only such a board
            .. BoardHeader(target) is { } board ? new[] { board } : [],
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

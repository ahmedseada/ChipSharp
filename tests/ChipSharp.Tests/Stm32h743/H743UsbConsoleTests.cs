using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f411;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32h743;

/// <summary>
/// The STM32H743's console on its own USB port (the board "weact-h743-usb", "consolePort": "usb"; not yet tried on a real
/// board): the setting and the files it builds in, the board's pins (PA11 and PA12 the USB port's), the USB device, the
/// shared DWC2 driver's registers against the H743's OTG2 in ST's SVD and RM0433, the chip file's clock (PLL3), supply
/// (USB33DEN) and errata, a build that links every function of the contract with it, what the console takes of the
/// example, and setup's tools. The driver's rules and its other registers are <see cref="BlackPillUsbConsoleTests"/>'.
/// </summary>
public sealed partial class H743UsbConsoleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_console_is_USART1_unless_the_board_says_usb_and_only_then_are_the_USB_files_built_in()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", """{ "inherits": "weact-h743", "consolePort": "usb" }"""),
            ("odd", """{ "inherits": "weact-h743", "consolePort": "usb0" }""")));
        var runtime = new Stm32h743Runtime();
        var weAct = Targets.Load("weact-h743");

        Assert.Equal("uart0", weAct.Setting(UsbCdcConsole.ConsolePortSetting));
        Assert.False(Stm32h743Runtime.ConsoleOnUsb(weAct));
        var files = runtime.Startup(weAct).Files.Select(f => f.FileName).ToList();
        Assert.All(BlackPillUsbConsoleTests.UsbFiles("stm32h743"), file => Assert.DoesNotContain(file, files));

        foreach (var board in new[] { Targets.Load("weact-h743-usb"), targets.Load("own") })
        {
            Assert.True(Stm32h743Runtime.ConsoleOnUsb(board));
            var withUsb = runtime.Startup(board).Files.Select(f => f.FileName).ToList();
            Assert.Equal(BlackPillUsbConsoleTests.UsbFiles("stm32h743"), withUsb[^5..]);
            Assert.Equal(files, withUsb[..^5]);
        }

        var usb = Targets.Load("weact-h743-usb");
        Assert.Equal(["weact-h743-usb", "weact-h743", "stm32h743vi", "armv7m"], usb.InheritanceChain);
        Assert.Equal(("probe-rs", "STM32H743VITx", "WeAct MiniSTM32H743"),
            (usb.Flasher, usb.Setting("probeRs.chip"), usb.Setting("boardName")));
        Assert.Equal(("0x1209", "0x0001", "ChipSharp", "ChipSharp MiniSTM32H743"),
            (usb.Setting("usb.vid"), usb.Setting("usb.pid"), usb.Setting("usb.manufacturer"), usb.Setting("usb.product")));
        Assert.Equal("ChipSharp STM32H743", Targets.Load("stm32h743vi").Setting("usb.product"));
        // the rest of the board is weact-h743's: the external flash, the DAC, the heap in three regions
        Assert.True(usb.HasConsole && usb.HasCapability("consoleInput") && usb.HasCapability("externalFlash") && usb.IsComplete);
        Assert.Equal(("2", weAct.HeapSize), (usb.Capabilities["dac"], usb.HeapSize));
        Assert.Equal("Target 'odd': 'consolePort' is \"usb0\"; the STM32H743's console is on \"uart0\" (USART1, PA9 TX and " +
            "PA10 RX, at 115200 baud) or \"usb\" (the chip's own USB port, a CDC serial port).",
            Assert.Throws<ChipSharpException>(() => runtime.Startup(targets.Load("odd"))).Message);
    }

    /// <summary>PA11 and PA12 are the USB port's: no plain pin or pin event there (no PWM, ADC or DAC of the chip's is on them).</summary>
    [Fact]
    public void The_USB_ports_pins_are_no_pins_of_the_programs()
    {
        static int[] Pins(TargetDescription target, string use) =>
            [.. target.Settings["pinFunctions"]![use]!.AsArray().Select(n => (int)n!)];
        var weAct = Targets.Load("weact-h743");
        var usb = Targets.Load("weact-h743-usb");

        foreach (var use in new[] { "pin", "pinEvent" })
        {
            Assert.Equal(Pins(weAct, use).Where(pin => pin is not (11 or 12)), Pins(usb, use));
            Assert.Contains(12, Pins(weAct, use));
        }

        foreach (var use in new[] { "pwm", "adc", "dac" })
        {
            Assert.Equal(Pins(weAct, use), Pins(usb, use));
            Assert.DoesNotContain(11, Pins(usb, use));
            Assert.DoesNotContain(12, Pins(usb, use));
        }

        // the runtime leaves them out too, on the USB build alone (stm32h743_chip.h)
        var header = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32h743", Stm32h743Runtime.ChipHeaderFileName))
            .ReplaceLineEndings("\n");
        var usable = UsableDefines().Matches(header).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(2, usable.Count);
        Assert.DoesNotContain("PA11", usable[0], StringComparison.Ordinal);
        Assert.Contains("(pin) != STM32H743VI_PIN_PA11 && (pin) != STM32H743VI_PIN_PA12", usable[1], StringComparison.Ordinal);
    }

    [Fact]
    public void The_USB_device_is_the_Pro_Micros_CDC_function_with_the_boards_name_and_pid_codes_test_ids()
    {
        BlackPillUsbConsoleTests.AssertProMicrosDevice(Targets.Load("weact-h743-usb"), "ChipSharp MiniSTM32H743");
    }

    /// <summary>
    /// The shared driver's registers are the STM32H743's OTG2 (OTG_HS2, at 0x40080000) in ST's SVD, its bits the SVD's
    /// fields. The SVD puts DIEPTXF3 at 0x11C; RM0433 57.14.20 has every DIEPTXFx at 0x104 + 4 * (x - 1), DIEPTXF3 at
    /// 0x10C, as the STM32F411's SVD and RM0383 do: the driver follows the manual.
    /// </summary>
    [Fact]
    public void The_shared_drivers_registers_are_the_STM32H743s_OTG2_in_the_SVD()
    {
        var defines = BlackPillUsbConsoleTests.Defines(BlackPillUsbConsoleTests.Shared(UsbCdcConsole.Dwc2ControllerFileName));
        var svd = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "STM32H743x.svd"));
        const ulong Base = 0x40080000;
        Assert.Equal(Base, svd.Peripheral("OTG2_HS_GLOBAL")!.Base);

        foreach (var (define, register) in new[]
                 {
                     ("GOTGINT", "GLOBAL_OTG_HS_GOTGINT"), ("GAHBCFG", "GLOBAL_OTG_HS_GAHBCFG"), ("GUSBCFG", "GLOBAL_OTG_HS_GUSBCFG"),
                     ("GRSTCTL", "GLOBAL_OTG_HS_GRSTCTL"), ("GINTSTS", "GLOBAL_OTG_HS_GINTSTS"), ("GINTMSK", "GLOBAL_OTG_HS_GINTMSK"),
                     ("GRXSTSP", "GLOBAL_OTG_HS_GRXSTSP_Device"), ("GRXFSIZ", "GLOBAL_OTG_HS_GRXFSIZ"),
                     ("DIEPTXF0", "GLOBAL_OTG_HS_DIEPTXF0_Device"), ("DIEPTXF1", "GLOBAL_OTG_HS_DIEPTXF1"),
                     ("DCFG", "DEVICE_OTG_HS_DCFG"), ("DCTL", "DEVICE_OTG_HS_DCTL"), ("DIEPMSK", "DEVICE_OTG_HS_DIEPMSK"),
                     ("DOEPMSK", "DEVICE_OTG_HS_DOEPMSK"), ("DAINT", "DEVICE_OTG_HS_DAINT"), ("DAINTMSK", "DEVICE_OTG_HS_DAINTMSK"),
                     ("DIEPCTL0", "DEVICE_OTG_HS_DIEPCTL0"), ("DIEPINT0", "DEVICE_OTG_HS_DIEPINT0"),
                     ("DIEPTSIZ0", "DEVICE_OTG_HS_DIEPTSIZ0"), ("DOEPCTL0", "DEVICE_OTG_HS_DOEPCTL0"),
                     ("DOEPINT0", "DEVICE_OTG_HS_DOEPINT0"), ("DOEPTSIZ0", "DEVICE_OTG_HS_DOEPTSIZ0"),
                 })
        {
            Assert.True(svd.Register("OTG2_HS_" + register)?.Address == Base + defines[define], $"{define}: {register}");
        }

        for (ulong n = 1; n <= 3; n++)
        {
            Assert.Equal(svd.Register($"OTG2_HS_DEVICE_OTG_HS_DIEPCTL{n}")!.Address, Base + defines["DIEPCTL0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG2_HS_DEVICE_OTG_HS_DIEPINT{n}")!.Address, Base + defines["DIEPINT0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG2_HS_DEVICE_OTG_HS_DOEPCTL{n}")!.Address, Base + defines["DOEPCTL0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG2_HS_DEVICE_OTG_HS_DOEPTSIZ{n}")!.Address, Base + defines["DOEPTSIZ0"] + defines["IN_STEP"] * n);
        }

        Assert.Equal(Base + defines["DIEPTXF1"] + 4, svd.Register("OTG2_HS_GLOBAL_OTG_HS_DIEPTXF2")!.Address);
        Assert.Equal(Base + 0x11C, svd.Register("OTG2_HS_GLOBAL_OTG_HS_DIEPTXF3")!.Address); // the SVD's slip (above)
        Assert.Equal(0x10CUL, defines["DIEPTXF1"] + 4 * 2);

        foreach (var (define, register, field) in new[]
                 {
                     ("GAHBCFG_GINT", "GLOBAL_OTG_HS_GAHBCFG", "GINT"), ("GUSBCFG_PHYSEL", "GLOBAL_OTG_HS_GUSBCFG", "PHYSEL"),
                     ("GUSBCFG_FHMOD", "GLOBAL_OTG_HS_GUSBCFG", "FHMOD"), ("GUSBCFG_FDMOD", "GLOBAL_OTG_HS_GUSBCFG", "FDMOD"),
                     ("GUSBCFG_TRDT_MASK", "GLOBAL_OTG_HS_GUSBCFG", "TRDT"), ("GRSTCTL_CSRST", "GLOBAL_OTG_HS_GRSTCTL", "CSRST"),
                     ("GRSTCTL_RXFFLSH", "GLOBAL_OTG_HS_GRSTCTL", "RXFFLSH"), ("GRSTCTL_TXFFLSH", "GLOBAL_OTG_HS_GRSTCTL", "TXFFLSH"),
                     ("GRSTCTL_AHBIDL", "GLOBAL_OTG_HS_GRSTCTL", "AHBIDL"), ("GINT_RXFLVL", "GLOBAL_OTG_HS_GINTSTS", "RXFLVL"),
                     ("GINT_USBRST", "GLOBAL_OTG_HS_GINTSTS", "USBRST"), ("GINT_ENUMDNE", "GLOBAL_OTG_HS_GINTSTS", "ENUMDNE"),
                     ("GINT_IEPINT", "GLOBAL_OTG_HS_GINTSTS", "IEPINT"), ("GINT_OEPINT", "GLOBAL_OTG_HS_GINTSTS", "OEPINT"),
                     ("DCFG_NZLSOHSK", "DEVICE_OTG_HS_DCFG", "NZLSOHSK"), ("DCFG_DAD", "DEVICE_OTG_HS_DCFG", "DAD"),
                     ("DCFG_DSPD_FULL", "DEVICE_OTG_HS_DCFG", "DSPD"), ("DCTL_SDIS", "DEVICE_OTG_HS_DCTL", "SDIS"),
                     ("DCTL_CGINAK", "DEVICE_OTG_HS_DCTL", "CGINAK"), ("DIEPMSK_XFRCM", "DEVICE_OTG_HS_DIEPMSK", "XFRCM"),
                     ("DIEPMSK_TOM", "DEVICE_OTG_HS_DIEPMSK", "TOM"), ("DOEPMSK_XFRCM", "DEVICE_OTG_HS_DOEPMSK", "XFRCM"),
                     ("DOEPMSK_STUPM", "DEVICE_OTG_HS_DOEPMSK", "STUPM"), ("EPCTL_USBAEP", "DEVICE_OTG_HS_DIEPCTL1", "USBAEP"),
                     ("EPCTL_EPTYP_INTERRUPT", "DEVICE_OTG_HS_DIEPCTL1", "EPTYP"), ("EPCTL_CNAK", "DEVICE_OTG_HS_DIEPCTL1", "CNAK"),
                     ("EPCTL_SNAK", "DEVICE_OTG_HS_DIEPCTL1", "SNAK"), ("EPCTL_SD0PID", "DEVICE_OTG_HS_DOEPCTL2", "SD0PID_SEVNFRM"),
                     ("EPCTL_EPDIS", "DEVICE_OTG_HS_DIEPCTL1", "EPDIS"), ("EPCTL_EPENA", "DEVICE_OTG_HS_DOEPCTL2", "EPENA"),
                     ("EPINT_XFRC", "DEVICE_OTG_HS_DIEPINT1", "XFRC"), ("EPINT_EPDISD", "DEVICE_OTG_HS_DIEPINT1", "EPDISD"),
                     ("DIEPINT_INEPNE", "DEVICE_OTG_HS_DIEPINT1", "INEPNE"), ("DOEPINT_STUP", "DEVICE_OTG_HS_DOEPINT0", "STUP"),
                 })
        {
            Assert.True(PicoUsbConsoleTests.Field(svd, "OTG2_HS_" + register, field) == defines[define], $"{define}: {register}.{field}");
        }

        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG2_HS_DEVICE_OTG_HS_DIEPCTL1", "TXFNUM"), 0xfUL << (int)defines["EPCTL_TXFNUM_SHIFT"]);
        // DOEPINT's STPKTRX, bit 15 (RM0433 57.14.62), which the SVD leaves out
        Assert.Equal(1UL << 15, defines["DOEPINT_STPKTRX"]);
        Assert.DoesNotContain(svd.Register("OTG2_HS_DEVICE_OTG_HS_DOEPINT0")!.Fields, f => (f.Mask & (1UL << 15)) != 0);
        Assert.Equal(0x02200000UL, svd.Register("OTG2_HS_DEVICE_OTG_HS_DCFG")!.Reset);
        Assert.Equal(3UL << svd.Register("OTG2_HS_DEVICE_OTG_HS_DOEPTSIZ0")!.Fields.Single(f => f.Name == "STUPCNT").Offset,
            defines["TSIZ_SETUPS"]);
        Assert.Equal(1UL << (int)ulong.TrailingZeroCount(PicoUsbConsoleTests.Field(svd, "OTG2_HS_DEVICE_OTG_HS_DIEPTSIZ1", "PKTCNT")),
            defines["TSIZ_ONE_PACKET"]);
    }

    /// <summary>
    /// The chip's file: the core's clock, interrupt, PHY and VBUS settings, the USB supply and PLL3's 48 MHz by ST's SVD
    /// names, and what the SVD has not (GOTGCTL's override bits, the FIFO RAM, AF10, TRDT, the ZLP erratum's option), each
    /// its manual's.
    /// </summary>
    [Fact]
    public void The_chips_file_uses_the_SVDs_names_and_the_manuals_facts()
    {
        var glue = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32h743", Stm32h743Runtime.UsbFileName));
        var svd = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "STM32H743x.svd"));
        var defines = BlackPillUsbConsoleTests.Defines(glue);
        ulong Field(string register, string field) => PicoUsbConsoleTests.Field(svd, register, field);

        Assert.Contains("#define USB_BASE OTG2_HS_GLOBAL_OTG_HS_GOTGCTL_ADDRESS", glue, StringComparison.Ordinal);
        Assert.Equal(101, svd.Interrupts.Single(i => i.Name == "OTG_FS").Number);
        Assert.Contains("void chipsharp_isr_irq101(void)", glue, StringComparison.Ordinal);
        // the core's clock (RM0433 8.7.41: USB2OTGHSEN, the SVD's USB2OTGEN) and its PHY's in CSleep off (8.7.50)
        Assert.Equal(1UL << 27, Field("RCC_AHB1ENR", "USB2OTGEN"));
        Assert.Equal(1UL << 28, Field("RCC_AHB1LPENR", "USB2OTGHSULPILPEN"));
        Assert.Contains("RCC_AHB1LPENR &= ~RCC_AHB1LPENR_USB2OTGHSULPILPEN_MASK;", glue, StringComparison.Ordinal);
        // the supply (RM0433 6.8.4) and PLL3 (8.7.2, 8.7.11, 8.7.12, 8.7.17, 8.7.21)
        Assert.Equal((1UL << 24, 1UL << 26), (Field("PWR_CR3", "USB33DEN"), Field("PWR_CR3", "USB33RDY")));
        Assert.Equal((1UL << 28, 1UL << 29), (Field("RCC_CR", "PLL3ON"), Field("RCC_CR", "PLL3RDY")));
        Assert.Equal(0x3fUL << 20, Field("RCC_PLLCKSELR", "DIVM3"));
        Assert.Equal((3UL << 10, 1UL << 23), (Field("RCC_PLLCFGR", "PLL3RGE"), Field("RCC_PLLCFGR", "DIVQ3EN")));
        Assert.Equal((0x1ffUL, 0x7fUL << 16), (Field("RCC_PLL3DIVR", "DIVN3"), Field("RCC_PLL3DIVR", "DIVQ3")));
        Assert.Equal(3UL << 20, Field("RCC_D2CCIP2R", "USBSRC"));
        // the crystal's 25 MHz / 5 * 96 / 10: 48 MHz, the VCO's 480 within 192-960 MHz, 5 MHz in PLL3RGE's 4-8; USBSEL 10
        Assert.Equal((5UL, 96UL, 10UL, 2UL), (defines["PLL3_M"], defines["PLL3_N"], defines["PLL3_Q"], defines["USBSEL_PLL3_Q"]));
        Assert.Equal(48_000_000UL, 25_000_000 / defines["PLL3_M"] * defines["PLL3_N"] / defines["PLL3_Q"]);
        Assert.InRange(25_000_000 / defines["PLL3_M"] * defines["PLL3_N"], 192_000_000UL, 960_000_000UL);
        // GCCFG's PWRDWN (SVD); GOTGCTL's BVALOEN and BVALOVAL (RM0433 57.14.1), which the SVD leaves out
        Assert.Equal(1UL << 16, Field("OTG2_HS_GLOBAL_OTG_HS_GCCFG", "PWRDWN"));
        Assert.Equal((1UL << 6, 1UL << 7), (defines["GOTGCTL_BVALOEN"], defines["GOTGCTL_BVALOVAL"]));
        Assert.DoesNotContain(svd.Register("OTG2_HS_GLOBAL_OTG_HS_GOTGCTL")!.Fields, f => (f.Mask & 0xc0UL) != 0);
        // RM0433 57.3 Table 517: 4 KB of FIFO RAM; DS12110 Table 10: AF10; RM0433 Table 528: TRDT 9 at 30 MHz and up
        Assert.Equal((4096UL, 10UL, 9UL), (defines["USB_FIFO_BYTES"], defines["AF_OTG_FS"], defines["USB_TRDT"]));
        // ES0392 2.25.7's option, the driver's, on the devices of ES0392: DBGMCU_IDC's DEV_ID 0x450 (RM0433 60.5.8)
        var driver = BlackPillUsbConsoleTests.Defines(BlackPillUsbConsoleTests.Shared(UsbCdcConsole.Dwc2ControllerFileName));
        Assert.Equal(driver["DWC2_ZLP_WORKAROUND"], defines["DWC2_ZLP_WORKAROUND"]);
        Assert.Equal((0x450UL, 0xfffUL), (defines["DEV_ID_ES0392"], defines["DEV_ID_MASK"]));
        Assert.Contains("(DBGMCU_IDC & DEV_ID_MASK) == DEV_ID_ES0392 ? DWC2_ZLP_WORKAROUND : 0u;", glue, StringComparison.Ordinal);
        Assert.Contains("DWC2_TRDT(USB_TRDT) | erratum", glue, StringComparison.Ordinal);
        Assert.Equal((0xE000ED0CUL, 0x05FA0004UL), (BlackPillUsbConsoleTests.AircrAddress(glue), defines["AIRCR_SYSRESETREQ"]));
    }

    /// <summary>
    /// A program that takes the address of every function the board's target has links with the runtime's files alone
    /// on "weact-h743-usb": the console's are stm32h743_usb.c's, with the core's interrupt (IRQ 101), the program's end
    /// that goes on answering the PC and the HardFault's; ConsolePort is the USB port's; USART1 is still Uart's. (The
    /// external flash's functions are in a file of their own, which only a program that uses ExternalFlash has: the board
    /// here is without it.)
    /// </summary>
    [PicoFact]
    public void A_build_with_the_USB_console_defines_every_function_of_the_contract()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("weact-h743-usb-linked", """{ "inherits": "weact-h743-usb", "capabilities": { "externalFlash": false } }""")));
        var target = targets.Load("weact-h743-usb-linked").WithoutHeap();
        var (names, symbols) = PicoUsbConsoleTests.LinkContract(target, new Stm32h743Runtime(), _scratch);

        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        foreach (var symbol in new[] { "chipsharp_isr_irq101", "chipsharp_isr_hardfault", "stm32h743_usb_start",
                     "stm32h743_usb_before_halt", "chipsharp_usb_write", "chipsharp_usb_read", "chipsharp_usb_port_write",
                     "chipsharp_dwc2_usb_interrupt", "chipsharp_dwc2_usb_start", "chipsharp_usb_setup", "chipsharp_usb_device",
                     "ChipSharp_Runtime_UartOpen", "stm32_usart_started" })
        {
            Assert.Contains(symbol, symbols.Keys);
        }
    }

    [PicoFact]
    [RunsLong]
    public async Task The_USB_console_of_the_example_takes_no_more_than_its_budget()
    {
        var sizes = await UsbConsoleSizes.MeasureAsync("h743-usb-serial", "weact-h743-usb", new Stm32h743Runtime(),
            "stm32h743_usb.c", _scratch);
        output.WriteLine(sizes.ToString());

        Assert.InRange(sizes.Driver.Flash, 1, 3584);
        Assert.InRange(sizes.Chip.Flash, 1, 1024);
        Assert.InRange(sizes.Flash, 1, 6656);
        Assert.InRange(sizes.Ram, 1, 768);
    }

    [Fact]
    public void Setup_gives_the_board_the_WeAct_H743s_tools_and_no_driver_for_the_console()
    {
        BlackPillUsbConsoleTests.AssertSetupTools("weact-h743-usb", "weact-h743", _scratch);
    }

    [GeneratedRegex(@"^#define STM32_IS_USABLE\(pin\) (.*?(?:\\\n.*)?)$", RegexOptions.Multiline)]
    private static partial Regex UsableDefines();
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Stm32f411;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32f411;

/// <summary>
/// The STM32F411's console on its own USB port (the board "blackpill-f411-usb", "consolePort": "usb"; not yet tried on a
/// real board): the setting and the files it builds in (none on the Black Pill's USART1, every one after its own), the
/// board's pins (PA11 and PA12 the USB port's), the USB device (the Pro Micro's descriptors with the board's name), the
/// shared DWC2 driver's rules (no include) and its registers and the chip file's against ST's SVD and RM0383, a build that
/// links every function of the contract with it, what the console takes of the example's flash and RAM, and setup's
/// tools for the board.
/// </summary>
public sealed partial class BlackPillUsbConsoleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The USB console's files, in the order the runtime adds them, at the end of its start-up's.</summary>
    internal static string[] UsbFiles(string chip) =>
        [$"{chip}_usb_console.h", UsbCdcConsole.DescriptorsFileName, UsbCdcConsole.CdcFileName,
            UsbCdcConsole.Dwc2ControllerFileName, ArmV7MRuntime.UsbFileName, ArmV7MRuntime.UsbConsoleFileName, $"{chip}_usb.c"];

    [Fact]
    public void The_console_is_USART1_unless_the_board_says_usb_and_only_then_are_the_USB_files_built_in()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", """{ "inherits": "blackpill-f411", "consolePort": "usb" }"""),
            ("odd", """{ "inherits": "blackpill-f411", "consolePort": "uart1" }""")));
        var runtime = new Stm32f411Runtime();
        var blackPill = Targets.Load("blackpill-f411");

        Assert.Equal("uart0", blackPill.Setting(UsbCdcConsole.ConsolePortSetting));
        Assert.False(Stm32f411Runtime.ConsoleOnUsb(blackPill));
        var files = runtime.Startup(blackPill).Files.Select(f => f.FileName).ToList();
        Assert.All(UsbFiles("stm32f411"), file => Assert.DoesNotContain(file, files));

        foreach (var board in new[] { Targets.Load("blackpill-f411-usb"), targets.Load("own") })
        {
            Assert.True(Stm32f411Runtime.ConsoleOnUsb(board));
            var withUsb = runtime.Startup(board).Files.Select(f => f.FileName).ToList();
            Assert.Equal(UsbFiles("stm32f411"), withUsb[^7..]);
            Assert.Equal(files, withUsb[..^7]);
        }

        var usb = Targets.Load("blackpill-f411-usb");
        Assert.Equal(["blackpill-f411-usb", "blackpill-f411", "stm32f411ce", "armv7m"], usb.InheritanceChain);
        Assert.Equal(("stlink", "STM32F411CE", "Black Pill"), (usb.Flasher, usb.Setting("probeRs.chip"), usb.Setting("boardName")));
        Assert.Equal(("0x1209", "0x0001", "ChipSharp", "ChipSharp Black Pill"),
            (usb.Setting("usb.vid"), usb.Setting("usb.pid"), usb.Setting("usb.manufacturer"), usb.Setting("usb.product")));
        Assert.Equal("ChipSharp STM32F411", Targets.Load("stm32f411ce").Setting("usb.product"));
        Assert.True(usb.HasConsole && usb.HasCapability("consoleInput") && usb.IsComplete);
        Assert.Equal("Target 'odd': 'consolePort' is \"uart1\"; the STM32F411CE's console is on \"uart0\" (USART1, PA9 TX " +
            "and PA10 RX, at 115200 baud) or \"usb\" (the chip's own USB port, a CDC serial port).",
            Assert.Throws<ChipSharpException>(() => runtime.Startup(targets.Load("odd"))).Message);
    }

    /// <summary>
    /// PA11 and PA12 are the USB port's on the board: no plain pin, pin event or PWM output there (chipsharp check refuses
    /// them as constants), every other pin of the Black Pill's still the program's, USART1 (PA9, PA10) Uart's port 0.
    /// </summary>
    [Fact]
    public void The_USB_ports_pins_are_no_pins_of_the_programs()
    {
        static int[] Pins(TargetDescription target, string use) =>
            [.. target.Settings["pinFunctions"]![use]!.AsArray().Select(n => (int)n!)];
        var blackPill = Targets.Load("blackpill-f411");
        var usb = Targets.Load("blackpill-f411-usb");

        foreach (var use in new[] { "pin", "pinEvent", "pwm" })
        {
            Assert.Equal(Pins(blackPill, use).Where(pin => pin is not (11 or 12)), Pins(usb, use));
            Assert.Contains(11, Pins(blackPill, use));
        }

        Assert.Equal(Pins(blackPill, "adc"), Pins(usb, "adc"));
        Assert.Equal([9], Pins(usb, "uart0.tx"));
        Assert.Equal([10], Pins(usb, "uart0.rx"));

        // the runtime's mask leaves them out too, on the USB build alone (stm32f411_chip.h)
        var header = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32f411", Stm32f411Runtime.ChipHeaderFileName));
        var masks = UsableMasks().Matches(header.ReplaceLineEndings("\n")).Select(m => ulong.Parse(m.Groups[1].Value, NumberStyles.HexNumber,
            CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(2, masks.Count);
        Assert.Equal(0x0000e000f7ff9fffUL, masks[0]);
        Assert.Equal(masks[0] & ~((1UL << 11) | (1UL << 12)), masks[1]);
    }

    /// <summary>The device is the Pro Micro's (Arduino's CDC function), byte for byte, with the board's product name.</summary>
    [Fact]
    public void The_USB_device_is_the_Pro_Micros_CDC_function_with_the_boards_name_and_pid_codes_test_ids()
    {
        AssertProMicrosDevice(Targets.Load("blackpill-f411-usb"), "ChipSharp Black Pill");
    }

    internal static void AssertProMicrosDevice(TargetDescription target, string product)
    {
        var proMicro = Atmega32u4Runtime.UsbDescriptors(Targets.Load("promicro"));
        var usb = UsbCdcConsole.Descriptors(target);

        Assert.Equal((0x1209, 0x0001), (usb.VendorId, usb.ProductId));
        Assert.Equal(proMicro.Device, usb.Device);
        Assert.Equal(proMicro.Configuration, usb.Configuration);
        Assert.Equal(proMicro.Languages, usb.Languages);
        Assert.Equal(proMicro.Manufacturer, usb.Manufacturer);
        Assert.Equal(product, Encoding.Unicode.GetString(usb.Product.AsSpan(2)));
        var file = UsbCdcConsole.DescriptorsFile(target);
        Assert.Contains("// USB 1209:0001: pid.codes' Test PID, for testing only", file.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("#include", file.Content, StringComparison.Ordinal);
    }

    /// <summary>
    /// The shared driver includes nothing; its registers, at their offsets from the core's base (RM0383 22.16.6 Table
    /// 134), are the STM32F411's OTG_FS's in ST's SVD, and its bits are the SVD's fields. Its FIFO windows (0x1000 a FIFO
    /// from 0x1000: RM0383 22.16.1, Figure 251) and DIEPTXFn's step are the manual's (the SVD has neither the windows nor
    /// the device-mode names of DIEPTXF0, GRXSTSP).
    /// </summary>
    [Fact]
    public void The_shared_driver_includes_nothing_and_its_registers_are_the_STM32F411s_OTG_FS_in_the_SVD()
    {
        var driver = Shared(UsbCdcConsole.Dwc2ControllerFileName);
        Assert.DoesNotContain("#include", driver, StringComparison.Ordinal);
        var svd = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "STM32F411.svd"));
        var defines = Defines(driver);
        const ulong Base = 0x50000000;
        Assert.Equal(Base, svd.Peripheral("OTG_FS_GLOBAL")!.Base);

        foreach (var (define, register) in new[]
                 {
                     ("GOTGINT", "OTG_FS_GLOBAL_FS_GOTGINT"), ("GAHBCFG", "OTG_FS_GLOBAL_FS_GAHBCFG"),
                     ("GUSBCFG", "OTG_FS_GLOBAL_FS_GUSBCFG"), ("GRSTCTL", "OTG_FS_GLOBAL_FS_GRSTCTL"),
                     ("GINTSTS", "OTG_FS_GLOBAL_FS_GINTSTS"), ("GINTMSK", "OTG_FS_GLOBAL_FS_GINTMSK"),
                     ("GRXFSIZ", "OTG_FS_GLOBAL_FS_GRXFSIZ"), ("DIEPTXF1", "OTG_FS_GLOBAL_FS_DIEPTXF1"),
                     ("DCFG", "OTG_FS_DEVICE_FS_DCFG"), ("DCTL", "OTG_FS_DEVICE_FS_DCTL"),
                     ("DIEPMSK", "OTG_FS_DEVICE_FS_DIEPMSK"), ("DOEPMSK", "OTG_FS_DEVICE_FS_DOEPMSK"),
                     ("DAINT", "OTG_FS_DEVICE_FS_DAINT"), ("DAINTMSK", "OTG_FS_DEVICE_FS_DAINTMSK"),
                     ("DIEPCTL0", "OTG_FS_DEVICE_FS_DIEPCTL0"), ("DIEPINT0", "OTG_FS_DEVICE_DIEPINT0"),
                     ("DIEPTSIZ0", "OTG_FS_DEVICE_DIEPTSIZ0"), ("DOEPCTL0", "OTG_FS_DEVICE_DOEPCTL0"),
                     ("DOEPINT0", "OTG_FS_DEVICE_DOEPINT0"), ("DOEPTSIZ0", "OTG_FS_DEVICE_DOEPTSIZ0"),
                     ("PCGCCTL", "OTG_FS_PWRCLK_FS_PCGCCTL"),
                 })
        {
            Assert.True(svd.Register(register)?.Address == Base + defines[define], $"{define}: {register}");
        }

        // endpoint n's registers 0x20 apart, DIEPTXFn 4 apart (the SVD's endpoints 1-3 and DIEPTXF2-3)
        for (ulong n = 1; n <= 3; n++)
        {
            Assert.Equal(svd.Register($"OTG_FS_DEVICE_DIEPCTL{n}")!.Address, Base + defines["DIEPCTL0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG_FS_DEVICE_DIEPTSIZ{n}")!.Address, Base + defines["DIEPTSIZ0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG_FS_DEVICE_DOEPCTL{n}")!.Address, Base + defines["DOEPCTL0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG_FS_DEVICE_DOEPINT{n}")!.Address, Base + defines["DOEPINT0"] + defines["IN_STEP"] * n);
            Assert.Equal(svd.Register($"OTG_FS_GLOBAL_FS_DIEPTXF{n}")!.Address, Base + defines["DIEPTXF1"] + 4 * (n - 1));
        }

        // not in the SVD: RM0383 22.16.6 Table 134's GRXSTSP at 0x020 and DIEPTXF0 (HNPTXFSIZ) at 0x028, the FIFO windows
        Assert.Equal((0x020UL, 0x028UL, 0x1000UL, 0x1000UL), (defines["GRXSTSP"], defines["DIEPTXF0"], defines["FIFO0"], defines["FIFO_STEP"]));

        foreach (var (define, register, field) in new[]
                 {
                     ("GAHBCFG_GINT", "OTG_FS_GLOBAL_FS_GAHBCFG", "GINT"), ("GUSBCFG_PHYSEL", "OTG_FS_GLOBAL_FS_GUSBCFG", "PHYSEL"),
                     ("GUSBCFG_FHMOD", "OTG_FS_GLOBAL_FS_GUSBCFG", "FHMOD"), ("GUSBCFG_FDMOD", "OTG_FS_GLOBAL_FS_GUSBCFG", "FDMOD"),
                     ("GRSTCTL_CSRST", "OTG_FS_GLOBAL_FS_GRSTCTL", "CSRST"), ("GRSTCTL_RXFFLSH", "OTG_FS_GLOBAL_FS_GRSTCTL", "RXFFLSH"),
                     ("GRSTCTL_TXFFLSH", "OTG_FS_GLOBAL_FS_GRSTCTL", "TXFFLSH"), ("GRSTCTL_AHBIDL", "OTG_FS_GLOBAL_FS_GRSTCTL", "AHBIDL"),
                     ("GINT_RXFLVL", "OTG_FS_GLOBAL_FS_GINTSTS", "RXFLVL"), ("GINT_USBRST", "OTG_FS_GLOBAL_FS_GINTSTS", "USBRST"),
                     ("GINT_ENUMDNE", "OTG_FS_GLOBAL_FS_GINTSTS", "ENUMDNE"), ("GINT_IEPINT", "OTG_FS_GLOBAL_FS_GINTSTS", "IEPINT"),
                     ("GINT_OEPINT", "OTG_FS_GLOBAL_FS_GINTSTS", "OEPINT"), ("DCFG_NZLSOHSK", "OTG_FS_DEVICE_FS_DCFG", "NZLSOHSK"),
                     ("DCTL_SDIS", "OTG_FS_DEVICE_FS_DCTL", "SDIS"), ("DCTL_CGINAK", "OTG_FS_DEVICE_FS_DCTL", "CGINAK"),
                     ("DIEPMSK_XFRCM", "OTG_FS_DEVICE_FS_DIEPMSK", "XFRCM"), ("DIEPMSK_TOM", "OTG_FS_DEVICE_FS_DIEPMSK", "TOM"),
                     ("DOEPMSK_XFRCM", "OTG_FS_DEVICE_FS_DOEPMSK", "XFRCM"), ("DOEPMSK_STUPM", "OTG_FS_DEVICE_FS_DOEPMSK", "STUPM"),
                     ("EPCTL_USBAEP", "OTG_FS_DEVICE_DIEPCTL1", "USBAEP"), ("EPCTL_STALL", "OTG_FS_DEVICE_FS_DIEPCTL0", "STALL"),
                     ("EPCTL_CNAK", "OTG_FS_DEVICE_DIEPCTL1", "CNAK"), ("EPCTL_SNAK", "OTG_FS_DEVICE_DIEPCTL1", "SNAK"),
                     ("EPCTL_SD0PID", "OTG_FS_DEVICE_DIEPCTL1", "SD0PID_SEVNFRM"), ("EPCTL_EPDIS", "OTG_FS_DEVICE_DIEPCTL1", "EPDIS"),
                     ("EPCTL_EPENA", "OTG_FS_DEVICE_DOEPCTL2", "EPENA"), ("EPINT_XFRC", "OTG_FS_DEVICE_DIEPINT1", "XFRC"),
                     ("EPINT_EPDISD", "OTG_FS_DEVICE_DIEPINT1", "EPDISD"), ("DIEPINT_INEPNE", "OTG_FS_DEVICE_DIEPINT1", "INEPNE"),
                     ("DOEPINT_STUP", "OTG_FS_DEVICE_DOEPINT0", "STUP"),
                 })
        {
            Assert.True(PicoUsbConsoleTests.Field(svd, register, field) == defines[define], $"{define}: {register}.{field}");
        }

        // the fields of more than one bit: their places, and the values the driver writes there
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_GLOBAL_FS_GUSBCFG", "TRDT"), defines["GUSBCFG_TRDT_MASK"]);
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_GLOBAL_FS_GRSTCTL", "TXFNUM"), 0x1fUL << (int)defines["GRSTCTL_TXFNUM_SHIFT"]);
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_DEVICE_FS_DCFG", "DAD"), defines["DCFG_DAD"]);
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_DEVICE_FS_DCFG", "DSPD"), defines["DCFG_DSPD_FULL"]);
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_DEVICE_DIEPCTL1", "TXFNUM"), 0xfUL << (int)defines["EPCTL_TXFNUM_SHIFT"]);
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_DEVICE_DIEPCTL1", "EPTYP"), defines["EPCTL_EPTYP_INTERRUPT"]);
        Assert.Equal(2UL << 18, defines["EPCTL_EPTYP_BULK"]);
        Assert.Equal(PicoUsbConsoleTests.Field(svd, "OTG_FS_DEVICE_FS_DIEPCTL0", "MPSIZ"), defines["EPCTL_MPSIZ0"]);
        Assert.Equal(1UL << (int)ulong.TrailingZeroCount(PicoUsbConsoleTests.Field(svd, "OTG_FS_DEVICE_DIEPTSIZ1", "PKTCNT")),
            defines["TSIZ_ONE_PACKET"]);
        Assert.Equal(3UL << svd.Register("OTG_FS_DEVICE_DOEPTSIZ0")!.Fields.Single(f => f.Name == "STUPCNT").Offset, defines["TSIZ_SETUPS"]);
        // DCFG's reserved bits keep their reset value: the driver's fields are the rest
        Assert.Equal(0x02200000UL, svd.Register("OTG_FS_DEVICE_FS_DCFG")!.Reset);
        Assert.Equal(0UL, defines["DCFG_FIELDS"] & 0x02200000UL);
        Assert.Equal(defines["DCFG_DSPD_FULL"] | defines["DCFG_NZLSOHSK"] | defines["DCFG_DAD"] | PicoUsbConsoleTests.Field(svd,
            "OTG_FS_DEVICE_FS_DCFG", "PFIVL"), defines["DCFG_FIELDS"]);

        // the FIFO RAM's layout fits the STM32F411's 1.25 KB (RM0383 22.2) and the receive FIFO the minimum of 22.13.1
        Assert.Equal(144UL, defines["RX_FIFO_WORDS"] + defines["TX0_WORDS"] + 2 * defines["TX_WORDS"] + defines["SEND_FIFO_WORDS"]);
        Assert.True(defines["RX_FIFO_WORDS"] >= 64 / 4 + 2 + 10);
    }

    /// <summary>
    /// The chip's file: OTG_FS's clock, pins, interrupt and GCCFG by ST's SVD names, and the facts the SVD has not
    /// (NOVBUSSENS, the FIFO RAM, AF10, TRDT), each its manual's.
    /// </summary>
    [Fact]
    public void The_chips_file_uses_the_SVDs_names_and_the_manuals_facts()
    {
        var glue = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32f411", Stm32f411Runtime.UsbFileName));
        var svd = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "STM32F411.svd"));
        var defines = Defines(glue);

        Assert.Contains("#define USB_BASE OTG_FS_GLOBAL_FS_GOTGCTL_ADDRESS", glue, StringComparison.Ordinal);
        Assert.Contains("RCC_AHB2ENR_OTGFSEN_MASK", glue, StringComparison.Ordinal);
        Assert.Equal(1UL << 7, PicoUsbConsoleTests.Field(svd, "RCC_AHB2ENR", "OTGFSEN"));
        Assert.Equal(67, svd.Interrupts.Single(i => i.Name == "OTG_FS").Number);
        Assert.Contains("void chipsharp_isr_irq67(void)", glue, StringComparison.Ordinal);
        Assert.Contains("STM32F411CE_IRQ_OTG_FS", glue, StringComparison.Ordinal);
        Assert.Equal(1UL << 16, PicoUsbConsoleTests.Field(svd, "OTG_FS_GLOBAL_FS_GCCFG", "PWRDWN"));

        // RM0383 22.16.2 GCCFG's NOVBUSSENS, bit 21, which the SVD leaves out (its fields end at SOFOUTEN, bit 20)
        Assert.Equal(1UL << 21, defines["GCCFG_NOVBUSSENS"]);
        Assert.DoesNotContain(svd.Register("OTG_FS_GLOBAL_FS_GCCFG")!.Fields, f => (f.Mask & (1UL << 21)) != 0);
        // RM0383 22.2: 1.25 KB of FIFO RAM; DS10314 Table 9: PA11 and PA12's AF10; RM0383 Table 132: TRDT 6 at 32 MHz and up
        Assert.Equal((1280UL, 10UL, 6UL), (defines["USB_FIFO_BYTES"], defines["AF_OTG_FS"], defines["USB_TRDT"]));
        // the options' TRDT is the driver's, and both are GUSBCFG's place for it
        Assert.Contains("#define DWC2_TRDT(value) ((value) << 10)", glue, StringComparison.Ordinal);
        Assert.Contains("#define DWC2_TRDT(value) ((value) << 10)", Shared(UsbCdcConsole.Dwc2ControllerFileName), StringComparison.Ordinal);
        // SYSRESETREQ with its key (ARMv7-M ARM B3.2.6)
        AssertSystemReset(glue);
    }

    /// <summary>
    /// A program that takes the address of every function the board's target has links with the runtime's files alone
    /// on "blackpill-f411-usb": the console's are stm32f411_usb.c's, with OTG_FS's interrupt (IRQ 67), the program's end
    /// that goes on answering the PC and the HardFault's; ConsolePort is the USB port's; USART1 is still Uart's.
    /// </summary>
    [PicoFact]
    public void A_build_with_the_USB_console_defines_every_function_of_the_contract()
    {
        var target = Targets.Load("blackpill-f411-usb").WithoutHeap();
        var (names, symbols) = PicoUsbConsoleTests.LinkContract(target, new Stm32f411Runtime(), _scratch);

        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        foreach (var symbol in new[] { "chipsharp_isr_irq67", "chipsharp_isr_hardfault", "stm32f411_usb_start",
                     "stm32f411_usb_before_halt", "chipsharp_usb_write", "chipsharp_usb_read", "chipsharp_usb_port_write",
                     "chipsharp_dwc2_usb_interrupt", "chipsharp_dwc2_usb_start", "chipsharp_usb_setup", "chipsharp_usb_class_device",
                     "ChipSharp_Runtime_UartOpen", "stm32_usart_started" })
        {
            Assert.Contains(symbol, symbols.Keys);
        }
    }

    /// <summary>
    /// The example on its board: the USB console (the CDC function, the DWC2 driver, the chip's file and the descriptors)
    /// within its budget, from the linker's map of the example built as chipsharp build builds it.
    /// </summary>
    [PicoFact]
    [RunsLong]
    public async Task The_USB_console_of_the_example_takes_no_more_than_its_budget()
    {
        var sizes = await UsbConsoleSizes.MeasureAsync("blackpill-usb-serial", "blackpill-f411-usb", new Stm32f411Runtime(),
            "stm32f411_usb.c", _scratch);
        output.WriteLine(sizes.ToString());

        Assert.InRange(sizes.Driver.Flash, 1, 3584);
        Assert.InRange(sizes.Chip.Flash, 1, 1024);
        Assert.InRange(sizes.Flash, 1, 6656);
        Assert.InRange(sizes.Ram, 1, 768);
    }

    /// <summary>
    /// chipsharp setup -t blackpill-f411-usb: the Black Pill's tools, inherited (LLVM to build, probe-rs to flash, Renode
    /// to emulate, the ST-LINK's driver); --check, run here with a stand-in for where the tools are, names those and no
    /// driver for the console, which Windows' own CDC driver takes.
    /// </summary>
    [Fact]
    public void Setup_gives_the_board_the_Black_Pills_tools_and_no_driver_for_the_console()
    {
        AssertSetupTools("blackpill-f411-usb", "blackpill-f411", _scratch);
    }

    internal static void AssertSetupTools(string board, string inherited, string scratch)
    {
        var tools = TargetTools.Read(Targets.Load(board));
        var parent = TargetTools.Read(Targets.Load(inherited));
        Assert.Equal(parent.Build, tools.Build);
        Assert.Equal(parent.Flash, tools.Flash);
        Assert.Equal(parent.Fallback, tools.Fallback);
        Assert.Equal(parent.Emulate, tools.Emulate);
        Assert.Equal(parent.Drivers, tools.Drivers);
        Assert.Equal(["llvm"], tools.Build);
        // no tool to flash: ChipSharp's own ST-LINK client (stlink); probe-rs is the fallback (--with-fallback)
        Assert.Empty(tools.Flash);
        Assert.Equal(["probe-rs"], tools.Fallback);
        Assert.Equal(["renode"], tools.Emulate);
        Assert.Equal(["ST-LINK V2, USB 0483:3748: ST's STSW-LINK009 driver, or WinUSB with Zadig"], tools.Drivers);

        var root = Path.Combine(scratch, "tools");
        var request = new SetupRequest
        {
            What = board, Command = $"chipsharp setup -t {board}", Targets = [Targets.Load(board)], ToolsRoot = root,
            Manifest = ToolManifest.Load(Path.Combine(Repository.Root, "setup", "tools.json")), Environment = _ => null,
        };
        var text = new StringWriter();

        Assert.Equal(0, ChipSharpSetup.Check(request, new EveryToolFound(), new DriverCheck(Path.Combine(scratch, "no-inf")), text));

        var lines = text.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([
            $"Tools for {board} (build), the tools folder {root}:",
            @"  llvm         build    found    D:\Tools\llvm\llvm.exe",
            "  (--with-fallback adds probe-rs: what chipsharp flash --flasher probe-rs runs in place of the board's own flasher)",
            "  (--with-emulators adds renode: what the repository's simulators and emulators run on)",
            "Drivers, which chipsharp setup does not install:",
            "  ST-LINK V2, USB 0483:3748: ST's STSW-LINK009 driver, or WinUSB with Zadig",
            $"Every tool {board} needs is here.",
        ], lines);
    }

    /// <summary>A stand-in for where the tools are: each at D:\Tools\&lt;id&gt;\&lt;id&gt;.exe.</summary>
    private sealed class EveryToolFound : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) => $@"D:\Tools\{entry.Id}\{entry.Id}.exe";
    }

    internal static string Shared(string file) => File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared", file));

    internal static string ArmV7M(string file) => File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.ArmV7M", file));

    /// <summary>
    /// The chip's USB file ends the 1200-baud touch with armv7m_usb.h's system reset, which it includes: AIRCR at
    /// 0xE000ED0C, SYSRESETREQ with its key VECTKEY 0x05FA (ARMv7-M ARM B3.2.6).
    /// </summary>
    internal static void AssertSystemReset(string glue)
    {
        var armv7m = PicoUsbConsoleTests.Defines(ArmV7M(ArmV7MRuntime.UsbFileName));
        Assert.Equal((0xE000ED0CUL, 0x05FA0004UL), (armv7m["ARMV7M_AIRCR_ADDRESS"], armv7m["ARMV7M_AIRCR_SYSRESETREQ"]));
        Assert.Contains("#include \"armv7m_usb.h\"\n", glue.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("    armv7m_usb_system_reset();\n}\n", glue.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    /// <summary><see cref="PicoUsbConsoleTests.Defines"/>, and the fields of more than one bit: "(2u &lt;&lt; 18)", "(0xfu &lt;&lt; 10)".</summary>
    internal static Dictionary<string, ulong> Defines(string c)
    {
        var values = PicoUsbConsoleTests.Defines(c);
        foreach (Match match in ShiftedDefine().Matches(c.ReplaceLineEndings("\n")))
        {
            var number = match.Groups["value"].Value;
            var value = number.StartsWith("0x", StringComparison.Ordinal)
                ? ulong.Parse(number[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : ulong.Parse(number, CultureInfo.InvariantCulture);
            values.TryAdd(match.Groups["name"].Value, value << int.Parse(match.Groups["shift"].Value, CultureInfo.InvariantCulture));
        }

        return values;
    }

    [GeneratedRegex(@"^#define STM32_USABLE_PINS 0x([0-9a-f]+)ull$", RegexOptions.Multiline)]
    private static partial Regex UsableMasks();

    [GeneratedRegex(@"^#define (?<name>[A-Z][A-Z0-9_]*) \((?<value>0x[0-9a-f]+|\d+)u << (?<shift>\d+)\)\s*(//.*)?$", RegexOptions.Multiline)]
    private static partial Regex ShiftedDefine();
}

/// <summary>
/// What the USB console takes of a program's flash and RAM: an example built as chipsharp build builds it (its TIR's
/// code, then clang and ld.lld with the runtime's files), and ld.lld's map read for the input sections of the console's
/// four objects: the descriptors, the CDC function, the DWC2 driver and the chip's file.
/// </summary>
internal sealed partial record UsbConsoleSizes((long Flash, long Ram) Descriptors, (long Flash, long Ram) Cdc, (long Flash, long Ram) Driver,
    (long Flash, long Ram) Chip, long ProgramFlash)
{
    public long Flash => Descriptors.Flash + Cdc.Flash + Driver.Flash + Chip.Flash;

    public long Ram => Descriptors.Ram + Cdc.Ram + Driver.Ram + Chip.Ram;

    public override string ToString() =>
        $"USB console: flash {Flash} bytes, RAM {Ram} bytes (descriptors {Descriptors.Flash}/{Descriptors.Ram}, CDC {Cdc.Flash}/{Cdc.Ram}, " +
        $"DWC2 driver {Driver.Flash}/{Driver.Ram}, chip's file {Chip.Flash}/{Chip.Ram}); the whole program's flash {ProgramFlash} bytes";

    public static async Task<UsbConsoleSizes> MeasureAsync(string example, string board, IArchRuntime runtime, string chipFile, string scratch)
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(example), Path.Combine(scratch, example));
        var targets = Path.Combine(AppContext.BaseDirectory, "targets");
        var built = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board, TargetsFolder = targets, OutputFolder = Path.Combine(scratch, "built"), KeepIntermediates = true, UseCache = false,
        });
        var program = built.IntermediatePaths.Single(path => path.EndsWith(".ll", StringComparison.Ordinal));
        var target = new TargetLoader(targets).Load(board);
        var folder = Path.Combine(scratch, "linked");
        var code = new GeneratedCode(
        [
            .. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files, .. runtime.Atomics(target).Files,
            new GeneratedFile(Path.GetFileName(program), File.ReadAllText(program)),
        ]);
        new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = "Sizes", UseCache = false }).Build(code, target);
        var sections = MapSections(File.ReadAllLines(Path.Combine(folder, "Sizes.map")));
        (long, long) Of(string source) => sections.TryGetValue(source + ".o", out var size) ? size : (0, 0);
        var all = sections.Values.Sum(size => size.Flash);
        // the same program as chipsharp build's: its sections, but the padding between them
        var used = built.Memory.Code!.Used;
        Assert.InRange((ulong)all, used - used / 32, used);
        return new UsbConsoleSizes(Of(UsbCdcConsole.DescriptorsFileName), Of(UsbCdcConsole.CdcFileName),
            Of(UsbCdcConsole.Dwc2ControllerFileName), Of(chipFile), all);
    }

    /// <summary>The flash (code, constants, the starting values of variables) and RAM (variables) of each object of a map.</summary>
    private static Dictionary<string, (long Flash, long Ram)> MapSections(IEnumerable<string> lines)
    {
        var sizes = new Dictionary<string, (long Flash, long Ram)>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            if (InputSection().Match(line) is not { Success: true } match)
            {
                continue;
            }

            var size = long.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var section = match.Groups["section"].Value;
            var flash = section.StartsWith(".text", StringComparison.Ordinal) || section.StartsWith(".rodata", StringComparison.Ordinal)
                || section.StartsWith(".data", StringComparison.Ordinal) || section.StartsWith(".vectors", StringComparison.Ordinal);
            var ram = section.StartsWith(".data", StringComparison.Ordinal) || section.StartsWith(".bss", StringComparison.Ordinal)
                || section == "COMMON";
            var name = Path.GetFileName(match.Groups["file"].Value);
            var (f, r) = sizes.GetValueOrDefault(name);
            sizes[name] = (f + (flash ? size : 0), r + (ram ? size : 0));
        }

        return sizes;
    }

    [GeneratedRegex(@"^\s*[0-9a-f]+\s+[0-9a-f]+\s+(?<size>[0-9a-f]+)\s+\d+\s+(?<file>\S.*?):\((?<section>[^)]+)\)\s*$")]
    private static partial Regex InputSection();
}

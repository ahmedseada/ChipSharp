using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Stm32f103;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f411;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The Blue Pill's console on its own USB port (the board "bluepill-usb", "consolePort": "usb"; not yet tried on a real
/// board): the setting and the files it builds in (none of them on the Blue Pill's USART1, every one after its own), the
/// USB device it is (the Pro Micro's and the Pico's descriptors, with the board's name), the registers and the packet
/// memory the USB file uses (ST's SVD, RM0008), PA11 and PA12 left to the USB port, a build that links every function of
/// the contract with it, what the USB console takes of the chip (the handoff's budget: 6.5 KB of flash, 0.75 KB of RAM),
/// and chipsharp setup's tools for the board (the Blue Pill's: no driver for the console).
/// </summary>
public sealed partial class BluePillUsbConsoleTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The USB console's files, in the order the runtime adds them, at the end of its start-up's.</summary>
    private static readonly string[] UsbFiles =
    [
        Stm32f103Runtime.UsbConsoleHeaderFileName, UsbCdcConsole.DescriptorsFileName, UsbCdcConsole.CdcFileName,
        ArmV7MRuntime.UsbFileName, ArmV7MRuntime.UsbConsoleFileName, Stm32f103Runtime.UsbFileName,
    ];

    [Fact]
    public void The_console_is_USART1_unless_the_board_says_usb_and_only_then_are_the_USB_files_built_in()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", """{ "inherits": "bluepill", "consolePort": "usb" }"""),
            ("odd", """{ "inherits": "bluepill", "consolePort": "usart2" }""")));
        var runtime = new Stm32f103Runtime();
        var bluepill = Targets.Load("bluepill");
        var usb = Targets.Load("bluepill-usb");

        Assert.Equal("uart0", bluepill.Setting(UsbCdcConsole.ConsolePortSetting));
        Assert.False(Stm32f103Runtime.ConsoleOnUsb(bluepill));
        var files = runtime.Startup(bluepill).Files.Select(f => f.FileName).ToList();
        Assert.All(UsbFiles, file => Assert.DoesNotContain(file, files));

        foreach (var board in new[] { usb, targets.Load("own") })
        {
            Assert.True(Stm32f103Runtime.ConsoleOnUsb(board));
            var withUsb = runtime.Startup(board).Files.Select(f => f.FileName).ToList();
            Assert.Equal(UsbFiles, withUsb[^6..]);
            Assert.Equal(files, withUsb[..^6]);
        }

        Assert.Equal(["bluepill-usb", "bluepill", "stm32f103c8", "armv7m"], usb.InheritanceChain);
        Assert.Equal(("stlink", "STM32F103C8", "Blue Pill"), (usb.Flasher, usb.Setting("probeRs.chip"), usb.Setting("boardName")));
        Assert.Equal(("0x1209", "0x0001", "ChipSharp", "ChipSharp Blue Pill"),
            (usb.Setting("usb.vid"), usb.Setting("usb.pid"), usb.Setting("usb.manufacturer"), usb.Setting("usb.product")));
        Assert.Equal("ChipSharp STM32F103", Targets.Load("stm32f103c8").Setting("usb.product"));
        Assert.True(usb.HasConsole && usb.HasCapability("consoleInput"));
        Assert.Equal("1", usb.Capabilities["uart"]); // USART1, the program's alone now
        Assert.Equal("Target 'odd': 'consolePort' is \"usart2\"; the STM32F103C8's console is on \"uart0\" (USART1, serial " +
            "port 0: PA9 TX and PA10 RX, at 115200 baud) or \"usb\" (the chip's own USB port, a CDC serial port).",
            Assert.Throws<ChipSharpException>(() => runtime.Startup(targets.Load("odd"))).Message);
    }

    /// <summary>
    /// The device is the Pro Micro's (Arduino's CDC function, the runtimes' shared descriptors), byte for byte, with the
    /// board's product name; pid.codes' Test PID, which the descriptors' file says is for testing only.
    /// </summary>
    [Fact]
    public void The_USB_device_is_the_Pro_Micros_CDC_function_with_the_boards_name_and_pid_codes_test_ids()
    {
        var proMicro = Atmega32u4Runtime.UsbDescriptors(Targets.Load("promicro"));
        var target = Targets.Load("bluepill-usb");
        var usb = UsbCdcConsole.Descriptors(target);

        Assert.Equal((0x1209, 0x0001), (usb.VendorId, usb.ProductId));
        Assert.Equal(proMicro.Device, usb.Device);
        Assert.Equal(proMicro.Configuration, usb.Configuration);
        Assert.Equal(75, usb.Configuration.Length);
        Assert.Equal(proMicro.Languages, usb.Languages);
        Assert.Equal(proMicro.Manufacturer, usb.Manufacturer);
        Assert.Equal("ChipSharp Blue Pill", Encoding.Unicode.GetString(usb.Product.AsSpan(2)));

        var file = UsbCdcConsole.DescriptorsFile(target);
        Assert.Equal(UsbCdcConsole.DescriptorsFileName, file.FileName);
        Assert.Contains("// USB 1209:0001: pid.codes' Test PID, for testing only", file.Content, StringComparison.Ordinal);
        // the endpoints the USB file serves: 0x81 interrupt IN of 16 bytes, 0x02 bulk OUT and 0x83 bulk IN of 64
        Assert.Contains(Convert.ToHexString([0x07, 0x05, 0x81, 0x03, 0x10, 0x00]), Convert.ToHexString(usb.Configuration));
        Assert.Contains(Convert.ToHexString([0x07, 0x05, 0x02, 0x02, 0x40, 0x00]), Convert.ToHexString(usb.Configuration));
        Assert.Contains(Convert.ToHexString([0x07, 0x05, 0x83, 0x02, 0x40, 0x00]), Convert.ToHexString(usb.Configuration));
    }

    /// <summary>
    /// The USB file's registers are the generated header's (ST's SVD) at RM0008's addresses and bits; what is not in the
    /// SVD (the packet memory, the core's AIRCR) is its sources' constants, and the buffers it lays out fit the packet
    /// memory without overlapping.
    /// </summary>
    [Fact]
    public void Every_register_the_USB_file_uses_is_the_SVDs_and_its_packet_memory_is_RM0008s()
    {
        var svd = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "STM32F103xx.svd"));
        var source = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32f103", Stm32f103Runtime.UsbFileName));
        var defines = PicoUsbConsoleTests.Defines(source);

        // the USB peripheral (RM0008 23.5: 0x40005C00, the endpoint registers at 0x00-0x1C, CNTR 0x40, ISTR 0x44, DADDR
        // 0x4C, BTABLE 0x50), by the names the file uses
        Assert.Equal(0x40005C00UL, svd.Peripheral("USB")!.Base);
        foreach (var (register, address) in new[] { ("USB_EP0R", 0x40005C00UL), ("USB_CNTR", 0x40005C40UL),
                     ("USB_ISTR", 0x40005C44UL), ("USB_DADDR", 0x40005C4CUL), ("USB_BTABLE", 0x40005C50UL) })
        {
            Assert.True(svd.Register(register)?.Address == address, register);
            Assert.Contains(register, source, StringComparison.Ordinal);
        }

        // endpoint n's register at EP0R + 4 * n (EPR(n)), the four the console uses
        Assert.Contains("#define EPR(n) (*(volatile u32 *)(USB_EP0R_ADDRESS + 4u * (n)))", source, StringComparison.Ordinal);
        Assert.All(Enumerable.Range(1, 3), n => Assert.Equal(0x40005C00UL + 4 * (ulong)n, svd.Register($"USB_EP{n}R")!.Address));

        // EPnR's fields (RM0008 23.5.2), CNTR's, ISTR's, DADDR's
        Assert.Equal((0x8000UL, 0x4000UL, 0x3000UL, 0x0800UL, 0x0600UL, 0x0080UL, 0x0040UL, 0x0030UL, 0x000FUL),
            (PicoUsbConsoleTests.Field(svd, "USB_EP0R", "CTR_RX"), PicoUsbConsoleTests.Field(svd, "USB_EP0R", "DTOG_RX"),
                PicoUsbConsoleTests.Field(svd, "USB_EP0R", "STAT_RX"), PicoUsbConsoleTests.Field(svd, "USB_EP0R", "SETUP"),
                PicoUsbConsoleTests.Field(svd, "USB_EP0R", "EP_TYPE"), PicoUsbConsoleTests.Field(svd, "USB_EP0R", "CTR_TX"),
                PicoUsbConsoleTests.Field(svd, "USB_EP0R", "DTOG_TX"), PicoUsbConsoleTests.Field(svd, "USB_EP0R", "STAT_TX"),
                PicoUsbConsoleTests.Field(svd, "USB_EP0R", "EA")));
        Assert.Equal((0x1UL, 0x2UL, 0x400UL, 0x8000UL), (PicoUsbConsoleTests.Field(svd, "USB_CNTR", "FRES"),
            PicoUsbConsoleTests.Field(svd, "USB_CNTR", "PDWN"), PicoUsbConsoleTests.Field(svd, "USB_CNTR", "RESETM"),
            PicoUsbConsoleTests.Field(svd, "USB_CNTR", "CTRM")));
        Assert.Equal((0xFUL, 0x400UL, 0x8000UL), (PicoUsbConsoleTests.Field(svd, "USB_ISTR", "EP_ID"),
            PicoUsbConsoleTests.Field(svd, "USB_ISTR", "RESET"), PicoUsbConsoleTests.Field(svd, "USB_ISTR", "CTR")));
        Assert.Equal((0x7FUL, 0x80UL), (PicoUsbConsoleTests.Field(svd, "USB_DADDR", "ADD"), PicoUsbConsoleTests.Field(svd, "USB_DADDR", "EF")));
        // its clock (RCC_APB1ENR.USBEN, bit 23) and the 48 MHz the start-up gives it (RCC_CFGR.USBPRE, the SVD's
        // OTGFSPRE, bit 22: 0 = the PLL / 1.5, RM0008 7.3.2), which stm32f103_runtime.c leaves 0
        Assert.Equal(1UL << 23, PicoUsbConsoleTests.Field(svd, "RCC_APB1ENR", "USBEN"));
        Assert.Equal(1UL << 22, PicoUsbConsoleTests.Field(svd, "RCC_CFGR", "OTGFSPRE"));
        Assert.Contains("RCC_APB1ENR_USBEN_MASK", source, StringComparison.Ordinal);
        Assert.DoesNotContain("OTGFSPRE", File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32f103",
            "stm32f103_runtime.c")).Split("RCC_CFGR = ")[1].Split(';')[0], StringComparison.Ordinal);
        // its interrupt: USB_LP_CAN_RX0 (RM0008 Table 63), IRQ 20, which the SVD names CAN1_RX0
        Assert.Equal(20, svd.Interrupts.Single(i => i.Name == "CAN1_RX0").Number);
        Assert.Equal(20UL, defines["STM32F103_IRQ_USB_LP"]);
        Assert.Contains("void chipsharp_isr_irq20(void)", source, StringComparison.Ordinal);

        // what the SVD does not have, by its sources: the packet memory at 0x40006000, 512 bytes (RM0008 23.3.1, 23.5.3),
        // COUNTn_RX for 64 bytes (BL_SIZE 1, NUM_BLOCK 1: Table 177), and AIRCR's SYSRESETREQ with its key (ARMv7-M ARM
        // B3.2.6)
        Assert.Null(svd.Peripherals.FirstOrDefault(p => p.Base == 0x40006000UL));
        Assert.Equal((0x40006000UL, 512UL, 0x8400UL), (defines["PMA"], defines["PMA_SIZE"], defines["RX_64_BYTES"]));
        BlackPillUsbConsoleTests.AssertSystemReset(source);
        Assert.Equal(32 * (1 + ((0x8400UL >> 10) & 0x1F)), 64UL); // two blocks of 32 bytes

        // the buffers: after the buffer table's 4 entries of 8 bytes, none overlapping, all in the 512 bytes
        (string Name, ulong Size)[] buffers =
            [("EP0_RX_BUFFER", 64), ("EP0_TX_BUFFER", 64), ("ACM_BUFFER", 16), ("RECEIVE_BUFFER", 64), ("SEND_BUFFER", 64)];
        var spans = buffers.Select(b => (Start: defines[b.Name], End: defines[b.Name] + b.Size)).OrderBy(s => s.Start).ToList();
        Assert.True(spans[0].Start >= 4 * 8);
        Assert.All(spans.Zip(spans.Skip(1)), pair => Assert.True(pair.First.End <= pair.Second.Start));
        Assert.True(spans[^1].End <= defines["PMA_SIZE"]);
        Assert.All(spans, span => Assert.Equal(0UL, span.Start % 2)); // half-word addresses
    }

    /// <summary>
    /// PA11 and PA12 are the USB port's on bluepill-usb: chipsharp check refuses them as pins, watched pins and PWM
    /// outputs (the board's "pinFunctions"), saying what they are; the runtime leaves them out of the pins it uses (its
    /// header, under the build's marker) and refuses PA11 as a PWM pin it learns only as it runs. The Blue Pill keeps them.
    /// </summary>
    [Fact]
    public void PA11_and_PA12_are_the_USB_ports_and_no_pins_of_the_programs()
    {
        var bluepill = Targets.Load("bluepill");
        var usb = Targets.Load("bluepill-usb");
        List<int> Pins(TargetDescription target, string function) =>
            [.. target.Settings["pinFunctions"]![function]!.AsArray().Select(n => (int)n!)];

        foreach (var function in new[] { "pin", "pinEvent", "pwm" })
        {
            Assert.Equal(Pins(bluepill, function).Where(pin => pin is not (11 or 12)), Pins(usb, function));
        }

        Assert.Contains(11, Pins(bluepill, "pwm"));
        Assert.Equal("11", usb.Capabilities["pwm"]);
        Assert.Equal([9], Pins(usb, "uart0.tx")); // USART1 stays serial port 0, on PA9 and PA10
        Assert.Equal([10], Pins(usb, "uart0.rx"));

        const string Program = """
            Pin.Output(12);
            Pin.Watch(11);
            Pwm.Output(11, 1000);

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(45);
            """;
        Assert.True(PinUseCheckTests.Check(bluepill, Program).IsSupported);
        var messages = PinUseCheckTests.Messages(PinUseCheckTests.Check(usb, Program));
        Assert.Equal(3, messages.Count);
        Assert.StartsWith("pin 12 (PA12) cannot be a pin a program uses on the target 'bluepill-usb'. pin 12 (PA12) is the USB " +
            "port's D+, the console's.", messages[0], StringComparison.Ordinal);
        Assert.StartsWith("pin 11 (PA11) cannot be watched (the pin event) on the target 'bluepill-usb'. pin 11 (PA11) is the " +
            "USB port's D-, the console's.", messages[1], StringComparison.Ordinal);
        Assert.StartsWith("pin 11 (PA11) cannot be a PWM output on the target 'bluepill-usb'.", messages[2], StringComparison.Ordinal);

        // the runtime: STM32_USABLE_PINS without PA11 and PA12 under the marker; PWM refuses PA11 there
        string Runtime(string file) => File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Stm32f103", file))
            .ReplaceLineEndings("\n");
        var header = Runtime("stm32f103_chip.h");
        var marked = header[header.IndexOf("#if defined(STM32F103_USB_CONSOLE)", StringComparison.Ordinal)..];
        marked = marked[..marked.IndexOf("#else", StringComparison.Ordinal)];
        Assert.Contains("(1ull << STM32F103C8_PIN_PA11) | (1ull << STM32F103C8_PIN_PA12)", marked, StringComparison.Ordinal);
        Assert.Contains("#if __has_include(\"stm32f103_usb_console.h\")\n", header, StringComparison.Ordinal);
        Assert.Contains("#if defined(STM32F103_USB_CONSOLE)\n    // the console on the USB port (stm32f103_usb.c): PA11 is its D-",
            Runtime("stm32f103_pwm.c"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A program that takes the address of every function the board's target has links with the runtime's files alone
    /// on "bluepill-usb": the console's functions are stm32f103_usb.c's (USART1's console is not built in: two of each
    /// would not link), with the USB interrupt (IRQ 20), the program's end that goes on answering the PC and the
    /// HardFault's.
    /// </summary>
    [PicoFact]
    public void A_build_with_the_USB_console_defines_every_function_of_the_contract()
    {
        var target = Targets.Load("bluepill-usb").WithoutHeap();
        var (names, symbols) = PicoUsbConsoleTests.LinkContract(target, new Stm32f103Runtime(), _scratch);

        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        Assert.Contains("ChipSharp_Runtime_ConsolePortConnected", names);
        // the USB classes, device mode and the line control beside the console; not CAN, whose bxCAN shares its SRAM with
        // the USB port's (the runtime refuses its files there, as chipsharp check refuses Can first)
        Assert.Contains("ChipSharp_Runtime_UsbKeyboardKey", names);
        Assert.Contains("ChipSharp_Runtime_UsbDiskOpen", names);
        Assert.Contains("ChipSharp_Runtime_I2cTargetOpen", names);
        Assert.Contains("ChipSharp_Runtime_UartDriverEnable", names);
        Assert.Equal(["can"], Contract.ContractParts.Refused(new Stm32f103Runtime(), target));
        Assert.DoesNotContain(names, name => name.StartsWith("ChipSharp_Runtime_Can", StringComparison.Ordinal));
        Assert.Contains("bxCAN and USB share their 512 bytes of SRAM",
            Assert.Throws<ChipSharpException>(() => new Stm32f103Runtime().Can(target)).Message);
        foreach (var symbol in new[] { "chipsharp_isr_irq20", "chipsharp_isr_hardfault", "stm32f103_usb_start",
                     "stm32f103_usb_before_halt", "chipsharp_usb_write", "chipsharp_usb_read", "chipsharp_usb_setup",
                     "chipsharp_usb_class_device", "chipsharp_usb_port_write", "chipsharp_isr_irq37" })
        {
            Assert.Contains(symbol, symbols.Keys);
        }
    }

    /// <summary>
    /// examples/bluepill-usb-serial built for bluepill-usb: the USB console (the CDC function, the driver with this
    /// chip's part, the descriptors), counted from the linker's map by the objects they come from, within the budget;
    /// and bluepill-serial, the Blue Pill's biggest program with the heap, still builds on the board.
    /// </summary>
    [PicoFact]
    public void The_USB_console_takes_at_most_6_5_KB_of_flash_and_0_75_KB_of_RAM()
    {
        var target = Targets.Load("bluepill-usb");
        var source = File.ReadAllText(Path.Combine(Repository.Examples, "bluepill-usb-serial", "Program.cs"));
        var folder = Path.Combine(_scratch, "usb");
        Stm32f103Build.Build(source, "BluePillUsbSerial", folder, target, useCache: false);
        var sizes = MapSizes(File.ReadAllText(Path.Combine(folder, "BluePillUsbSerial.map")));

        var cdc = sizes.GetValueOrDefault(UsbCdcConsole.CdcFileName + ".o");
        var driver = sizes.GetValueOrDefault(Stm32f103Runtime.UsbFileName + ".o");
        var descriptors = sizes.GetValueOrDefault(UsbCdcConsole.DescriptorsFileName + ".o");
        var flash = cdc.Flash + driver.Flash + descriptors.Flash;
        var ram = cdc.Ram + driver.Ram + descriptors.Ram;
        output.WriteLine($"the USB console: flash {flash} bytes (the CDC function {cdc.Flash}, the driver and the chip's part " +
            $"{driver.Flash}, the descriptors {descriptors.Flash}), RAM {ram} bytes (the CDC function {cdc.Ram}, the driver " +
            $"{driver.Ram}, the descriptors {descriptors.Ram})");
        Assert.True(cdc.Flash > 1024 && driver.Flash > 1024 && descriptors.Flash > 100, string.Join(", ", sizes));
        Assert.True(cdc.Flash <= 2458, $"the CDC function: {cdc.Flash} bytes of flash");
        Assert.True(driver.Flash <= 3891, $"the driver and the chip's part: {driver.Flash} bytes of flash");
        Assert.True(descriptors.Flash <= 200, $"the descriptors: {descriptors.Flash} bytes");
        Assert.True(flash <= 6656, $"the USB console: {flash} bytes of flash");
        Assert.True(ram <= 768, $"the USB console: {ram} bytes of RAM (the CDC function {cdc.Ram}, the driver {driver.Ram})");
        Assert.True(driver.Ram <= 200, $"the driver: {driver.Ram} bytes of RAM");

        // the Blue Pill's prompt with the heap (a Dictionary, strings) builds on bluepill-usb too, in its memory
        var serial = File.ReadAllText(Path.Combine(Repository.Examples, "bluepill-serial", "Program.cs"));
        var program = Stm32f103Build.Build(serial, "BluePillSerial", Path.Combine(_scratch, "serial"), target);
        Assert.Contains("chipsharp_usb_write", program.File.Symbols.Keys);
        Assert.Contains("chipsharp_heap_memory", program.File.Symbols.Keys);
    }

    /// <summary>
    /// chipsharp setup's tools for bluepill-usb are the Blue Pill's ("tools", inherited): LLVM to build, probe-rs to flash,
    /// Renode with --with-emulators, the ST-LINK's driver; --check (in-process, with a stand-in locator, nothing on the PC
    /// looked at) names them, and no driver for the console, which is a CDC serial port Windows drives itself.
    /// </summary>
    [Fact]
    public void Setup_gives_bluepill_usb_the_Blue_Pills_tools_and_no_driver_for_the_console()
    {
        var usb = TargetTools.Read(Targets.Load("bluepill-usb"));
        var bluepill = TargetTools.Read(Targets.Load("bluepill"));

        Assert.Equal(bluepill.Build, usb.Build);
        Assert.Equal(bluepill.Flash, usb.Flash);
        Assert.Equal(bluepill.Fallback, usb.Fallback);
        Assert.Equal(bluepill.Emulate, usb.Emulate);
        Assert.Equal(bluepill.Drivers, usb.Drivers);
        Assert.Equal(["llvm"], usb.Build);
        Assert.Empty(usb.Flash);                      // stlink, ChipSharp's own
        Assert.Equal(["probe-rs"], usb.Fallback);
        Assert.Equal(["renode"], usb.Emulate);
        Assert.Equal(["ST-LINK V2, USB 0483:3748: ST's STSW-LINK009 driver, or WinUSB with Zadig"], usb.Drivers);

        var root = Path.Combine(_scratch, "tools");
        var manifest = ToolManifest.Load(Path.Combine(Repository.Root, "setup", "tools.json"));
        var found = new Dictionary<string, string>
        {
            ["llvm"] = @"C:\Program Files\LLVM\bin\clang.exe", ["probe-rs"] = @"D:\Tools\probe-rs\probe-rs.exe",
            ["renode"] = @"D:\Tools\renode\renode.exe",
        };
        foreach (var withEmulators in new[] { false, true })
        {
            var request = new SetupRequest
            {
                What = "bluepill-usb", Command = "chipsharp setup -t bluepill-usb", Targets = [Targets.Load("bluepill-usb")],
                Manifest = manifest, ToolsRoot = root, WithEmulators = withEmulators, Environment = _ => null,
            };
            var output = new StringWriter();

            Assert.Equal(0, ChipSharpSetup.Check(request, new FoundTools(found), new DriverCheck(Path.Combine(_scratch, "no-inf")), output));

            var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal($"Tools for bluepill-usb (build{(withEmulators ? ", emulate" : "")}), the tools folder {root}:", lines[0]);
            Assert.Equal(@"  llvm         build    found    C:\Program Files\LLVM\bin\clang.exe", lines[1]);
            // the tools found, then what --with-fallback (probe-rs, the outside tool stlink replaced) and --with-emulators add
            const string Fallback = "  (--with-fallback adds probe-rs: what chipsharp flash --flasher probe-rs runs in place of the " +
                "board's own flasher)";
            Assert.Equal(withEmulators
                    ? new[] { @"  renode       emulate  found    D:\Tools\renode\renode.exe", Fallback }
                    : new[] { Fallback, "  (--with-emulators adds renode: what the repository's simulators and emulators run on)" },
                lines[2..4]);
            Assert.Equal(
                [
                    "Drivers, which chipsharp setup does not install:",
                    "  ST-LINK V2, USB 0483:3748: ST's STSW-LINK009 driver, or WinUSB with Zadig",
                    "Every tool bluepill-usb needs is here.",
                ],
                lines[4..]);
            Assert.DoesNotContain(lines, line => line.Contains("1209", StringComparison.Ordinal)
                || line.Contains("serial", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>What each object of a linker map puts in flash (.text, .rodata, .data's starting values) and in RAM (.data, .bss).</summary>
    private static Dictionary<string, (long Flash, long Ram)> MapSizes(string map)
    {
        var sizes = new Dictionary<string, (long Flash, long Ram)>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in InputSection().Matches(map.ReplaceLineEndings("\n")))
        {
            var file = Path.GetFileName(match.Groups["file"].Value);
            var section = match.Groups["section"].Value;
            var size = long.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var (flash, ram) = sizes.GetValueOrDefault(file);
            if (section.StartsWith(".text", StringComparison.Ordinal) || section.StartsWith(".rodata", StringComparison.Ordinal))
            {
                flash += size;
            }
            else if (section.StartsWith(".data", StringComparison.Ordinal))
            {
                flash += size;
                ram += size;
            }
            else if (section.StartsWith(".bss", StringComparison.Ordinal))
            {
                ram += size;
            }

            sizes[file] = (flash, ram);
        }

        return sizes;
    }

    // ld.lld's map: an input section's line, "VMA LMA Size Align <file>:(<section>)"
    [GeneratedRegex(@"^\s*[0-9a-f]+\s+[0-9a-f]+\s+(?<size>[0-9a-f]+)\s+\d+\s+(?<file>\S+?\.o):\((?<section>[^)]+)\)\s*$", RegexOptions.Multiline)]
    private static partial Regex InputSection();

    /// <summary>A locator that finds the tools given, at the paths given, and nothing else: no PC's tool is looked at.</summary>
    private sealed class FoundTools(Dictionary<string, string> found) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) => found.TryGetValue(entry.Id, out var path)
            ? path
            : throw new ChipSharpException($"{entry.Id} was not found.");
    }
}

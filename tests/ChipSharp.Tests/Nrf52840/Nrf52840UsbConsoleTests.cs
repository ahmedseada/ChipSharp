using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Nrf52840;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Setup;
using ChipSharp.Tests.Stm32f411;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// The nRF52840's console on its own USB port (the board "nrf52840-supermini-usb", "consolePort": "usb"; not yet tried
/// on a real board): the setting and the files it builds in (none on the SuperMini's UARTE0, every one after its own),
/// the USB device it is (the Pro Micro's descriptors, the board's name, pid.codes' test ids), the facts nrf52840_usb.c
/// has (the SVD's addresses and interrupts, Nordic's anomalies' words, the bootloader's GPREGRET), a build that links
/// every function of the contract with it, what the USB console takes of the chip, and setup's tools for the board.
/// The CDC function's own rules and registers are <see cref="PicoUsbConsoleTests"/>'s.
/// </summary>
public sealed partial class Nrf52840UsbConsoleTests(ITestOutputHelper output) : IDisposable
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
        Nrf52840Runtime.UsbConsoleHeaderFileName, UsbCdcConsole.DescriptorsFileName, UsbCdcConsole.CdcFileName,
        ArmV7MRuntime.UsbFileName, ArmV7MRuntime.UsbConsoleFileName, Nrf52840Runtime.UsbFileName,
    ];

    private static string Source(string file) =>
        File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Nrf52840", file));

    [Fact]
    public void The_console_is_UARTE0_unless_the_board_says_usb_and_only_then_are_the_USB_files_built_in()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", """{ "inherits": "nrf52840-supermini", "consolePort": "usb" }"""),
            ("odd", """{ "inherits": "nrf52840-supermini", "consolePort": "uart1" }""")));
        var runtime = new Nrf52840Runtime();
        var supermini = Targets.Load("nrf52840-supermini");

        Assert.Equal("uart0", supermini.Setting(UsbCdcConsole.ConsolePortSetting));
        Assert.False(Nrf52840Runtime.ConsoleOnUsb(supermini));
        var files = runtime.Startup(supermini).Files.Select(f => f.FileName).ToList();
        Assert.All(UsbFiles, file => Assert.DoesNotContain(file, files));

        foreach (var board in new[] { Targets.Load("nrf52840-supermini-usb"), targets.Load("own") })
        {
            Assert.True(Nrf52840Runtime.ConsoleOnUsb(board));
            var withUsb = runtime.Startup(board).Files.Select(f => f.FileName).ToList();
            Assert.Equal(UsbFiles, withUsb[^6..]);
            Assert.Equal(files, withUsb[..^6]);
            Assert.Equal(("uf2-copy", "NICENANO", "nRF52840 SuperMini"),
                (board.Flasher, board.Setting("uf2Drive"), board.Setting("boardName")));
        }

        var usb = Targets.Load("nrf52840-supermini-usb");
        Assert.Equal(["nrf52840-supermini-usb", "nrf52840-supermini", "nrf52840", "armv7m"], usb.InheritanceChain);
        Assert.Equal(("0x1209", "0x0001", "ChipSharp nRF52840 SuperMini"),
            (usb.Setting("usb.vid"), usb.Setting("usb.pid"), usb.Setting("usb.product")));
        Assert.Equal("ChipSharp nRF52840", targets.Load("own").Setting("usb.product"));
        // D+ and D- are the chip's own pins: the board's pins, buses and image are the SuperMini's, every one; its
        // capabilities too, and the USB classes beside the console (wave 3's "usbClasses": true)
        foreach (var setting in new[] { "pinFunctions", "pins", "i2c", "spi", "memory", "link" })
        {
            Assert.True(JsonNode.DeepEquals(supermini.Settings[setting], usb.Settings[setting]), setting);
        }

        Assert.Equal(supermini.Capabilities.Append(KeyValuePair.Create("usbClasses", "true")).OrderBy(c => c.Key, StringComparer.Ordinal),
            usb.Capabilities.OrderBy(c => c.Key, StringComparer.Ordinal));
        Assert.False(supermini.HasCapability("usbClasses"));

        Assert.Equal((supermini.Image, supermini.Setting("uf2FamilyId")), (usb.Image, usb.Setting("uf2FamilyId")));
        Assert.Equal("Target 'odd': 'consolePort' is \"uart1\"; the nRF52840's console is on \"uart0\" (UARTE0, P0.06 TX " +
            "and P0.08 RX, at 115200 baud) or \"usb\" (the chip's own USB port, a CDC serial port).",
            Assert.Throws<ChipSharpException>(() => runtime.Startup(targets.Load("odd"))).Message);
    }

    /// <summary>
    /// The device is the Pro Micro's (Arduino's CDC function, the runtimes' shared descriptors), byte for byte, with the
    /// board's product name, and pid.codes' Test PID.
    /// </summary>
    [Fact]
    public void The_USB_device_is_the_Pro_Micros_CDC_function_with_the_boards_name_and_pid_codes_test_ids()
    {
        var proMicro = Atmega32u4Runtime.UsbDescriptors(Targets.Load("promicro"));
        var target = Targets.Load("nrf52840-supermini-usb");
        var usb = UsbCdcConsole.Descriptors(target);

        Assert.Equal((0x1209, 0x0001), (usb.VendorId, usb.ProductId));
        Assert.Equal(proMicro.Device, usb.Device);
        Assert.Equal(proMicro.Configuration, usb.Configuration);
        Assert.Equal(proMicro.Languages, usb.Languages);
        Assert.Equal(proMicro.Manufacturer, usb.Manufacturer);
        Assert.Equal("ChipSharp nRF52840 SuperMini", Encoding.Unicode.GetString(usb.Product.AsSpan(2)));

        var file = new Nrf52840Runtime().Startup(target).Files.Single(f => f.FileName == UsbCdcConsole.DescriptorsFileName);
        Assert.Equal(UsbCdcConsole.DescriptorsFile(target).Content, file.Content);
        Assert.Contains("// USB 1209:0001: pid.codes' Test PID, for testing only", file.Content, StringComparison.Ordinal);
        Assert.Contains("const unsigned char chipsharp_usb_configuration[75] = {", file.Content, StringComparison.Ordinal);
    }

    /// <summary>
    /// What nrf52840_usb.c takes from elsewhere than the generated headers: the endpoints' stride and the interrupts (the
    /// SVD's), the words of Nordic's anomalies 171, 187 and 199 (nrfx v4.7.1's nrfx_usbd.c, not in the SVD), the reset
    /// (ARMv7-M ARM B3.2.6) and the bootloader's GPREGRET (Adafruit's nRF52 bootloader 0.6.0, src/main.c); and the
    /// registers it names are the generated header's, which <c>ChipHeaderTests</c> holds to the SVD.
    /// </summary>
    [Fact]
    public void The_USB_files_facts_are_the_SVDs_nrfxs_ARMs_and_the_bootloaders()
    {
        var c = Source(Nrf52840Runtime.UsbFileName);
        var defines = PicoUsbConsoleTests.Defines(c);
        var svd = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "nrf52840.svd"));

        Assert.Equal(0x40027000UL, svd.Peripheral("USBD")!.Base);
        Assert.Equal(0x40000000UL, svd.Peripheral("POWER")!.Base);
        Assert.Equal(svd.Register("USBD_EPIN1_PTR")!.Address - svd.Register("USBD_EPIN0_PTR")!.Address, defines["EP_STRIDE"]);
        Assert.Equal(svd.Register("USBD_EPOUT2_PTR")!.Address - svd.Register("USBD_EPOUT0_PTR")!.Address, 2 * defines["EP_STRIDE"]);
        Assert.Equal(svd.Register("USBD_EPIN3_MAXCNT")!.Address, svd.Register("USBD_EPIN0_MAXCNT")!.Address + 3 * defines["EP_STRIDE"]);
        Assert.Equal(svd.Register("USBD_TASKS_STARTEPIN3")!.Address, svd.Register("USBD_TASKS_STARTEPIN0")!.Address + 3 * 4);
        Assert.Equal(svd.Register("USBD_EVENTS_ENDEPOUT2")!.Address, svd.Register("USBD_EVENTS_ENDEPOUT0")!.Address + 2 * 4);
        Assert.Equal(svd.Register("USBD_WLENGTHH")!.Address, svd.Register("USBD_BMREQUESTTYPE")!.Address + 7 * 4);
        Assert.Equal((39, 0), (svd.Interrupts.Single(i => i.Name == "USBD").Number,
            svd.Interrupts.Single(i => i.Name == "CLOCK_POWER").Number));
        Assert.Contains("void chipsharp_isr_irq39(void)", c, StringComparison.Ordinal);
        Assert.Contains("void chipsharp_isr_irq0(void)", c, StringComparison.Ordinal);
        Assert.Equal(0x7UL | 0x80UL, Field(svd, "USBD_EPSTALL", "EP") | Field(svd, "USBD_EPSTALL", "IO"));
        Assert.Equal(0x7UL | 0x80UL, Field(svd, "USBD_DTOGGLE", "EP") | Field(svd, "USBD_DTOGGLE", "IO"));

        // nrfx v4.7.1 nrfx_usbd.c (usbd_errata_171_begin, usbd_errata_187_211_begin, usbd_dma_pending_set), as TinyUSB
        // 0.18.0's dcd_nrf5x.c writes them too
        Assert.Equal((0x4006EC00UL, 0x9375UL), (defines["ERRATA_KEY_REGISTER"], defines["ERRATA_KEY"]));
        Assert.Equal((0x4006EC14UL, 0xC0UL), (defines["ERRATA_171_REGISTER"], defines["ERRATA_171_ON"]));
        Assert.Equal((0x4006ED14UL, 0x3UL), (defines["ERRATA_187_REGISTER"], defines["ERRATA_187_ON"]));
        Assert.Equal((0x40027C1CUL, 0x82UL), (defines["ERRATA_199_REGISTER"], defines["ERRATA_199_ON"]));
        // ARMv7-M ARM B3.2.6: AIRCR at 0xE000ED0C, VECTKEY 0x05FA, SYSRESETREQ bit 2; the bootloader's DFU_MAGIC_UF2_RESET
        BlackPillUsbConsoleTests.AssertSystemReset(c);
        Assert.Equal(0x57UL, defines["DFU_MAGIC_UF2_RESET"]);
        Assert.Equal(0xFFUL, Field(svd, "POWER_GPREGRET", "GPREGRET"));
        Assert.Equal((1UL, 2UL), (Field(svd, "POWER_USBREGSTATUS", "VBUSDETECT"), Field(svd, "POWER_USBREGSTATUS", "OUTPUTRDY")));

        // every USBD and POWER name it uses is the generated header's (the SVD's names)
        var header = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Chips", "Generated", "nrf52840_registers.h"));
        var used = RegisterName().Matches(c).Select(m => m.Value).Distinct().ToList();
        Assert.Contains("POWER_USBREGSTATUS_ADDRESS", used);
        Assert.All(used, name => Assert.Contains($"#define {name} ", header, StringComparison.Ordinal));
    }

    /// <summary>
    /// A program that takes the address of every function the board's target has links with the runtime's files alone on
    /// "nrf52840-supermini-usb": the console's functions are the USB console's (nrf52840_usb.c, chipsharp_usb_cdc.c, and
    /// ConsolePort's on its buffers), with USBD's and POWER's interrupts, the program's end that goes on answering the PC
    /// and the HardFault's; Uart's port 0 is UARTE0 still.
    /// </summary>
    [PicoFact]
    public void A_build_with_the_USB_console_defines_every_function_of_the_contract()
    {
        var target = Targets.Load("nrf52840-supermini-usb").WithoutHeap();
        var (names, symbols) = PicoUsbConsoleTests.LinkContract(target, new Nrf52840Runtime(), _scratch);

        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        Assert.Contains("ChipSharp_Runtime_ConsolePortWrite", names);
        foreach (var symbol in new[] { "chipsharp_isr_irq39", "chipsharp_isr_irq0", "chipsharp_isr_hardfault", "nrf52840_usb_start",
                     "nrf52840_usb_before_halt", "chipsharp_usb_write", "chipsharp_usb_read", "chipsharp_usb_setup",
                     "chipsharp_usb_class_device", "chipsharp_usb_port_write", "nrf_uarte_finish", "ChipSharp_Runtime_UartOpen" })
        {
            Assert.Contains(symbol, symbols.Keys);
        }
    }

    /// <summary>
    /// examples/nrf52840-usb-serial built for the board, and what of it is the USB console (the CDC function, USBD's driver
    /// and the chip's part, the descriptors: their objects' sections in the linker's map), within the budget: 7 KB of
    /// flash (USBD's driver and the chip's part 4 KB of it) and 0.85 KB of RAM.
    /// </summary>
    [PicoFact]
    public void The_USB_console_takes_at_most_7_KB_of_flash_and_0_85_KB_of_RAM()
    {
        var folder = Path.Combine(_scratch, "usb-serial");
        var program = Nrf52840Build.Build(File.ReadAllText(Path.Combine(Repository.Examples, "nrf52840-usb-serial", "Program.cs")),
            "Nrf52840UsbSerial", folder, Targets.Load("nrf52840-supermini-usb"), useCache: false);
        Assert.Contains("chipsharp_usb_read", program.File.Symbols.Keys);

        var (flash, ram) = Sections(File.ReadAllText(Path.Combine(folder, "Nrf52840UsbSerial.map")));
        ulong Flash(string file) => flash.GetValueOrDefault(file);
        ulong Ram(string file) => ram.GetValueOrDefault(file);
        string[] console = [Nrf52840Runtime.UsbFileName, UsbCdcConsole.CdcFileName, UsbCdcConsole.DescriptorsFileName];
        var total = console.Aggregate(0UL, (sum, file) => sum + Flash(file));
        var variables = console.Aggregate(0UL, (sum, file) => sum + Ram(file));
        output.WriteLine($"USB console: flash {total} bytes ({string.Join(", ", console.Select(f => $"{f} {Flash(f)}"))}), " +
            $"RAM {variables} bytes ({string.Join(", ", console.Select(f => $"{f} {Ram(f)}"))})");

        Assert.InRange(Flash(Nrf52840Runtime.UsbFileName), 1024UL, 4096UL);
        Assert.InRange(Flash(UsbCdcConsole.DescriptorsFileName), 100UL, 200UL);
        Assert.InRange(total, 3072UL, 7168UL);
        Assert.InRange(variables, 512UL, 870UL);
        // UARTE0's console is not in it (this program does not open Uart's port 0): of nrf52840_uarte.c only UARTE0's
        // interrupt handler, which the vector table always has, and the program's end's wait for what UARTE0 still sends
        // (nrf_uarte_finish), which finds nothing to wait for
        var uarte = UarteFunction().Matches(File.ReadAllText(Path.Combine(folder, "Nrf52840UsbSerial.map")))
            .Select(m => m.Groups["name"].Value).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["chipsharp_isr_irq2", "nrf_uarte_finish"], uarte);
    }

    /// <summary>
    /// The board's tools are the SuperMini's (inherited: LLVM to build, nothing to flash but a copy onto the drive, Renode
    /// with --with-emulators) and no driver; chipsharp setup -t nrf52840-supermini-usb --check, in-process with a
    /// stand-in locator, says so: LLVM found, Renode only with the emulators, no driver line.
    /// </summary>
    [Fact]
    public void Setup_gives_the_board_the_SuperMinis_tools_and_no_driver()
    {
        var target = Targets.Load("nrf52840-supermini-usb");
        var tools = TargetTools.Read(target);
        var supermini = TargetTools.Read(Targets.Load("nrf52840-supermini"));

        Assert.Equal(["llvm"], tools.Build);
        Assert.Empty(tools.Flash);
        Assert.Equal(["renode"], tools.Emulate);
        Assert.Empty(tools.Drivers);
        Assert.Equal(supermini.Build, tools.Build);
        Assert.Equal(supermini.Flash, tools.Flash);
        Assert.Equal(supermini.Emulate, tools.Emulate);
        Assert.Equal(supermini.Drivers, tools.Drivers);

        using var scratch = new SetupScratch();
        var manifest = scratch.Manifest(
            ("llvm", SetupScratch.Tool("LLVM", "23.1.0", "clang.exe", null, "CHIPSHARP_LLVM")),
            ("renode", SetupScratch.Tool("Renode", "1.17.1", "renode.exe", null, "CHIPSHARP_RENODE")));
        var locator = new Locator(new() { ["llvm"] = @"C:\Program Files\LLVM\bin\clang.exe", ["renode"] = @"D:\Tools\renode\renode.exe" });
        var drivers = new DriverCheck(Directory.CreateDirectory(Path.Combine(scratch.Folder, "inf")).FullName);
        List<string> Check(bool withEmulators)
        {
            var request = new SetupRequest
            {
                What = "nrf52840-supermini-usb", Command = "chipsharp setup -t nrf52840-supermini-usb", Targets = [target],
                Manifest = manifest, ToolsRoot = scratch.Root, WithEmulators = withEmulators, Environment = _ => null,
            };
            var text = new StringWriter();
            Assert.Equal(0, ChipSharpSetup.Check(request, locator, drivers, text));
            return [.. text.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)];
        }

        Assert.Equal(
        [
            $"Tools for nrf52840-supermini-usb (build), the tools folder {scratch.Root}:",
            @"  llvm         build    found    C:\Program Files\LLVM\bin\clang.exe",
            "  (--with-emulators adds renode: what the repository's simulators and emulators run on)",
            "Every tool nrf52840-supermini-usb needs is here.",
        ], Check(withEmulators: false));
        Assert.Equal(
        [
            $"Tools for nrf52840-supermini-usb (build, emulate), the tools folder {scratch.Root}:",
            @"  llvm         build    found    C:\Program Files\LLVM\bin\clang.exe",
            @"  renode       emulate  found    D:\Tools\renode\renode.exe",
            "Every tool nrf52840-supermini-usb needs is here.",
        ], Check(withEmulators: true));
    }

    /// <summary>
    /// The flash and the RAM of each source file's object in ld.lld's map (its input sections: .text, .rodata, .data
    /// in flash, .data and .bss in RAM), by the source's name; the build's objects are &lt;source&gt;.o, as
    /// ClangToolchain names them without the build cache.
    /// </summary>
    private static (Dictionary<string, ulong> Flash, Dictionary<string, ulong> Ram) Sections(string map)
    {
        var flash = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var ram = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (Match match in InputSection().Matches(map))
        {
            var file = Path.GetFileName(match.Groups["object"].Value);
            file = file[..^".o".Length];
            var size = ulong.Parse(match.Groups["size"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var section = match.Groups["section"].Value;
            if (section.StartsWith(".text", StringComparison.Ordinal) || section.StartsWith(".rodata", StringComparison.Ordinal)
                || section.StartsWith(".data", StringComparison.Ordinal))
            {
                flash[file] = flash.GetValueOrDefault(file) + size;
            }

            if (section.StartsWith(".data", StringComparison.Ordinal) || section.StartsWith(".bss", StringComparison.Ordinal))
            {
                ram[file] = ram.GetValueOrDefault(file) + size;
            }
        }

        return (flash, ram);
    }

    private static ulong Field(ChipDescription svd, string register, string field) =>
        PicoUsbConsoleTests.Field(svd, register, field);

    /// <summary>A locator that finds the tools given; any other is missing.</summary>
    private sealed class Locator(Dictionary<string, string> found) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) => found.TryGetValue(entry.Id, out var path)
            ? path
            : throw new ChipSharpException($"{entry.Id} was not found.");
    }

    [GeneratedRegex(@"nrf52840_uarte\.c\.o:\(\.text\.(?<name>[^)\s]+)\)\r?$", RegexOptions.Multiline)]
    private static partial Regex UarteFunction();

    [GeneratedRegex(@"\b(USBD|POWER)_[A-Z0-9_]+\b")]
    private static partial Regex RegisterName();

    [GeneratedRegex(@"^ *[0-9a-f]+ +[0-9a-f]+ +(?<size>[0-9a-f]+) +\d+ +(?<object>\S[^\n]*?\.o):\((?<section>\.[^)\s]+)\)\r?$",
        RegexOptions.Multiline)]
    private static partial Regex InputSection();
}

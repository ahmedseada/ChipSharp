using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Chips;
using ChipSharp.Frontend;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Atmega32u4;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The RP2040's console on its own USB port (the board "pico-usb", "consolePort": "usb"; not yet tried on a real board):
/// the setting and the files it builds in (none of them on a board on UART0, every one before them), the USB device it
/// is (the Pro Micro's descriptors, with the board's name and pid.codes' test ids), the shared files' rules (no include)
/// and their registers (both chips' SVDs), and a build that links every function of the contract with it.
/// </summary>
public sealed partial class PicoUsbConsoleTests : IDisposable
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
            UsbCdcConsole.Rp2ControllerFileName, $"{chip}_usb.c"];

    [Fact]
    public void The_console_is_UART0_unless_the_board_says_usb_and_only_then_are_the_USB_files_built_in()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("own", """{ "inherits": "pico-w", "consolePort": "usb" }"""),
            ("odd", """{ "inherits": "pico", "consolePort": "uart1" }""")));
        var runtime = new Rp2040Runtime();

        foreach (var name in new[] { "pico", "pico-w" })
        {
            var board = Targets.Load(name);
            Assert.Equal("uart0", board.Setting(UsbCdcConsole.ConsolePortSetting));
            Assert.False(Rp2040Runtime.ConsoleOnUsb(board));
            var files = runtime.Startup(board).Files.Select(f => f.FileName).ToList();
            // the chip's own files end with the I2S bus's (wave 3), after the pulse counters'
            Assert.Equal([Rp2040Runtime.PulseCounterFileName, Rp2040Runtime.I2sFileName], files[^2..]);
            Assert.All(UsbFiles("rp2040"), file => Assert.DoesNotContain(file, files));
        }

        foreach (var board in new[] { Targets.Load("pico-usb"), targets.Load("own") })
        {
            Assert.True(Rp2040Runtime.ConsoleOnUsb(board));
            var files = runtime.Startup(board).Files.Select(f => f.FileName).ToList();
            Assert.Equal(UsbFiles("rp2040"), files[^5..]);
            Assert.Equal(files.Count - 5, files.IndexOf(Rp2040Runtime.I2sFileName) + 1);
            Assert.Equal(("uf2-copy", "RPI-RP2"), (board.Flasher, board.Setting("uf2Drive")));
        }

        Assert.Equal(["pico-usb", "pico", "rp2040", "armv6m"], Targets.Load("pico-usb").InheritanceChain);
        Assert.Equal("Target 'odd': 'consolePort' is \"uart1\"; the RP2040's console is on \"uart0\" (UART0, GPIO 0 TX and " +
            "GPIO 1 RX, at 115200 baud) or \"usb\" (the chip's own USB port, a CDC serial port).",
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
        foreach (var (board, product) in new[] { ("pico-usb", "ChipSharp Pico"), ("rp2350-zero-usb", "ChipSharp RP2350-Zero") })
        {
            var target = Targets.Load(board);
            var usb = UsbCdcConsole.Descriptors(target);

            Assert.Equal((0x1209, 0x0001), (usb.VendorId, usb.ProductId));
            Assert.Equal(proMicro.Device, usb.Device);
            Assert.Equal(proMicro.Configuration, usb.Configuration);
            Assert.Equal(75, usb.Configuration.Length);
            Assert.Equal(proMicro.Languages, usb.Languages);
            Assert.Equal(proMicro.Manufacturer, usb.Manufacturer);
            Assert.Equal(product, Encoding.Unicode.GetString(usb.Product.AsSpan(2)));
            Assert.Equal(usb.Product.Length, usb.Product[0]);

            var file = UsbCdcConsole.DescriptorsFile(target);
            Assert.Equal(UsbCdcConsole.DescriptorsFileName, file.FileName);
            Assert.Contains("// USB 1209:0001: pid.codes' Test PID, for testing only", file.Content, StringComparison.Ordinal);
            Assert.Contains("const unsigned char chipsharp_usb_device[18] = {\n    0x12, 0x01, 0x00, 0x02, 0xef, 0x02, 0x01, 0x40, " +
                "0x09, 0x12, 0x01, 0x00, 0x00, 0x01, 0x01, 0x02,\n    0x00, 0x01,\n};", file.Content, StringComparison.Ordinal);
            Assert.Contains("const unsigned char chipsharp_usb_configuration[75] = {", file.Content, StringComparison.Ordinal);
            Assert.Contains($"const unsigned char chipsharp_usb_product[{usb.Product.Length}] = {{", file.Content,
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The shared files include nothing (the rule of every chipsharp_*.c file: what they need of the chip they declare),
    /// so neither chip's headers reach them; the controller's addresses and bits are both chips' (the same USBCTRL, at the
    /// same addresses: RP2040.svd and RP2350.svd), and each chip's file's are its own SVD's.
    /// </summary>
    [Fact]
    public void The_shared_files_include_nothing_and_every_register_they_and_the_chips_files_use_is_the_SVDs()
    {
        string Shared(string file) => File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Shared", file));
        var controller = Shared(UsbCdcConsole.Rp2ControllerFileName);
        var cdc = Shared(UsbCdcConsole.CdcFileName);
        Assert.DoesNotContain("#include", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("#include", cdc, StringComparison.Ordinal);
        Assert.DoesNotContain("#include", UsbCdcConsole.DescriptorsFile(Targets.Load("pico-usb")).Content, StringComparison.Ordinal);

        var rp2040 = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "RP2040.svd"));
        var rp2350 = Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "RP2350.svd"));
        var defines = Defines(controller);
        foreach (var svd in new[] { rp2040, rp2350 })
        {
            Assert.Equal(defines["USBCTRL"], svd.Peripheral("USB")!.Base);
            Assert.Equal(defines["DPRAM"], svd.Peripheral("USB_DPRAM")!.Base);
            foreach (var name in new[] { "ADDR_ENDP", "MAIN_CTRL", "SIE_CTRL", "SIE_STATUS", "BUFF_STATUS", "EP_ABORT",
                         "EP_ABORT_DONE", "EP_STALL_ARM", "USB_MUXING", "USB_PWR", "INTE", "INTS" })
            {
                Assert.True(svd.Register("USB_" + name)?.Address == defines["USB_" + name], $"{svd.Name}: USB_{name}");
            }

            Assert.Equal(svd.Register("USB_DPRAM_SETUP_PACKET_LOW")!.Address, defines["SETUP_PACKET_LOW"]);
            Assert.Equal(svd.Register("USB_DPRAM_EP1_IN_CONTROL")!.Address, defines["DPRAM"] + 0x08);
            Assert.Equal(svd.Register("USB_DPRAM_EP2_OUT_CONTROL")!.Address, defines["DPRAM"] + 0x0c + 8);
            Assert.Equal(svd.Register("USB_DPRAM_EP3_IN_BUFFER_CONTROL")!.Address, defines["DPRAM"] + 0x80 + 8 * 3);
            Assert.Equal(1UL << 0, Field(svd, "USB_MAIN_CTRL", "CONTROLLER_EN"));
            Assert.Equal(1UL << 29, Field(svd, "USB_SIE_CTRL", "EP0_INT_1BUF"));
            Assert.Equal(1UL << 16, Field(svd, "USB_SIE_CTRL", "PULLUP_EN"));
            Assert.Equal(1UL << 19, Field(svd, "USB_SIE_STATUS", "BUS_RESET"));
            Assert.Equal(1UL << 17, Field(svd, "USB_SIE_STATUS", "SETUP_REC"));
            Assert.Equal((1UL << 0) | (1UL << 3), Field(svd, "USB_USB_MUXING", "TO_PHY") | Field(svd, "USB_USB_MUXING", "SOFTCON"));
            Assert.Equal((1UL << 2) | (1UL << 3), Field(svd, "USB_USB_PWR", "VBUS_DETECT")
                | Field(svd, "USB_USB_PWR", "VBUS_DETECT_OVERRIDE_EN"));
            Assert.Equal((1UL << 4) | (1UL << 12) | (1UL << 16), Field(svd, "USB_INTE", "BUFF_STATUS")
                | Field(svd, "USB_INTE", "BUS_RESET") | Field(svd, "USB_INTE", "SETUP_REQ"));
            Assert.Equal((1UL << 15) | (1UL << 13) | (1UL << 11) | (1UL << 10), Field(svd, "USB_DPRAM_EP0_IN_BUFFER_CONTROL", "FULL_0")
                | Field(svd, "USB_DPRAM_EP0_IN_BUFFER_CONTROL", "PID_0") | Field(svd, "USB_DPRAM_EP0_IN_BUFFER_CONTROL", "STALL")
                | Field(svd, "USB_DPRAM_EP0_IN_BUFFER_CONTROL", "AVAILABLE_0"));
        }

        // the RP2350's PHY isolation, which the start-up's write of MAIN_CTRL clears: the RP2350's alone
        Assert.Equal(1UL << 2, Field(rp2350, "USB_MAIN_CTRL", "PHY_ISO"));
        Assert.Equal(4UL, rp2350.Register("USB_MAIN_CTRL")!.Reset);
        Assert.DoesNotContain(rp2040.Register("USB_MAIN_CTRL")!.Fields, f => f.Name == "PHY_ISO");

        // each chip's file: its clocks, resets, interrupt and time, by its SVD's names
        var pico = Defines(File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Rp2040", Rp2040Runtime.UsbFileName)));
        foreach (var (define, register) in new[] { ("CLK_USB_CTRL", "CLOCKS_CLK_USB_CTRL"), ("CLK_USB_DIV", "CLOCKS_CLK_USB_DIV"),
                     ("PLL_USB_CS", "PLL_USB_CS"), ("PLL_USB_PWR", "PLL_USB_PWR"), ("PLL_USB_FBDIV_INT", "PLL_USB_FBDIV_INT"),
                     ("PLL_USB_PRIM", "PLL_USB_PRIM"), ("RESETS_RESET", "RESETS_RESET"), ("RESETS_RESET_DONE", "RESETS_RESET_DONE"),
                     ("TIMER_TIMERAWL", "TIMER_TIMERAWL"), ("SYSINFO_CHIP_ID", "SYSINFO_CHIP_ID") })
        {
            Assert.True(rp2040.Register(register)?.Address == pico[define], $"RP2040: {define}");
        }

        Assert.Equal(pico["RESET_USBCTRL"], Field(rp2040, "RESETS_RESET", "USBCTRL"));
        Assert.Equal(pico["RESET_PLL_USB"], Field(rp2040, "RESETS_RESET", "PLL_USB"));
        Assert.Equal((int)pico["USBCTRL_IRQ"], rp2040.Interrupts.Single(i => i.Name == "USBCTRL_IRQ").Number);

        var zero = Defines(File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Rp2350", Rp2350Runtime.UsbFileName)));
        Assert.Equal(rp2350.Register("CLOCKS_CLK_USB_CTRL")!.Address, zero["CLOCKS_CLK_USB_CTRL"]);
        Assert.Equal(rp2350.Register("CLOCKS_CLK_USB_DIV")!.Address, zero["CLOCKS_CLK_USB_DIV"]);
        Assert.Equal(zero["RESET_USBCTRL"], Field(rp2350, "RESETS_RESET", "USBCTRL"));
        Assert.Equal((int)zero["RP2350_IRQ_USBCTRL_IRQ"], rp2350.Interrupts.Single(i => i.Name == "USBCTRL_IRQ").Number);
        Assert.Equal(0UL, rp2350.Register("CLOCKS_CLK_USB_CTRL")!.Fields.Single(f => f.Name == "AUXSRC").Values
            .Single(v => v.Name == "clksrc_pll_usb").Value);
    }

    /// <summary>
    /// A program that takes the address of every function the board's target has links with the runtime's files alone
    /// on "pico-usb": the console's functions are the USB console's (rp2040_usb.c), UART0's console is left out of it.
    /// </summary>
    [PicoFact]
    public void A_build_with_the_USB_console_defines_every_function_of_the_contract()
    {
        var target = Targets.Load("pico-usb").WithoutHeap();
        var (names, symbols) = LinkContract(target, new Rp2040Runtime(), _scratch);

        Assert.All(names, name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
        Assert.Contains("ChipSharp_Runtime_ConsoleRead", names);
        // (the program has every USB class beside the console, so the device it is the composite one,
        // chipsharp_usb_class_descriptors.c's, and the console's own descriptors are left out)
        foreach (var symbol in new[] { "chipsharp_isr_irq5", "chipsharp_isr_hardfault", "chipsharp_usb_write", "chipsharp_usb_read",
                     "chipsharp_rp2_usb_interrupt", "chipsharp_usb_setup", "chipsharp_usb_class_device", "rp2040_usb_start" })
        {
            Assert.Contains(symbol, symbols.Keys);
        }

        // UART0's console, there under another name for a firmware with the live loader, is not linked in
        Assert.DoesNotContain("rp2040_uart0_console_write", symbols.Keys);
        Assert.DoesNotContain("rp2040_uart0_console_read", symbols.Keys);
    }

    /// <summary>
    /// Builds a program that takes the address of every function of <paramref name="target"/>'s contract (and the
    /// clear functions of its events) with <paramref name="runtime"/>'s files: the functions, and the ELF's symbols.
    /// </summary>
    internal static (List<string> Names, IReadOnlyDictionary<string, uint> Symbols) LinkContract(TargetDescription target,
        IArchRuntime runtime, string folder)
    {
        // a chip whose endpoints hold the five USB classes at once links once; the STM32F411 a class group at a time, each
        // link with the contract's functions but those of the other groups' classes
        var names = new List<string>();
        var symbols = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var classes in ChipSharp.Tests.Contract.ContractParts.UsbClassGroups(target))
        {
            var (linked, defined) = LinkContract(target, runtime, Path.Combine(folder, classes.ToString().Replace(", ", "-",
                StringComparison.Ordinal)), classes);
            names.AddRange(linked.Where(name => !names.Contains(name)));
            foreach (var (name, address) in defined)
            {
                symbols.TryAdd(name, address);
            }
        }

        return (names, symbols);
    }

    /// <summary>
    /// <see cref="LinkContract(TargetDescription, IArchRuntime, string)"/> with the USB classes <paramref name="classes"/>
    /// (on a target that has them): the functions of the other classes are left out.
    /// </summary>
    internal static (List<string> Names, IReadOnlyDictionary<string, uint> Symbols) LinkContract(TargetDescription target,
        IArchRuntime runtime, string folder, UsbClassSet classes)
    {
        // (and not a part the runtime refuses on this board, as chipsharp check does: CAN on bluepill-usb)
        var refused = ChipSharp.Tests.Contract.ContractParts.Refused(runtime, target);
        var names = HardwareContract.For(target).Where(f => !refused.Contains(f.Guard ?? "")).Select(f => f.Name)
            .Where(name => !ChipSharp.Tests.Contract.ContractParts.OtherUsbClass(name, classes))
            .Concat(Interrupts.ForTarget(target).Values.Select(i => i.Clear).OfType<string>()).ToList();
        var program = new StringBuilder()
            .Append("#include \"").Append(HardwareContract.HeaderFileName).Append("\"\n\n")
            .Append(string.Concat(Interrupts.ForTarget(target).Values.Where(i => i.Clear is not null).Select(i => $"void {i.Clear}(void);\n")))
            .Append("typedef void (*function)(void);\n\nstatic volatile function const used[] =\n{\n")
            .Append(string.Concat(names.Select(name => $"    (function){name},\n")))
            .Append("};\n\nchipsharp_i32 chipsharp_entry(void)\n{\n    chipsharp_i32 count = 0;\n")
            .Append("    for (unsigned int i = 0; i < sizeof used / sizeof used[0]; i++)\n    {\n")
            .Append("        count += used[i] != 0;\n    }\n\n    return count;\n}\n")
            .ToString();
        var code = new GeneratedCode(
        [
            .. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files, .. runtime.Atomics(target).Files,
            .. ConsolePortRuntime.Files, // a program that calls ConsolePort has the runtime's sign of it
            .. UartControlRuntime.Files, // one that calls Uart.Close or DetectBaud has their part
            // one that uses Storage has the storage area's files (the contract's Storage functions are in them)
            .. runtime is IStorageRuntime storage && HardwareContract.Has(target, "storage") ? storage.Storage(target).Files : [],
            // and one that uses the serial line control, the USB classes, device mode, the SD bus or CAN, their files
            .. ChipSharp.Tests.Contract.ContractParts.Files(runtime, target, classes == UsbClassSet.None ? null : classes),
            new GeneratedFile("contract.c", program),
        ]);
        var elf = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = "Contract", UseCache = false })
            .Build(code, target).Path;
        return (names, ElfFile.Read(elf).Symbols);
    }

    /// <summary>The bits of a field of a register of <paramref name="svd"/>.</summary>
    internal static ulong Field(ChipDescription svd, string register, string field) =>
        svd.Register(register)!.Fields.Single(f => f.Name == field).Mask;

    /// <summary>
    /// The C file's #defines of numbers: "0x50110000u", "(1u &lt;&lt; 24)", "5u", "(USBCTRL + 0x40u)" (a define before it plus an
    /// offset), by name.
    /// </summary>
    internal static Dictionary<string, ulong> Defines(string c)
    {
        var values = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (Match match in Define().Matches(c.ReplaceLineEndings("\n")))
        {
            var name = match.Groups["name"].Value;
            var text = match.Groups["value"].Value.Trim();
            if (Number().Match(text) is { Success: true } number)
            {
                values[name] = Parse(number.Groups[1].Value);
            }
            else if (Shift().Match(text) is { Success: true } shift)
            {
                values[name] = 1UL << int.Parse(shift.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            else if (Offset().Match(text) is { Success: true } offset && values.TryGetValue(offset.Groups[1].Value, out var start))
            {
                values[name] = start + Parse(offset.Groups[2].Value);
            }
        }

        return values;
    }

    private static ulong Parse(string text) => text.StartsWith("0x", StringComparison.Ordinal)
        ? ulong.Parse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : ulong.Parse(text, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^#define (?<name>[A-Z][A-Z0-9_]*) (?<value>[^/\n]+?)\s*(//.*)?$", RegexOptions.Multiline)]
    private static partial Regex Define();

    [GeneratedRegex(@"^(0x[0-9a-f]+|\d+)u$")]
    private static partial Regex Number();

    [GeneratedRegex(@"^\(1u << (\d+)\)$")]
    private static partial Regex Shift();

    [GeneratedRegex(@"^\(([A-Z][A-Z0-9_]*) \+ (0x[0-9a-f]+|\d+)u\)$")]
    private static partial Regex Offset();
}

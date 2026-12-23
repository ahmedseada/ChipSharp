using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Setup;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;
using ChipSharp.Tests.Setup;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// The generic RP2040 board of Raspberry Pi's reference design, rp2040-w25q128, and its twin with the console on the USB
/// port, rp2040-w25q128-usb (merge 0078350; not yet tried on a real board): the board files (the RP2040's chain, 16 MB of
/// flash at 0x10000000, the chip's 264 KB of RAM, the UF2 drive RPI-RP2 and the RP2040's family, the Pico's boot2, no
/// LED, GPIO 0-29 for every pin and pin event), the check (GPIO 30 and 31 refused word for word, GPIO 23, 24, 25 and 29
/// a program's, the USB classes sent to the -usb board and taken there), the builds (pico-blink's .uf2 the Pico's, the
/// report out of 16384 KB, boot2 the Pico's with a valid CRC), Storage to the end of the 16 MB, the blink and the USB
/// console in rp2040js, the USB prompt example (rp2040-w25q128-usb-serial) as its README builds and runs it, and setup's
/// tools. Never on a real board.
/// </summary>
public sealed class Rp2040W25q128Tests : IDisposable
{
    private const string Board = "rp2040-w25q128";
    private const string UsbBoard = "rp2040-w25q128-usb";
    private const uint FlashStart = 0x1000_0000;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_board_is_the_RP2040_with_16_MB_of_flash_the_Picos_boot2_no_LED_and_every_GPIO_a_programs()
    {
        var board = Shipped.Load(Board);
        var pico = Shipped.Load("pico");

        Assert.Equal([Board, "rp2040", "armv6m"], board.InheritanceChain);
        Assert.True(board.IsComplete);
        Assert.Equal(("llvm", "clang", "rp2040", "uf2", "uf2-copy"),
            (board.Backend, board.Toolchain, board.Runtime, board.Image, board.Flasher));
        Assert.Equal(new MemoryRegion(FlashStart, 16 * 1024 * 1024), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x2000_0000, 264 * 1024), board.Memory["ram"]);
        Assert.Equal(pico.Memory["ram"], board.Memory["ram"]);
        Assert.Equal("RPI-RP2", board.Setting("uf2Drive"));
        Assert.Equal(0xe48bff56u, uint.Parse(board.Setting("uf2FamilyId")!.Replace("0x", "", StringComparison.Ordinal),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        Assert.Equal(pico.Setting("uf2FamilyId"), board.Setting("uf2FamilyId"));
        Assert.Equal("boot2_w25q080.bin", board.Setting("boot.stage2"));
        Assert.Equal(pico.Setting("boot.stage2"), board.Setting("boot.stage2"));
        Assert.Equal(Rp2040Runtime.Boot2Bytes(pico), Rp2040Runtime.Boot2Bytes(board));
        // no LED, no pins of the board's own; the console on UART0; the USB classes on the -usb board
        Assert.Null(board.Setting("pins.LED"));
        Assert.Equal("25", pico.Setting("pins.LED"));
        Assert.Equal("uart0", board.Setting("consolePort"));
        Assert.Equal(UsbBoard, board.Setting("usb.board"));
        Assert.False(board.HasCapability(UsbClassRuntime.Capability));
        Assert.Equal(Enumerable.Range(0, 30), board.Settings["pinFunctions"]!["pin"]!.AsArray().Select(pin => (int)pin!));
        Assert.Equal(Enumerable.Range(0, 30), board.Settings["pinFunctions"]!["pinEvent"]!.AsArray().Select(pin => (int)pin!));
    }

    [Fact]
    public void The_usb_board_is_the_same_board_with_its_console_on_the_USB_port_and_the_USB_classes()
    {
        var usb = Shipped.Load(UsbBoard);
        var board = Shipped.Load(Board);

        Assert.Equal([UsbBoard, Board, "rp2040", "armv6m"], usb.InheritanceChain);
        Assert.Equal("usb", usb.Setting("consolePort"));
        Assert.True(usb.HasCapability(UsbClassRuntime.Capability));
        Assert.Equal(board.Memory["flash"], usb.Memory["flash"]);
        Assert.Equal(board.Memory["ram"], usb.Memory["ram"]);
        Assert.Equal((board.Image, board.Flasher, board.Setting("uf2Drive"), board.Setting("uf2FamilyId"), board.Setting("boot.stage2")),
            (usb.Image, usb.Flasher, usb.Setting("uf2Drive"), usb.Setting("uf2FamilyId"), usb.Setting("boot.stage2")));
        Assert.Equal(board.Settings["pinFunctions"]!.ToJsonString(), usb.Settings["pinFunctions"]!.ToJsonString());
        Assert.Null(usb.Setting("pins.LED"));
    }

    [Fact]
    public void Check_refuses_GPIO_30_and_31_saying_which_GPIOs_a_program_has_and_takes_23_24_25_and_29()
    {
        var board = Shipped.Load(Board);

        var refused = PinUseCheckTests.Check(board, """
            Pin.Output(30);
            Pin.Watch(31);

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(2);
            """);

        Assert.Equal(
            [
                "GPIO 30 cannot be a pin a program uses on the target 'rp2040-w25q128'. A pin a program uses can be GPIO 0 to 29.",
                "GPIO 31 cannot be watched (the pin event) on the target 'rp2040-w25q128'. Watched (the pin event) can be GPIO 0 to 29.",
            ],
            PinUseCheckTests.Messages(refused));

        // the Pico's SMPS mode, VBUS sense, LED and VSYS sense pins are free GPIOs here, GPIO 29's analog input the pin's
        var accepted = PinUseCheckTests.Check(board, """
            Pin.Output(23);
            Pin.Output(24);
            Pin.Output(25);
            Pin.Input(29, Pull.Up);
            System.Console.WriteLine(Adc.Read(29));
            Pin.Watch(29);

            [Interrupt(Event.Pin)]
            static void Changed() => Pin.Toggle(25);
            """);
        Assert.True(accepted.IsSupported, accepted.Summary);
        Assert.True(PinUseCheckTests.Check(Shipped.Load(UsbBoard), "Pin.Output(29);").IsSupported);
    }

    private const string Keyboard = """
        using ChipSharp.Hardware;

        if (UsbKeyboard.IsConnected)
        {
            UsbKeyboard.Tap(UsbKey.A);
        }
        """;

    [Fact]
    public void A_USB_class_on_the_board_is_sent_to_the_usb_board_which_takes_it()
    {
        var refused = ChipSharp.Frontend.Analysis.WholeProgramPass.Check(InterruptCheckTests.Load(Keyboard), Shipped.Load(Board));

        Assert.False(refused.IsSupported);
        var line = Assert.Single(refused.Groups).Line;
        Assert.StartsWith("ChipSharp.Hardware.UsbKeyboard needs a USB port whose device classes ChipSharp runs, and the target " +
            "'rp2040-w25q128' leaves its chip's USB port off (its console is on a UART): 2 places in the top-level statements", line);
        Assert.EndsWith("Build the program for 'rp2040-w25q128-usb', the chip's board with its console on the USB port.", line);
        Assert.Equal(UsbBoard, UsbClassRuntime.BoardWithThem(Shipped.Load(Board)));

        var taken = ChipSharp.Frontend.Analysis.WholeProgramPass.Check(InterruptCheckTests.Load(Keyboard), Shipped.Load(UsbBoard));
        Assert.True(taken.IsSupported, taken.Summary);
    }

    [PicoFact]
    public async Task A_USB_class_builds_for_the_usb_board_and_chipsharp_check_sends_it_there_from_the_board()
    {
        var dll = Compile(Keyboard, "Keys");

        var (refused, _, error) = await ChipSharpCli.RunAsync("check", dll, "-t", Board);
        var (built, printed, buildError) = await ChipSharpCli.RunAsync("build", dll, "-t", UsbBoard, "-o",
            Path.Combine(_scratch, "keys"), "--no-cache");

        Assert.NotEqual(0, refused);
        Assert.Contains("Build the program for 'rp2040-w25q128-usb', the chip's board with its console on the USB port.", error,
            StringComparison.Ordinal);
        Assert.True(built == 0, buildError);
        Assert.True(File.Exists(Path.Combine(_scratch, "keys", "Keys.uf2")), printed);
    }

    /// <summary>
    /// pico-blink built for the board, as its README builds it for the Pico: the Pico's .uf2 to the byte (only the flash's
    /// end differs between the two, which a program without Storage never reads), the report out of 16384 KB, boot2 the
    /// Pico's with the CRC the boot ROM checks, and every block of the RP2040's family.
    /// </summary>
    [PicoFact]
    public async Task Pico_blink_builds_to_the_Picos_uf2_with_the_Picos_boot2_and_reports_16384_KB()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project("pico-blink"), Path.Combine(_scratch, "pico-blink"));

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", Board, "-o", Path.Combine(_scratch, Board),
            "--no-cache");
        var (picoExit, _, picoError) = await ChipSharpCli.RunAsync("build", dll, "-t", "pico", "-o", Path.Combine(_scratch, "pico"),
            "--no-cache");

        Assert.True(exitCode == 0, error);
        Assert.True(picoExit == 0, picoError);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([Path.Combine(_scratch, Board, "PicoBlink.uf2"),
            "flash 1.2 KB of 16384 KB (0.0%), RAM 8 bytes of 264 KB (stack 8 KB reserved)"], lines);
        var uf2 = File.ReadAllBytes(lines[0]);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_scratch, "pico", "PicoBlink.uf2")), uf2);

        var blocks = Uf2Blocks(uf2);
        Assert.All(blocks, block => Assert.Equal(0xe48bff56u, block.Family));
        var first = Assert.Single(blocks, block => block.Address == FlashStart);
        var boot2 = first.Payload[..Boot2Image.Size];
        Assert.Equal(Rp2040Runtime.Boot2Bytes(Shipped.Load("pico")), boot2);
        Assert.True(Boot2Image.HasValidChecksum(boot2));
    }

    /// <summary>
    /// Storage reaches the end of the 16 MB: the area of this program (under 8 KB of flash) is 16 MB less two sectors,
    /// and its last sector, at 0x10fff000, erases, writes and reads back in rp2040js (the stand-in ROM's flash functions).
    /// </summary>
    [SimulatorFact]
    public async Task Storage_has_the_16_MB_less_the_program_and_its_last_sector_erases_writes_and_reads_back()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine($"size {Storage.Size} erase {Storage.EraseSize}");
            var last = Storage.Size - Storage.EraseSize;
            Span<byte> data = stackalloc byte[32];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 7 + 1);
            }

            Console.WriteLine($"erase {Storage.Erase(last, Storage.EraseSize)}");
            Console.WriteLine($"write {Storage.Write(last, data)}");
            Span<byte> back = stackalloc byte[32];
            var same = Storage.Read(last, back);
            for (var i = 0; i < back.Length; i++)
            {
                same &= back[i] == data[i];
            }

            Console.WriteLine($"read {same}");
            """;
        var uf2 = await ChipBuilds.CliBuildAsync(Source, "LastSector", Board, _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 1000);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("size 16769024 erase 4096\r\nerase True\r\nwrite True\r\nread True\r\n", Encoding.ASCII.GetString(run.Uart0));
        Assert.Contains("flash: erased 4096 bytes at 0x10fff000", run.Output, StringComparison.Ordinal);
        Assert.Contains("flash: programmed 256 bytes at 0x10fff000", run.Output, StringComparison.Ordinal);
    }

    [SimulatorFact]
    public async Task The_blink_toggles_GPIO25_every_500_ms_in_the_simulator()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project("rp2040-w25q128-blink"),
            Path.Combine(_scratch, "blink"));
        var uf2 = await ChipBuilds.CliBuildDllAsync(dll, "Rp2040W25q128Blink", Board, _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 1200);

        Assert.True(run.ExitCode == 0, run.ToString());
        var toggles = run.Pins.Where(change => change.Pin == 25 && change.State is "high" or "low").ToList();
        Assert.Equal(["low", "high", "low", "high"], toggles.Select(change => change.State));
        // at about 0.021, 0.021, 500.022 and 1000.021 ms: the start-up, then the delays of 500 ms
        Assert.All(toggles.Zip([0.021, 0.021, 500.022, 1000.021]), pair => Assert.InRange(pair.First.Milliseconds,
            pair.Second - 0.005, pair.Second + 0.005));
        Assert.Empty(run.Uart0);
    }

    [SimulatorFact]
    public async Task The_usb_board_enumerates_as_ChipSharp_RP2040_then_blinks()
    {
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project("rp2040-w25q128-blink"),
            Path.Combine(_scratch, "blink"));
        var uf2 = await ChipBuilds.CliBuildDllAsync(dll, "Rp2040W25q128Blink", UsbBoard, _scratch);

        var run = await Rp2040Simulator.RunAsync(uf2, 1200);

        Assert.True(run.ExitCode == 0, run.ToString());
        var usb = run.Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 16 && line[16..].StartsWith(
            "USB ", StringComparison.Ordinal)).Select(line => line[16..]).ToList();
        Assert.Equal(
            [
                "USB attached, full speed",
                "USB bus reset",
                "USB SET_ADDRESS 5",
                "USB device 1209:0001, USB 2.00, class ef/02/01, endpoint 0 of 64 bytes",
                "USB configuration: 2 interfaces, CDC ACM (interface 0, data 1, with an interface association), notification " +
                    "IN 0x81, bulk IN 0x83 and OUT 0x02 of 64 bytes, 500 mA",
                "USB strings: manufacturer \"ChipSharp\", product \"ChipSharp RP2040\"",
                "USB SET_CONFIGURATION 1",
                "USB port opened: 115200 baud, DTR on",
            ],
            usb);
        var toggles = run.Pins.Where(change => change.Pin == 25 && change.State is "high" or "low").ToList();
        Assert.Equal(["low", "high", "low", "high"], toggles.Select(change => change.State));
        Assert.InRange(toggles[2].Milliseconds, 500, 500.1);
        Assert.InRange(toggles[3].Milliseconds, 1000, 1000.1);
    }

    /// <summary>
    /// rp2040-w25q128-usb-serial (wave 7), built for the -usb board as its README says, to the size it gives; its README
    /// on the 1200-baud touch and BOOTSEL; and its simulator command, chipsim's before rp2040js's: the board enumerates as
    /// ChipSharp RP2040, the port opens, and Enter, on and status typed over USB get the list, LED on (GPIO 25 high) and
    /// the count.
    /// </summary>
    [SimulatorFact]
    public async Task The_usb_serial_prompt_builds_as_its_README_says_and_answers_over_the_USB_port()
    {
        const string Example = "rp2040-w25q128-usb-serial";
        var readme = File.ReadAllText(Path.Combine(Repository.Examples, Example, "README.md")).ReplaceLineEndings("\n");
        var dll = await ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(Example), Path.Combine(_scratch, "usb-serial"));
        Assert.Contains(@"chipsharp build bin\Release\net10.0\Rp2040W25q128UsbSerial.dll -t rp2040-w25q128-usb" + "\n", readme,
            StringComparison.Ordinal);
        Assert.Contains(@"chipsharp flash bin\Release\net10.0\Rp2040W25q128UsbSerial.dll -t rp2040-w25q128-usb" + "\n", readme,
            StringComparison.Ordinal);
        Assert.Contains("1200 baud", readme, StringComparison.Ordinal);
        Assert.Contains("BOOTSEL", readme, StringComparison.Ordinal);
        Assert.Contains("**Not yet tried on a real board**", readme, StringComparison.Ordinal);

        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", dll, "-t", UsbBoard, "-o", Path.Combine(_scratch, UsbBoard));

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Rp2040W25q128UsbSerial.uf2", Path.GetFileName(lines[0]));
        Assert.True(readme.Contains($"`{lines[1]}`", StringComparison.Ordinal), $"the README does not give the size the build printed: `{lines[1]}`");

        const string Options = @"--ms 700 --usb-send ""\r@300ms"" --usb-send ""on\r@400ms"" --usb-send ""status\r@500ms""";
        var chipsim = readme.Split('\n').ToList().IndexOf(
            @"chipsim rp2040 chipsharp-output\rp2040-w25q128-usb\Rp2040W25q128UsbSerial.uf2 " + Options);
        var node = readme.Split('\n').ToList().IndexOf(
            @"node ..\..\tools\rp2040-sim\run.mjs chipsharp-output\rp2040-w25q128-usb\Rp2040W25q128UsbSerial.uf2 " + Options);
        Assert.True(chipsim >= 0 && node > chipsim, "the README runs it in chipsim, then in rp2040js, with the same options");

        var run = await Rp2040Simulator.RunAsync(lines[0], 700, "--usb-send", @"\r@300ms", "--usb-send", @"on\r@400ms",
            "--usb-send", @"status\r@500ms");

        Assert.True(run.ExitCode == 0, run.ToString());
        var usb = run.Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 16 && line[16..].StartsWith(
            "USB", StringComparison.Ordinal)).Select(line => line[16..]).ToList();
        Assert.Contains("USB strings: manufacturer \"ChipSharp\", product \"ChipSharp RP2040\"", usb);
        Assert.Contains("USB port opened: 115200 baud, DTR on", usb);
        // what the console wrote: the list after the first Enter (the prompt before it was dropped: the port was not open)
        Assert.Equal(
            [
                "USB: ", "USB: ChipSharp on an RP2040 board, over USB. Commands: on, off, status", "USB: > on", "USB: LED on",
                "USB: > status", "USB: LED on, 2 commands", "USB: >  (no line ending)",
            ],
            usb.Where(line => line.StartsWith("USB: ", StringComparison.Ordinal)));
        var text = Regex.Replace(readme, @"\s+", " ");
        Assert.Contains("`USB strings: manufacturer \"ChipSharp\", product \"ChipSharp RP2040\"`", text, StringComparison.Ordinal);
        Assert.Contains("`> status`, `LED on, 2 commands`", text, StringComparison.Ordinal);
        var led = run.Pins.Where(change => change.Pin == 25 && change.State is "high" or "low").ToList();
        Assert.Equal(["low", "high"], led.Select(change => change.State));
        Assert.InRange(led[1].Milliseconds, 400, 400.1);
    }

    [Theory]
    [InlineData(Board)]
    [InlineData(UsbBoard)]
    public void Setup_builds_with_LLVM_flashes_with_nothing_and_runs_in_chipsim(string name)
    {
        var tools = TargetTools.Read(Shipped.Load(name));

        Assert.Equal(["llvm"], tools.Build);
        Assert.Empty(tools.Flash);
        Assert.Empty(tools.Emulate);                  // chipsim rp2040, built with ChipSharp
        Assert.Empty(tools.Drivers);
    }

    [Fact]
    public void Setup_check_finds_LLVM_and_says_every_tool_the_board_needs_is_here()
    {
        using var setup = new SetupScratch();
        var clang = SetupScratch.Installed(setup.Root, "llvm", "23.1.6", Path.Combine("bin", "clang.exe"));
        var manifest = setup.Manifest(
            ("llvm", SetupScratch.Tool("LLVM", "23.1.6", Path.Combine("bin", "clang.exe"), null, "CHIPSHARP_LLVM")));
        var request = new SetupRequest
        {
            What = Board, Command = $"chipsharp setup -t {Board}", Targets = [Shipped.Load(Board)], Manifest = manifest,
            ToolsRoot = setup.Root, Environment = _ => null,
        };
        var output = new StringWriter();

        var exitCode = ChipSharpSetup.Check(request, new InstalledLocator(setup.Root),
            new DriverCheck(Path.Combine(setup.Folder, "no-inf")), output);

        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.True(exitCode == 0, output.ToString());
        Assert.Equal($"Tools for {Board} (build), the tools folder {setup.Root}:", lines[0]);
        Assert.Contains(lines, line => line.StartsWith("  llvm ", StringComparison.Ordinal) && line.Contains(clang, StringComparison.Ordinal));
        Assert.Equal("Every tool rp2040-w25q128 needs is here.", lines[^1]);
    }

    /// <summary>Finds a tool as chipsharp setup installed it in <paramref name="root"/>, and nowhere else.</summary>
    private sealed class InstalledLocator(string root) : IToolLocator
    {
        public string Find(ToolEntry entry, TargetDescription? target) =>
            InstalledTools.FindIn(root, entry.Id) is { } installed
                ? installed.Program
                : throw new ChipSharpException($"{entry.Id} was not found.");
    }

    private string Compile(string source, string name)
    {
        Directory.CreateDirectory(_scratch);
        var dll = Path.Combine(_scratch, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        return dll;
    }

    /// <summary>A UF2 file's blocks: each one's target address, family (the field after the block count) and payload.</summary>
    internal static List<(uint Address, uint Family, byte[] Payload)> Uf2Blocks(byte[] file)
    {
        var blocks = new List<(uint, uint, byte[])>();
        for (var offset = 0; offset < file.Length; offset += 512)
        {
            var block = file.AsSpan(offset, 512);
            Assert.Equal(0x0A324655u, BinaryPrimitives.ReadUInt32LittleEndian(block));          // "UF2\n"
            Assert.Equal(0x9E5D5157u, BinaryPrimitives.ReadUInt32LittleEndian(block[4..]));
            Assert.Equal(0x2000u, BinaryPrimitives.ReadUInt32LittleEndian(block[8..]) & 0x2000u);  // the family is there
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(block[16..]);
            blocks.Add((BinaryPrimitives.ReadUInt32LittleEndian(block[12..]), BinaryPrimitives.ReadUInt32LittleEndian(block[28..]),
                block.Slice(32, size).ToArray()));
        }

        return blocks;
    }
}

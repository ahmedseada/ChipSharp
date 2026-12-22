using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Flasher.Shared;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "easypdkprog", for the PFS154 (pfs154-bare) in the Easy PDK programmer: the command line it runs, where it
/// finds easypdkprog (CHIPSHARP_EASYPDKPROG, the PATH, the folders its zip is unpacked to) and what it says when there
/// is none, which serial port it takes (the programmer's USB ids, from the registry's, else the port that answers the
/// version request, each port's answer given by a stand-in: no port is opened), the calibrations it shows, and a flash
/// with a stand-in for easypdkprog (<see cref="FakeTool"/>), which works and which fails.
/// </summary>
public sealed class EasyPdkProgFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly EasyPdkProgSettings Pfs154 = new("PFS154");

    /// <summary>The programmer's port, as Windows lists it: ST's virtual COM port ids, the friendly name Windows gives.</summary>
    private static readonly SerialPortInfo Programmer = new("COM7", "USB Serial Device", 0x0483, 0x5740);

    private static readonly SerialPortInfo Uno = new("COM5", "Arduino Uno", 0x2341, 0x0043);

    private static readonly SerialPortInfo Bluetooth = new("COM3", "Standard Serial over Bluetooth link");

    /// <summary>Ports an Easy PDK-compatible programmer may be on: an ESP32 board's CP2102 and a Nano clone's CH340 ...</summary>
    private static readonly SerialPortInfo Esp32 = new("COM9", "Silicon Labs CP210x USB to UART Bridge", 0x10c4, 0xea60);

    private static readonly SerialPortInfo Ch340 = new("COM10", "USB-SERIAL CH340", 0x1a86, 0x7523);

    /// <summary>... ChipSharp's own USB console (rp2350-zero-usb), pico-sdk's, an ESP32-C3's USB Serial/JTAG.</summary>
    private static readonly SerialPortInfo Rp2350 = new("COM11", "ChipSharp RP2350-Zero", 0x1209, 0x0001);

    private static readonly SerialPortInfo PicoSdk = new("COM12", "USB Serial Device", 0x2e8a, 0x000a);

    private static readonly SerialPortInfo Esp32c3 = new("COM13", "USB Serial Device", 0x303a, 0x1001);

    /// <summary>What the Easy PDK programmer's firmware answers 'I' with (fpdkusb.c: HW 1.2, SW 1.3, protocol 1.3).</summary>
    private const string Version = "FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3\n";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_PFS154_is_written_by_easypdkprog_with_its_IC_name_and_the_programmers_port()
    {
        var board = Shipped.Load("pfs154-bare");

        Assert.Equal("easypdk-client", board.Flasher);   // easypdkprog: --flasher easypdkprog (W6c)
        Assert.Equal("hex", board.Image);
        Assert.Equal(Pfs154, EasyPdkProgSettings.Read(board));
        Assert.Equal(["-n", "PFS154", "-p", "COM7", "write", @"C:\Blink\Blink.hex"],
            EasyPdkProgFlasher.Arguments(Pfs154, "COM7", @"C:\Blink\Blink.hex"));
        // without a port easypdkprog searches the serial ports itself
        Assert.Equal(["-n", "PFS154", "write", @"C:\Blink\Blink.hex"],
            EasyPdkProgFlasher.Arguments(Pfs154, null, @"C:\Blink\Blink.hex"));
        // easypdkprog opens the port by its name, and Windows opens COM10 and up only as \\.\COM10
        Assert.Equal(["-n", "PFS154", "-p", @"\\.\COM12", "write", @"C:\Blink\Blink.hex"],
            EasyPdkProgFlasher.Arguments(Pfs154, "COM12", @"C:\Blink\Blink.hex"));
        Assert.Equal("COM9", EasyPdkProgFlasher.PortArgument("COM9"));
        Assert.Equal(@"\\.\COM10", EasyPdkProgFlasher.PortArgument(" COM10 "));
        Assert.Equal("/dev/ttyACM0", EasyPdkProgFlasher.PortArgument("/dev/ttyACM0"));
        Assert.Equal(@"-n PFS154 -p COM7 write ""C:\My programs\Blink.hex""",
            ProgrammerTool.CommandLine(EasyPdkProgFlasher.Arguments(Pfs154, "COM7", @"C:\My programs\Blink.hex")));

        Assert.IsType<EasyPdkProgFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("easypdkprog"));
    }

    [Fact]
    public void A_board_file_names_the_IC_as_easypdkprog_does()
    {
        // a board of its own (not "pfs173-bare": the PFS173's board ships, and target names are unique)
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("other-ic", """{ "inherits": "pfs154-bare", "easypdkprog": { "ic": "PFS173" } }"""),
            ("no-ic", """{ "inherits": "pfs154-bare", "easypdkprog": { "ic": null } }""")));

        Assert.Equal(new EasyPdkProgSettings("PFS173"), EasyPdkProgSettings.Read(targets.Load("other-ic")));
        Assert.Equal(
            "Target 'no-ic' is flashed with easypdkprog but does not say which IC it is, as easypdkprog names it " +
            "(\"easypdkprog\": { \"ic\": \"PFS154\" }).",
            Assert.Throws<ChipSharpException>(() => EasyPdkProgSettings.Read(targets.Load("no-ic"))).Message);
    }

    /// <summary>The Padauk chips easypdkprog 1.3 has under another name: the PFS122, which it programs as the PFS172.</summary>
    private static readonly Dictionary<string, string> OtherIcNames = new(StringComparer.Ordinal) { ["pfs122"] = "PFS172" };

    /// <summary>The Padauk chips easypdkprog 1.3 cannot write: the PMS150G (scrambled words, a write at VDD 6.5 V).</summary>
    private static readonly HashSet<string> NotEasyPdkProgs = new(StringComparer.Ordinal) { "pms150g" };

    /// <summary>
    /// Every shipped Padauk board is flashed by ChipSharp's own client of the Easy PDK protocol ("easypdk-client", W6c).
    /// Each whose chip easypdkprog 1.3 has still names it as easypdkprog does (the chip's name in capitals: PFS154,
    /// PMS150C, PFS173, ...; <see cref="OtherIcNames"/>), one-time programmable for a PMS chip (its program memory's
    /// "otp"), for <c>--flasher easypdkprog</c>, which its "tools.fallback" lists; the PMS150G, which easypdkprog cannot
    /// write, has neither.
    /// </summary>
    [Theory]
    [MemberData(nameof(Padauk.PadaukBoards.Boards), MemberType = typeof(Padauk.PadaukBoards))]
    public void Every_Padauk_board_names_its_chip_as_easypdkprog_does_one_time_programmable_for_a_PMS_chip(string board)
    {
        var target = Shipped.Load(board);
        var chip = Padauk.PadaukBoards.Chip(board);
        var tools = ChipSharp.Setup.TargetTools.Read(target);

        Assert.Equal("easypdk-client", target.Setting("flasher"));
        Assert.Empty(tools.Flash);
        if (NotEasyPdkProgs.Contains(chip))
        {
            Assert.Null(target.Settings["easypdkprog"]);
            Assert.Empty(tools.Fallback);
            return;
        }

        Assert.Equal(new EasyPdkProgSettings(OtherIcNames.GetValueOrDefault(chip, chip.ToUpperInvariant()),
            chip.StartsWith("pms", StringComparison.Ordinal)), EasyPdkProgSettings.Read(target));
        Assert.Equal(["easypdkprog"], tools.Fallback);
    }

    [Fact]
    public void Easypdkprog_is_found_by_CHIPSHARP_EASYPDKPROG_then_on_the_PATH_then_where_its_zip_is_unpacked()
    {
        var onPath = File(Path.Combine(_scratch, "path", "easypdkprog.exe"));
        var own = File(Path.Combine(_scratch, "own", "easypdkprog.exe"));
        var local = Path.Combine(_scratch, "local");
        var programFiles = Path.Combine(_scratch, "program files");
        // the zip unpacked into its own folder: easypdkprog in EASYPDKPROG, as the zip has it
        var unpacked = File(Path.Combine(local, "Programs", "easypdkprog", "EASYPDKPROG", "easypdkprog.exe"));
        var installed = File(Path.Combine(programFiles, "easypdkprog", "easypdkprog.exe"));
        string Find(params (string Name, string Value)[] variables) =>
            new EasyPdkProgFlasher(name => variables.FirstOrDefault(v => v.Name == name).Value, () => [], NeverAsked).FindEasyPdkProg();

        // the variable must hold it: a file, or the folder it is in
        Assert.Equal(own, Find(("CHIPSHARP_EASYPDKPROG", own), ("PATH", Path.GetDirectoryName(onPath)!)));
        Assert.Equal(own, Find(("CHIPSHARP_EASYPDKPROG", $"\"{Path.GetDirectoryName(own)}\"")));
        var missing = Path.Combine(_scratch, "nowhere", "easypdkprog.exe");
        Assert.StartsWith(
            $"easypdkprog was not found at '{missing}' (set by the environment variable CHIPSHARP_EASYPDKPROG). ",
            Assert.Throws<ChipSharpException>(() => Find(("CHIPSHARP_EASYPDKPROG", missing), ("PATH", Path.GetDirectoryName(onPath)!))).Message);

        // the PATH before the folders; of the folders %LOCALAPPDATA%\Programs before Program Files
        Assert.Equal(onPath, Find(("PATH", Path.GetDirectoryName(onPath)!), ("LOCALAPPDATA", local)));
        Assert.Equal(unpacked, Find(("PATH", Path.Combine(_scratch, "empty")), ("LOCALAPPDATA", local), ("ProgramFiles", programFiles)));
        Assert.Equal(installed, Find(("ProgramFiles", programFiles)));
    }

    [Fact]
    public async Task Without_easypdkprog_the_error_says_where_it_looked_and_how_to_get_it()
    {
        var local = Path.Combine(_scratch, "local");
        var programFiles = Path.Combine(_scratch, "program files");
        var flasher = new EasyPdkProgFlasher(name => name switch
        {
            "LOCALAPPDATA" => local,
            "ProgramFiles" => programFiles,
            "PATH" => Path.Combine(_scratch, "empty"),
            _ => null,
        }, () => throw new InvalidOperationException("The ports are not listed before easypdkprog is found."), NeverAsked);

        var error = Assert.Throws<ChipSharpException>(flasher.FindEasyPdkProg);

        Assert.StartsWith(
            $"easypdkprog was not found (looked on the PATH and in '{EasyPdkProgFlasher.ToolsFolder}', " +
            $"'{Path.Combine(local, "Programs", "easypdkprog")}', '{Path.Combine(programFiles, "easypdkprog")}', " +
            $"'{Path.Combine(local, "ChipSharp", "tools", "easypdkprog-*")}' (chipsharp setup's)). " +
            "easypdkprog writes a program into a Padauk chip in the socket of the Easy PDK programmer",
            error.Message);
        Assert.Contains("https://github.com/free-pdk/easy-pdk-programmer-software/releases", error.Message);
        Assert.EndsWith("set CHIPSHARP_EASYPDKPROG to its easypdkprog.exe, or put its folder on the PATH.", error.Message);
        Assert.Equal(error.Message, (await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(Hex(), Shipped.Load("pfs154-bare"), new FlashOptions(), null, CancellationToken.None))).Message);
    }

    [Fact]
    public void The_port_is_the_one_with_the_programmers_USB_ids_otherwise_the_error_lists_them()
    {
        SerialPortInfo blackPill = new("COM9", "USB Serial Device", 0x0483, 0x5740);

        // ST's ids win: no port is asked, not even one that could be a programmer
        Assert.Equal("COM7", ProgrammerPorts.Choose([Bluetooth, Uno, Esp32, Programmer], NeverAsked));
        Assert.True(Programmer.IsUsb(ProgrammerPorts.VendorId, ProgrammerPorts.ProductId));
        Assert.False(Uno.IsUsb(ProgrammerPorts.VendorId, ProgrammerPorts.ProductId));
        // where no port's ids are known (macOS names them only), easypdkprog asks each port itself
        Assert.Null(ProgrammerPorts.Choose([new SerialPortInfo("/dev/cu.usbmodem1234567855AA1")], NeverAsked));

        Assert.Equal(
            "2 serial ports have the Easy PDK programmer's USB ids (0483:5740, ST's virtual COM port's, which other STM32 " +
            "boards have too): COM7 (USB Serial Device), COM9 (USB Serial Device). Say which is the programmer's with " +
            "--port, e.g. --port COM7.",
            Assert.Throws<ChipSharpException>(() => ProgrammerPorts.Choose([Programmer, blackPill, Esp32], NeverAsked)).Message);

        // no port could be a programmer (the Uno's and a Bluetooth link are never asked): the error says how one is found
        Assert.Equal(
            "None of the serial ports is an Easy PDK programmer: COM3 (Standard Serial over Bluetooth link), COM5 (Arduino " +
            "Uno). Free-PDK's Easy PDK programmer is found by its USB ids (ST's, 0483:5740); any Easy PDK-compatible " +
            "programmer works too, found by asking the USB serial ports (an ESP32's, a USB-to-UART bridge's, a Raspberry " +
            "Pi board's, a ChipSharp board's own) for its version. Plug it in by USB, or give its port with --port, e.g. " +
            "--port COM5.",
            Assert.Throws<ChipSharpException>(() => ProgrammerPorts.Choose([Bluetooth, Uno], NeverAsked)).Message);
        Assert.StartsWith("No serial port was found: plug the Easy PDK programmer in by USB, or give its port with --port",
            Assert.Throws<ChipSharpException>(() => ProgrammerPorts.Choose([], NeverAsked)).Message);
    }

    [Fact]
    public void Without_STs_ids_the_programmer_is_the_port_that_answers_the_version_request()
    {
        var asked = new List<(string Port, SerialQuestion Question)>();
        var stages = new List<FlashProgress>();

        Assert.Equal("COM9", ProgrammerPorts.Choose([Bluetooth, Uno, Esp32],
            Answers(asked, (Esp32.Name, Frame('A', Version))), new Stages(stages)));

        // only the port that could be one is asked: 'I' with no payload, at 115200 baud, DTR and RTS off, for 500 ms
        var (port, question) = Assert.Single(asked);
        Assert.Equal("COM9", port);
        Assert.Equal([(byte)'I', 0], question.Bytes);
        Assert.Equal(115200, question.Baud);
        Assert.Equal(TimeSpan.FromMilliseconds(500), question.Timeout);
        Assert.False(question.LinesOn);
        Assert.Equal(
            [
                new FlashProgress("COM9 (Silicon Labs CP210x USB to UART Bridge): the Easy PDK programmer: no port has " +
                    "ST's USB ids (0483:5740), and this one answered the version request with \"FREE-PDK EASY PROG - " +
                    "HW:1.2 SW:1.3 PROTO:1.3\"", 0),
            ],
            stages);

        // a USB console that sends only while the port is open (ChipSharp's, pico-sdk's) is asked with DTR and RTS on; an
        // ESP32's own USB Serial/JTAG with them off; every port that could be one is asked, and the one that answers taken
        asked.Clear();
        Assert.Equal("COM13", ProgrammerPorts.Choose([Rp2350, PicoSdk, Esp32c3],
            Answers(asked, (Rp2350.Name, new SerialReply([])), (PicoSdk.Name, new SerialReply([])),
                (Esp32c3.Name, Frame('A', Version)))));
        Assert.Equal([("COM11", true), ("COM12", true), ("COM13", false)],
            asked.Select(entry => (entry.Port, entry.Question.LinesOn)));

        // never at 1200 baud, which resets a board with a USB console into its boot loader (refused before any port opens)
        Assert.Throws<ArgumentException>(() => SerialQuery.Ask("COM11", question with { Baud = 1200 }));
    }

    [Fact]
    public void A_port_that_answers_otherwise_or_not_at_all_is_not_the_programmer_and_the_error_says_what_each_did()
    {
        SerialPortInfo ch9102 = new("COM14", "USB-Enhanced-SERIAL CH9102", 0x1a86, 0x55d4);
        SerialPortInfo ftdi = new("COM15", "USB Serial Port", 0x0403, 0x6001);
        var asked = new List<(string Port, SerialQuestion Question)>();

        var error = Assert.Throws<ChipSharpException>(() => ProgrammerPorts.Choose([Bluetooth, Esp32, Ch340, Rp2350, ch9102, ftdi],
            Answers(asked,
                (Esp32.Name, Frame('A', "Hello from the ESP32\r\n")),
                (Ch340.Name, Frame('E', "")),
                (Rp2350.Name, new SerialReply([0x3f, 0x0d, 0x0a])),
                (ch9102.Name, new SerialReply([])),
                (ftdi.Name, new SerialReply([], "busy: another program has it open, such as a serial monitor or chipsharp run"))))).Message;

        Assert.Equal(
            "None of the serial ports is an Easy PDK programmer: COM3 (Standard Serial over Bluetooth link), COM9 (Silicon " +
            "Labs CP210x USB to UART Bridge), COM10 (USB-SERIAL CH340), COM11 (ChipSharp RP2350-Zero), COM14 " +
            "(USB-Enhanced-SERIAL CH9102), COM15 (USB Serial Port). Asked for its version: COM9 answered \"Hello from the " +
            "ESP32\", not the Easy PDK programmer's version; COM10 answered with an error frame ('E'); COM11 answered bytes " +
            "that are no Easy PDK frame (3f 0d 0a); COM14 did not answer within 500 ms; COM15 did not open (busy: another " +
            "program has it open, such as a serial monitor or chipsharp run). Free-PDK's Easy PDK programmer is found by " +
            "its USB ids (ST's, 0483:5740); any Easy PDK-compatible programmer works too, found by asking the USB serial " +
            "ports (an ESP32's, a USB-to-UART bridge's, a Raspberry Pi board's, a ChipSharp board's own) for its version. " +
            "Plug it in by USB, or give its port with --port, e.g. --port COM15.",
            error);
        Assert.Equal(["COM9", "COM10", "COM11", "COM14", "COM15"], asked.Select(entry => entry.Port));
    }

    [Fact]
    public void Two_ports_that_answer_the_version_request_are_an_error_that_asks_for_the_port()
    {
        Assert.Equal(
            "2 serial ports answered the Easy PDK programmer's version request: COM9 (Silicon Labs CP210x USB to UART " +
            "Bridge) (\"FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3\"), COM11 (ChipSharp RP2350-Zero) (\"FREE-PDK EASY " +
            "PROG - HW:1.0 SW:0.1 PROTO:1.3\"). Say which is the programmer's with --port, e.g. --port COM9.",
            Assert.Throws<ChipSharpException>(() => ProgrammerPorts.Choose([Esp32, Ch340, Rp2350], Answers([],
                (Esp32.Name, Frame('A', Version)), (Ch340.Name, new SerialReply([])),
                (Rp2350.Name, Frame('A', "FREE-PDK EASY PROG - HW:1.0 SW:0.1 PROTO:1.3\n"))))).Message);
    }

    [Fact]
    public void The_version_is_read_as_easypdkprog_reads_it()
    {
        static ProgrammerAnswer Read(SerialReply reply) => ProgrammerPorts.Read(reply.Bytes);

        Assert.Equal(new ProgrammerAnswer("FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3", "answered as an Easy PDK programmer"),
            Read(Frame('A', Version)));
        // sscanf's: the format's newline and spaces match any white space or none, what follows the numbers is not read;
        // any protocol (easypdkprog itself says when it is not its own)
        Assert.Equal("FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3", Read(Frame('A', "FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3")).Version);
        Assert.Equal("FREE-PDK EASY PROG - HW:2.0 SW:2.1 PROTO:1.4 ESP32",
            Read(Frame('A', "FREE-PDK EASY PROG - HW:2.0 SW:2.1 PROTO:1.4 ESP32\0junk")).Version);
        Assert.Null(Read(Frame('A', "FREE-PDK EASY PROG - HW:1.x SW:1.3 PROTO:1.3\n")).Version);
        Assert.Null(Read(Frame('A', " FREE-PDK EASY PROG - HW:1.2 SW:1.3 PROTO:1.3\n")).Version);

        Assert.Equal("sent the running chip's data ('D') instead of its version", Read(Frame('D', "abc")).Said);
        Assert.Equal("answered part of a frame within 500 ms (41 2d 00 46 52 45 45 2d ...)",
            Read(new SerialReply([.. Frame('A', Version).Bytes.Take(12)])).Said);
        Assert.Equal("answered part of a frame within 500 ms (41)", Read(new SerialReply([(byte)'A'])).Said);
        Assert.Equal("answered a version of 129 bytes, more than the 128 easypdkprog reads",
            Read(Frame('A', new string('x', 129))).Said);

        // the answer is whole when its frame is, or when it cannot be one (no wait for the time to run out)
        Assert.False(ProgrammerPorts.IsWhole([]));
        Assert.False(ProgrammerPorts.IsWhole([(byte)'A', 5]));
        Assert.False(ProgrammerPorts.IsWhole([(byte)'A', 5, 0, 1, 2, 3, 4]));
        Assert.True(ProgrammerPorts.IsWhole([(byte)'A', 5, 0, 1, 2, 3, 4, 5]));
        Assert.True(ProgrammerPorts.IsWhole([(byte)'E', 0, 0]));
        Assert.True(ProgrammerPorts.IsWhole([(byte)'?']));
        Assert.True(ProgrammerPorts.IsWhole([(byte)'A', 0x81, 0]));
    }

    [Fact]
    public void Windows_names_the_programmers_port_and_ids_as_the_registry_has_them()
    {
        // Enum\USB\VID_0483&PID_5740\<serial>, FriendlyName "USB Serial Device (COM7)" (Windows' own usbser driver)
        Assert.Equal((0x0483, 0x5740), SerialPorts.UsbIds("VID_0483&PID_5740"));
        Assert.Equal("USB Serial Device", SerialPorts.Description("USB Serial Device (COM7)"));
        Assert.Equal("STMicroelectronics Virtual COM Port", SerialPorts.Description("STMicroelectronics Virtual COM Port (COM11)"));
    }

    [Fact]
    public void The_IHRC_calibration_marker_is_the_ten_words_easypdkprog_looks_for()
    {
        // easypdkprog's search for the PDK14 (fpdkiccalib.c): AND A,'R' 0x2c52, AND A,'C' 0x2c43, then AND A,* for the
        // type, the frequency's 4 bytes, the millivolts' 2 and the register; the pfs154-bare's 2 MHz at 5.0 V
        Assert.Equal(
            [0x2c52, 0x2c43, 0x2c01, 0x2c80, 0x2c84, 0x2c1e, 0x2c00, 0x2c88, 0x2c13, 0x2c0b],
            EasyPdkProgFlasher.IhrcCalibrationMarker(2_000_000, 5000).Select(word => (int)word));
        Assert.Equal(2_000_000, Shipped.Load("pfs154-bare").Settings["clockHz"]!.GetValue<int>());
        Assert.Equal([0x2c00, 0x2c12, 0x2c7a, 0x2c00, 0x2ce4, 0x2c0c],
            EasyPdkProgFlasher.IhrcCalibrationMarker(8_000_000, 3300).Skip(3).Take(6).Select(word => (int)word));
    }

    [Fact]
    public void The_calibrations_easypdkprog_ran_are_shown_from_what_it_printed()
    {
        Assert.Equal(
            [
                "IHRC calibrated: 1998750 Hz for 2000000 Hz at 5.00 V (IHRCR 0x84)",
                "ILRC calibrated: 61250 Hz for 60000 Hz at 3.30 V (ILRCR 0x3b)",
                "bandgap calibrated (BGTR 0x9c)",
            ],
            EasyPdkProgFlasher.Calibrations(string.Join('\n',
                "Erasing IC... done.",
                "Writing IC (174 words)... done.",
                "Calibrating IC",
                "* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration result: 1998750Hz (0x84)  done.",
                "* ILRC SYSCLK=60000Hz @ 3.30V ... calibration result: 61250Hz (0x3B)  done.",
                "* BandGap ... calibration result: (0x9C)  done.")));
        Assert.Empty(EasyPdkProgFlasher.Calibrations("Erasing IC... done.\nWriting IC (174 words)... done."));
    }

    [Fact]
    public async Task A_flash_runs_easypdkprog_on_the_programmers_port_and_shows_the_calibration()
    {
        var easypdkprog = new FakeTool(Path.Combine(_scratch, "easypdkprog"), "easypdkprog", 0,
            "Erasing IC... done.", "Writing IC (174 words)... done.", "Calibrating IC",
            "* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration result: 2001250Hz (0x84)  done.");
        var flasher = new EasyPdkProgFlasher(name => name == "CHIPSHARP_EASYPDKPROG" ? easypdkprog.Path : null,
            () => [Bluetooth, Programmer], NeverAsked);
        var hex = Hex();
        var stages = new List<FlashProgress>();

        await flasher.FlashAsync(hex, Shipped.Load("pfs154-bare"), new FlashOptions(), new Stages(stages), CancellationToken.None);

        var commandLine = ProgrammerTool.CommandLine(EasyPdkProgFlasher.Arguments(Pfs154, "COM7", hex));
        Assert.Equal(commandLine, easypdkprog.CommandLine);
        Assert.Equal(
            [
                new FlashProgress($"COM7: easypdkprog {commandLine}", 0),
                new FlashProgress("COM7: IHRC calibrated: 2001250 Hz for 2000000 Hz at 5.00 V (IHRCR 0x84)", 1),
                new FlashProgress("COM7: written and verified; the pfs154-bare runs it out of the programmer's socket " +
                    "(in it: easypdkprog -p COM7 start)", 1),
            ],
            stages);

        // a port given is taken as it is, without listing the ports or asking any
        var given = new EasyPdkProgFlasher(name => name == "CHIPSHARP_EASYPDKPROG" ? easypdkprog.Path : null,
            () => throw new InvalidOperationException("A port was given."), NeverAsked);
        await given.FlashAsync(hex, Shipped.Load("pfs154-bare"), new FlashOptions(" COM12 "), null, CancellationToken.None);
        Assert.Equal($@"-n PFS154 -p \\.\COM12 write {hex}", easypdkprog.CommandLine);

        // no port with ST's ids: the one that answered the version request, and why it was taken
        stages.Clear();
        var compatible = new EasyPdkProgFlasher(name => name == "CHIPSHARP_EASYPDKPROG" ? easypdkprog.Path : null,
            () => [Bluetooth, Esp32], Answers([], (Esp32.Name, Frame('A', Version))));
        await compatible.FlashAsync(hex, Shipped.Load("pfs154-bare"), new FlashOptions(), new Stages(stages), CancellationToken.None);
        Assert.Equal($"-n PFS154 -p COM9 write {hex}", easypdkprog.CommandLine);
        Assert.StartsWith("COM9 (Silicon Labs CP210x USB to UART Bridge): the Easy PDK programmer: no port has ST's USB ids",
            stages[0].Stage);
        Assert.Equal($"COM9: easypdkprog -n PFS154 -p COM9 write {hex}", stages[1].Stage);

        // no port's ids known: easypdkprog searches, and the stages say the programmer
        stages.Clear();
        var searched = new EasyPdkProgFlasher(name => name == "CHIPSHARP_EASYPDKPROG" ? easypdkprog.Path : null,
            () => [new SerialPortInfo("/dev/cu.usbmodem1234567855AA1")], NeverAsked);
        await searched.FlashAsync(hex, Shipped.Load("pfs154-bare"), new FlashOptions(), new Stages(stages), CancellationToken.None);
        Assert.Equal($"-n PFS154 write {hex}", easypdkprog.CommandLine);
        Assert.Equal($"the Easy PDK programmer: easypdkprog -n PFS154 write {hex}", stages[0].Stage);
        Assert.EndsWith("(in it: easypdkprog start)", stages[^1].Stage);
    }

    [Fact]
    public async Task A_failed_flash_says_what_is_likely_wrong_and_what_easypdkprog_said()
    {
        var hex = Hex();
        async Task<string> Failure(string? port, int exitCode, params string[] said)
        {
            var easypdkprog = new FakeTool(Path.Combine(_scratch, Guid.NewGuid().ToString("N")), "easypdkprog", exitCode, said);
            var flasher = new EasyPdkProgFlasher(name => name == "CHIPSHARP_EASYPDKPROG" ? easypdkprog.Path : null,
                () => [new SerialPortInfo("/dev/cu.usbmodem1")], NeverAsked);
            return (await Assert.ThrowsAsync<ChipSharpException>(() =>
                flasher.FlashAsync(hex, Shipped.Load("pfs154-bare"), new FlashOptions(port), null, CancellationToken.None))).Message;
        }

        Assert.Equal(
            "easypdkprog could not write 'Blink.hex' into the PFS154 in the Easy PDK programmer on COM7 (exit code -4). " +
            "The chip in the programmer's socket did not answer as a PFS154 does: check that it is one, seated the right " +
            "way round (pin 1 where the socket shows it); easypdkprog -p COM7 probe says which IC is there.\n" +
            "easypdkprog said:\n" +
            "  Erasing IC... FPDK_ERROR: command ack failed / wrong icid",
            await Failure("COM7", -4, "Erasing IC... FPDK_ERROR: command ack failed / wrong icid"));
        Assert.StartsWith(
            "easypdkprog could not write 'Blink.hex' into the PFS154 in the Easy PDK programmer (exit code -1). No Easy " +
            "PDK programmer answered on any serial port: plug it in by USB",
            await Failure(null, -1, "No programmer found"));
        Assert.Contains("The programmer did not answer on COM7: check that it is the Easy PDK programmer's port",
            await Failure("COM7", -1, "Error -2 connecting to programmer on port: COM7"));
        Assert.Contains("update the firmware with the EASYPDKPROG.dfu",
            await Failure("COM7", -1, "Error -3 (Programmer protocol mismatch - Please update programmer firmware) " +
                "connecting to programmer on port: COM7"));
        Assert.Contains("The calibration of the program's clock did not reach its frequency",
            await Failure("COM7", -18, "* IHRC SYSCLK=2000000Hz @ 5.00V ... calibration result: 2600000Hz (0xFF)  out of range.",
                "ERROR: Calibration failed"));
        Assert.Contains("could not make the chip's programming voltages",
            await Failure("COM7", -4, "FPDK_ERROR: setup high vpp/high vdd failed"));
        Assert.Equal(
            "easypdkprog could not write 'Blink.hex' into the PFS154 in the Easy PDK programmer on COM7 (exit code 1). " +
            "easypdkprog printed nothing.",
            await Failure("COM7", 1));
        // nothing written is no flash, whatever its exit code
        Assert.StartsWith("easypdkprog could not write 'Blink.hex' into the PFS154 in the Easy PDK programmer on COM7 (exit code 0).",
            await Failure("COM7", 0, "Nothing to write"));
    }

    /// <summary>The stand-in for asking a port where none may be asked: ST's ids win, a port was given, or none could be one.</summary>
    private static SerialReply NeverAsked(string port, SerialQuestion question) =>
        throw new InvalidOperationException($"{port} was asked for the programmer's version.");

    /// <summary>The stand-in for asking a port: each port's reply, and every question kept in <paramref name="asked"/>.</summary>
    private static Func<string, SerialQuestion, SerialReply> Answers(List<(string Port, SerialQuestion Question)> asked,
        params (string Port, SerialReply Reply)[] replies) =>
        (port, question) =>
        {
            asked.Add((port, question));
            return replies.Single(reply => reply.Port == port).Reply;
        };

    /// <summary>A frame from the programmer: [type][length low][length high][payload] (fpdkusb.c).</summary>
    private static SerialReply Frame(char type, string payload) =>
        new([(byte)type, (byte)payload.Length, (byte)(payload.Length >> 8), .. payload.Select(c => (byte)c)]);

    /// <summary>An image to flash: its contents do not matter to a stand-in easypdkprog.</summary>
    private string Hex() => File(Path.Combine(_scratch, "program", "Blink.hex"), ":00000001FF\r\n");

    private static string File(string path, string content = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Keeps every stage reported, in order, as it comes.</summary>
    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}

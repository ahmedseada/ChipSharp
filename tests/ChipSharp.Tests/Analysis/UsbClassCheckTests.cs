using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Rp2040;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The USB device classes (U1: UsbKeyboard, UsbMouse, UsbGamepad, UsbMidi, UsbDisk) in the whole-program pass and the
/// build: the six boards whose console is the chip's own USB port ("usbClasses": true) let a program use them, every
/// other refuses them, naming the chip's board that has them where there is one; the STM32F411's endpoints hold one
/// function beside the console; a handler cannot wait for the PC; the interpreter has none; and only a program that uses
/// one gets their files.
/// </summary>
public sealed class UsbClassCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    // (and the generic RP2040 board's twin with the USB console, rp2040-w25q128-usb, since its merge)
    private static readonly string[] UsbBoards =
        ["pico-usb", "rp2350-zero-usb", "bluepill-usb", "blackpill-f411-usb", "weact-h743-usb", "nrf52840-supermini-usb",
            "rp2040-w25q128-usb"];

    private const string Keyboard = """
        using ChipSharp.Hardware;

        if (UsbKeyboard.IsConnected)
        {
            UsbKeyboard.Tap(UsbKey.A);
        }
        """;

    private const string Every = """
        using ChipSharp.Hardware;

        UsbKeyboard.Tap(UsbKey.Enter);
        UsbMouse.Move(3, -2);
        UsbGamepad.Press(1);
        UsbMidi.NoteOn(MidiNote.A0, 100, 1);
        UsbDisk.Open(64, false);
        """;

    private static AnalysisResult Check(string source, string target, string? engine = null) =>
        WholeProgramPass.Check(InterruptCheckTests.Load(source), Targets.Load(target), engine);

    [Fact]
    public void The_boards_with_the_USB_console_have_the_classes_and_no_other_does()
    {
        foreach (var name in Targets.Names)
        {
            var target = Targets.Load(name);
            Assert.Equal(UsbBoards.Contains(name), target.HasCapability(UsbClassRuntime.Capability));
            if (UsbBoards.Contains(name))
            {
                Assert.Equal("usb", target.Setting("consolePort"));
            }
        }
    }

    [Theory]
    [InlineData("pico-usb")]
    [InlineData("rp2350-zero-usb")]
    [InlineData("bluepill-usb")]
    [InlineData("weact-h743-usb")]
    [InlineData("nrf52840-supermini-usb")]
    public void Every_class_together_passes_on_the_boards_with_room_for_them(string target)
    {
        var analysis = Check(Every, target);

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.NotNull(UsbClassRuntime.Layout(Targets.Load(target), UsbClassSet.Hid | UsbClassSet.Midi | UsbClassSet.Disk));
    }

    [Theory]
    [InlineData("pico", "pico-usb")]
    [InlineData("rp2350-zero", "rp2350-zero-usb")]
    [InlineData("bluepill", "bluepill-usb")]
    [InlineData("blackpill-f411", "blackpill-f411-usb")]
    [InlineData("weact-h743", "weact-h743-usb")]
    [InlineData("nrf52840-supermini", "nrf52840-supermini-usb")]
    public void A_board_that_leaves_the_chips_USB_port_off_names_the_one_that_has_it_on(string target, string board)
    {
        var analysis = Check(Keyboard, target);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith($"ChipSharp.Hardware.UsbKeyboard needs a USB port whose device classes ChipSharp runs, and the target " +
            $"'{target}' leaves its chip's USB port off (its console is on a UART): 2 places in the top-level statements", line);
        Assert.EndsWith($"Build the program for '{board}', the chip's board with its console on the USB port.", line);
        Assert.Equal(board, UsbClassRuntime.BoardWithThem(Targets.Load(target)));
    }

    [Theory]
    [InlineData("uno")]
    [InlineData("esp32s3-devkitc")]
    [InlineData("promicro")]
    [InlineData("host")]
    public void A_target_without_a_USB_port_with_classes_names_every_board_that_has_them(string target)
    {
        var analysis = Check(Keyboard, target);

        var line = Assert.Single(analysis.Groups, group => group.Line.Contains("UsbKeyboard needs", StringComparison.Ordinal)).Line;
        Assert.StartsWith($"ChipSharp.Hardware.UsbKeyboard needs a USB port whose device classes ChipSharp runs, and the target " +
            $"'{target}' has none: 2 places in the top-level statements", line);
        Assert.EndsWith("Build the program for a board that has one: pico-usb, rp2040-w25q128-usb, rp2350-zero-usb, bluepill-usb, " +
            "blackpill-f411-usb, weact-h743-usb or nrf52840-supermini-usb.", line);
    }

    [Fact]
    public void The_boards_the_messages_name_are_those_the_target_files_give_the_classes()
    {
        static IEnumerable<string> Named(string line, string from, string to)
        {
            var start = line.IndexOf(from, StringComparison.Ordinal) + from.Length;
            return line[start..line.IndexOf(to, start, StringComparison.Ordinal)].Split([", ", " or ", " and "], StringSplitOptions.None)
                .Order(StringComparer.Ordinal);
        }

        var boards = Targets.Names.Select(Targets.Load).Where(target => target.HasCapability(UsbClassRuntime.Capability)).ToList();
        var none = Assert.Single(Check(Keyboard, "uno").Groups).Line;
        Assert.Equal(boards.Select(board => board.Name).Order(StringComparer.Ordinal), Named(none, "a board that has one: ", "."));

        // and those with room for every class at once, where a chip has too few endpoints
        var few = Assert.Single(Check(Every, "blackpill-f411-usb").Groups, group => group.Line.StartsWith("UsbDisk", StringComparison.Ordinal)).Line;
        Assert.Equal(boards.Where(board => UsbClassRuntime.Layout(board, UsbClassSet.Hid | UsbClassSet.Midi | UsbClassSet.Disk) is not null)
            .Select(board => board.Name).Order(StringComparer.Ordinal), Named(few, "more endpoints (", " have room for all"));
    }

    [Fact]
    public void Each_class_is_named_as_the_program_calls_it()
    {
        var analysis = Check(Every, "pico");

        Assert.Equal(["UsbDisk", "UsbGamepad", "UsbKeyboard", "UsbMidi", "UsbMouse"],
            analysis.Groups.Select(group => group.Line["ChipSharp.Hardware.".Length..group.Line.IndexOf(' ')])
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void On_the_F411_one_function_fits_beside_the_console_and_the_HID_reports_share_it()
    {
        const string Two = """
            using ChipSharp.Hardware;

            UsbKeyboard.Tap(UsbKey.A);
            UsbMouse.Click(UsbMouseButton.Left);
            UsbMidi.NoteOn(MidiNote.A0, 100, 1);
            UsbMidi.NoteOff(MidiNote.A0, 1);
            """;
        const string Hid = """
            using ChipSharp.Hardware;

            UsbKeyboard.Tap(UsbKey.A);
            UsbMouse.Click(UsbMouseButton.Left);
            UsbGamepad.Press(2);
            """;

        var analysis = Check(Two, "blackpill-f411-usb");

        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("UsbMidi does not fit beside UsbKeyboard and UsbMouse on the target 'blackpill-f411-usb': its chip has " +
            "3 USB endpoints beside endpoint 0, the console's serial port takes most of them, and UsbKeyboard and UsbMouse the " +
            "last: 2 places in the top-level statements", line);
        Assert.EndsWith("UsbKeyboard, UsbMouse and UsbGamepad share one endpoint: they fit together on every one of these boards.",
            line);
        Assert.True(Check(Hid, "blackpill-f411-usb").IsSupported);
        Assert.Equal(3, UsbClassRuntime.Endpoints(Targets.Load("blackpill-f411-usb")));
        Assert.Null(UsbClassRuntime.Layout(Targets.Load("blackpill-f411-usb"), UsbClassSet.Keyboard | UsbClassSet.Midi));
        Assert.Equal(new UsbClassLayout(2, 0, 0, 0, 0), UsbClassRuntime.Layout(Targets.Load("blackpill-f411-usb"), UsbClassSet.Hid));
    }

    [Fact]
    public void A_handler_cannot_wait_for_the_PC_but_may_read_the_connection_and_the_lights()
    {
        const string InHandler = """
            using ChipSharp.Hardware;

            class Program
            {
                static volatile bool on;

                static void Main()
                {
                    Pin.Input(2);
                    Pin.WatchFalling(2);
                }

                [Interrupt(Event.Pin)]
                static void Pressed()
                {
                    on = UsbKeyboard.IsConnected && UsbKeyboard.CapsLock;
                    UsbKeyboard.Tap(UsbKey.A);
                }
            }
            """;

        var analysis = Check(InHandler, "pico-usb");

        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("an interrupt handler cannot wait for the PC to take what a USB class sends (every member of " +
            "UsbKeyboard, UsbMouse, UsbGamepad and UsbMidi but IsConnected, the keyboard's lights and UsbMidi.TryRead)", line);
        Assert.EndsWith("The USB port cannot answer the PC while a handler runs: set a static volatile field in the handler, " +
            "and press the keys or play the notes in Main.", line);
    }

    [Fact]
    public void A_build_for_the_interpreter_has_no_USB_class()
    {
        var analysis = Check(Keyboard, "pico-usb", "interpreter");

        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith("ChipSharp.Hardware.UsbKeyboard is the native code's only, and this build of the target 'pico-usb' is " +
            "for the interpreter: 2 places in the top-level statements", line);
        Assert.EndsWith("Build the program to native code (--engine native, the default).", line);
    }

    [Fact]
    public void Only_a_program_that_uses_a_class_gets_their_files_and_only_its_functions()
    {
        var target = Targets.Load("pico-usb");
        var runtime = new Rp2040Runtime();
        var keyboard = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(Keyboard), target));
        var plain = IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load("System.Console.WriteLine(1);"), target));

        Assert.Equal(UsbClassSet.Keyboard, UsbClassRuntime.UsedBy(keyboard));
        Assert.Equal(UsbClassSet.None, UsbClassRuntime.UsedBy(plain));
        Assert.Empty(UsbClassRuntime.Files(runtime, plain, target));
        Assert.Empty(UsbClassRuntime.Files(runtime, keyboard, Targets.Load("pico")));
        Assert.Equal(
            [UsbClassRuntime.HeaderFileName, UsbClassDevice.ClassFileName, UsbClassDevice.HidHeaderFileName,
                UsbClassDevice.HidFileName, UsbClassDevice.DescriptorsFileName],
            UsbClassRuntime.Files(runtime, keyboard, target).Select(file => file.FileName));
        // the drive's and MIDI's files with their classes only
        var all = UsbClassDevice.Sources(target, UsbClassSet.Hid | UsbClassSet.Midi | UsbClassSet.Disk).Files.Select(f => f.FileName);
        Assert.Equal(
            [UsbClassRuntime.HeaderFileName, UsbClassDevice.ClassFileName, UsbClassDevice.HidHeaderFileName,
                UsbClassDevice.HidFileName, UsbClassDevice.MidiHeaderFileName, UsbClassDevice.MidiFileName,
                UsbClassDevice.DiskHeaderFileName, UsbClassDevice.DiskFileName, UsbClassDevice.DescriptorsFileName],
            all);
    }

    [Fact]
    public void The_composite_device_keeps_the_console_first_and_its_release_number_says_the_classes()
    {
        var target = Targets.Load("pico-usb");
        var keyboard = UsbClassDevice.Descriptors(target, UsbClassSet.Keyboard);
        var all = UsbClassDevice.Descriptors(target, UsbClassSet.Hid | UsbClassSet.Midi | UsbClassSet.Disk);

        // bcdDevice (USB 2.0 Table 9-8, bytes 12 and 13): 1.00 and the classes' bits in decimal, 1.01 a keyboard, 1.31 all five
        Assert.Equal((0x01, 0x01), (keyboard.Device[13], keyboard.Device[12]));
        Assert.Equal((0x01, 0x31), (all.Device[13], all.Device[12]));
        // the console's two interfaces, then the HID one; all five: HID, MIDI's two and the drive's, six in all
        Assert.Equal(3, keyboard.Configuration[4]);
        Assert.Equal(6, all.Configuration[4]);
        Assert.Equal(all.Configuration.Length, all.Configuration[2] | (all.Configuration[3] << 8));
        byte[] console = [.. UsbCdcConsole.Descriptors(target).Configuration];
        Assert.Equal(console.Skip(9), all.Configuration.Skip(9).Take(console.Length - 9));
    }
}

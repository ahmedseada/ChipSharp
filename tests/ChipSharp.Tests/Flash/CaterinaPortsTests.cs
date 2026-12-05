using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.Shared;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "avrdude" on a board whose bootloader comes up as a port of its own, the Pro Micro's Caterina (not yet
/// tried on a real board): the 1200-baud touch of the program's port, the wait for the port that appears, the ask for a
/// double tap of RST when no port answers, and avrdude's avr109 command line on the bootloader's port. All with
/// stand-ins: the ports are lists that change with a clock the waits move on, the touch is recorded, avrdude is
/// <see cref="FakeTool"/>. No real port is opened, and none but the program's is touched (the PC's Bluetooth ports, COM3
/// to COM6, are in every list).
/// </summary>
public sealed class CaterinaPortsTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private static readonly SerialPortInfo[] Bluetooth =
    [
        new("COM3", "Standard Serial over Bluetooth link"), new("COM4", "Standard Serial over Bluetooth link"),
        new("COM5", "Standard Serial over Bluetooth link"), new("COM6", "Standard Serial over Bluetooth link"),
    ];

    /// <summary>The program's port: a ChipSharp program's USB console, pid.codes' test ids.</summary>
    private static readonly SerialPortInfo Program = new("COM10", "USB Serial Device", 0x1209, 0x0001);

    /// <summary>The bootloader's port: SparkFun's Caterina at 16 MHz (1B4F:9205), under another number.</summary>
    private static readonly SerialPortInfo Caterina = new("COM11", "SparkFun Pro Micro", 0x1b4f, 0x9205);

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public async Task The_touch_resets_the_program_and_the_new_port_is_the_bootloaders()
    {
        var board = new FakeBoard(Bluetooth.Append(Program));
        board.OnTouch = () => board.After(TimeSpan.FromSeconds(0.5), Bluetooth.Append(Caterina));
        var stages = new List<FlashProgress>();

        var port = await board.Ports.FindAsync(Shipped.Load("promicro"), null, new Stages(stages), CancellationToken.None);

        Assert.Equal("COM11", port);
        Assert.Equal(["COM10"], board.Touched);
        Assert.InRange(board.Now.TotalSeconds, 0.5, 0.75);
        Assert.Equal(
            [
                new FlashProgress("COM10: opened at 1200 baud and closed, which resets the board into its bootloader", 0),
                new FlashProgress("COM11: the bootloader's port", 0),
            ],
            stages);
    }

    [Fact]
    public async Task A_port_given_is_touched_as_it_is_and_a_bootloader_waiting_already_is_taken_at_once()
    {
        // given: touched even without known ids; its bootloader came back under the same name with other ids (Linux)
        var given = new SerialPortInfo("/dev/ttyACM0", "Pro Micro", 0x1234, 0x5678);
        var board = new FakeBoard(Bluetooth.Append(given));
        board.OnTouch = () =>
        {
            board.After(TimeSpan.FromSeconds(0.25), Bluetooth);
            board.After(TimeSpan.FromSeconds(1), Bluetooth.Append(new SerialPortInfo("/dev/ttyACM0", "Caterina", 0x2341, 0x0036)));
        };
        Assert.Equal("/dev/ttyACM0", await board.Ports.FindAsync(Shipped.Load("promicro"), " /dev/ttyACM0 ", null, CancellationToken.None));
        Assert.Equal(["/dev/ttyACM0"], board.Touched);

        // a double tap before chipsharp flash: Caterina is there, nothing is touched
        var waiting = new FakeBoard(Bluetooth.Append(Caterina));
        var stages = new List<FlashProgress>();
        Assert.Equal("COM11", await waiting.Ports.FindAsync(Shipped.Load("promicro"), null, new Stages(stages), CancellationToken.None));
        Assert.Empty(waiting.Touched);
        Assert.Equal([new FlashProgress("COM11: the bootloader is waiting already", 0)], stages);
    }

    [Fact]
    public async Task With_no_program_port_it_asks_for_a_double_tap_and_takes_the_port_that_comes()
    {
        // an empty board, or a program without the USB console: only the Bluetooth ports, never touched
        var board = new FakeBoard(Bluetooth);
        board.After(TimeSpan.FromSeconds(12), Bluetooth.Append(Caterina));
        var stages = new List<FlashProgress>();

        var port = await board.Ports.FindAsync(Shipped.Load("promicro"), null, new Stages(stages), CancellationToken.None);

        Assert.Equal("COM11", port);
        Assert.Empty(board.Touched);
        Assert.Equal(
            [
                new FlashProgress("No serial port is the board's program (COM3 (Standard Serial over Bluetooth link), COM4 " +
                    "(Standard Serial over Bluetooth link), COM5 (Standard Serial over Bluetooth link), COM6 (Standard Serial " +
                    "over Bluetooth link)): reset the board into its bootloader by hand, RST to GND twice within a second (a " +
                    "double tap); waiting 30 s for its port", 0),
            ],
            stages);
    }

    [Fact]
    public async Task A_touch_no_bootloader_answers_and_one_that_does_not_open_ask_for_a_double_tap()
    {
        // the program's port opens, but no new port comes within 8 s; the double tap's does
        var silent = new FakeBoard(Bluetooth.Append(Program));
        silent.After(TimeSpan.FromSeconds(20), Bluetooth.Append(Caterina));
        var stages = new List<FlashProgress>();
        Assert.Equal("COM11", await silent.Ports.FindAsync(Shipped.Load("promicro"), null, new Stages(stages), CancellationToken.None));
        Assert.Equal(["COM10"], silent.Touched);
        Assert.StartsWith("No bootloader's port came within 8 s of the touch on COM10: reset the board into its bootloader by hand",
            stages[^1].Stage);

        // the program's port does not open (a terminal has it)
        var busy = new FakeBoard(Bluetooth.Append(Program)) { Opens = false };
        busy.After(TimeSpan.FromSeconds(3), Bluetooth.Append(Caterina));
        stages.Clear();
        Assert.Equal("COM11", await busy.Ports.FindAsync(Shipped.Load("promicro"), null, new Stages(stages), CancellationToken.None));
        Assert.Equal(["COM10"], busy.Touched);
        Assert.StartsWith("COM10 did not open at 1200 baud: reset the board into its bootloader by hand", Assert.Single(stages).Stage);

        // when the program's port comes back (the reset was not taken), it is not taken for the bootloader's
        var back = new FakeBoard(Bluetooth.Append(Program));
        back.OnTouch = () =>
        {
            back.After(TimeSpan.FromSeconds(0.2), Bluetooth);
            back.After(TimeSpan.FromSeconds(2), Bluetooth.Append(Program));
        };
        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            back.Ports.FindAsync(Shipped.Load("promicro"), null, null, CancellationToken.None));
        Assert.StartsWith("No bootloader's port came within 8 s of the touch on COM10, and no bootloader's port came within 30 s",
            error.Message);
        Assert.InRange(back.Now.TotalSeconds, 38, 39);
    }

    [Fact]
    public void The_programs_port_is_the_one_with_the_targets_usb_ids_or_an_Arduino_sketchs_and_never_another()
    {
        var promicro = Shipped.Load("promicro");
        SerialPortInfo leonardo = new("COM12", "Arduino Leonardo", 0x2341, 0x8036);
        SerialPortInfo sparkfun = new("COM13", "SparkFun Pro Micro", 0x1b4f, 0x9206);
        SerialPortInfo nano = new("COM7", "USB-SERIAL CH340", 0x1a86, 0x7523);

        Assert.Equal("COM10", CaterinaPorts.ProgramPort(promicro, [.. Bluetooth, nano, Program]));
        Assert.Equal("COM12", CaterinaPorts.ProgramPort(promicro, [.. Bluetooth, leonardo]));
        Assert.Equal("COM13", CaterinaPorts.ProgramPort(promicro, [sparkfun, .. Bluetooth]));
        Assert.Null(CaterinaPorts.ProgramPort(promicro, [.. Bluetooth, nano]));
        Assert.Equal("2 serial ports look like the board's program: COM10 (USB Serial Device), COM12 (Arduino Leonardo). " +
            "Say which is the board's with --port, e.g. --port COM10.",
            Assert.Throws<ChipSharpException>(() => CaterinaPorts.ProgramPort(promicro, [Program, leonardo])).Message);

        // a board with ids of its own: its program's port is found by them
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("mine", """{ "inherits": "promicro", "usb": { "vid": "0x16C0", "pid": "0x05E1" } }""")));
        Assert.Equal("COM20", CaterinaPorts.ProgramPort(targets.Load("mine"), [Program with { Name = "COM19", VendorId = 0x1d50 },
            new SerialPortInfo("COM20", "Mine", 0x16c0, 0x05e1)]));
    }

    [Fact]
    public async Task A_flash_of_the_Pro_Micro_resets_it_and_runs_avrdude_avr109_on_the_bootloaders_port()
    {
        var avrdude = new FakeTool(Path.Combine(_scratch, "avrdude"), "avrdude", 0, "avrdude: 1234 bytes of flash verified");
        var hex = Path.Combine(_scratch, "program", "Blink.hex");
        Directory.CreateDirectory(Path.GetDirectoryName(hex)!);
        File.WriteAllText(hex, ":00000001FF\r\n");
        var board = new FakeBoard(Bluetooth.Append(Program));
        board.OnTouch = () => board.After(TimeSpan.FromSeconds(1), Bluetooth.Append(Caterina));
        var flasher = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null,
            () => throw new InvalidOperationException("The Arduino ports' list is not the Pro Micro's."), board.Ports);
        var stages = new List<FlashProgress>();

        await flasher.FlashAsync(hex, Shipped.Load("promicro"), new FlashOptions(), new Stages(stages), CancellationToken.None);

        var settings = new AvrdudeSettings("avr109", "atmega32u4", 57600, Touch1200: true);
        Assert.Equal(["-c", "avr109", "-p", "atmega32u4", "-P", "COM11", "-b", "57600", "-D", "-U", $"flash:w:{hex}:i"],
            AvrdudeFlasher.Arguments(settings, "COM11", hex));
        var commandLine = AvrdudeFlasher.CommandLine(AvrdudeFlasher.Arguments(settings, "COM11", hex));
        Assert.Equal(commandLine, avrdude.CommandLine);
        Assert.Equal(["COM10"], board.Touched);
        Assert.Equal(
            [
                new FlashProgress("COM10: opened at 1200 baud and closed, which resets the board into its bootloader", 0),
                new FlashProgress("COM11: the bootloader's port", 0),
                new FlashProgress($"COM11: avrdude {commandLine}", 0),
                new FlashProgress("COM11: written and verified; the promicro runs it", 1),
            ],
            stages);

        // the tests' own flasher never touches a port: a Pro Micro is refused before any is opened
        var plain = new AvrdudeFlasher(name => name == "CHIPSHARP_AVRDUDE" ? avrdude.Path : null, () => [Program]);
        Assert.Equal("A test touched COM10 at 1200 baud.", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            plain.FlashAsync(hex, Shipped.Load("promicro"), new FlashOptions(), null, CancellationToken.None))).Message);

        // avrdude that gets no answer from Caterina says what to do
        var failing = new FakeTool(Path.Combine(_scratch, "failing"), "avrdude", 1, "avrdude: butterfly_recv(): programmer is not responding");
        var again = new FakeBoard(Bluetooth.Append(Caterina));
        var error = await Assert.ThrowsAsync<ChipSharpException>(() => new AvrdudeFlasher(
                name => name == "CHIPSHARP_AVRDUDE" ? failing.Path : null, () => [], again.Ports)
            .FlashAsync(hex, Shipped.Load("promicro"), new FlashOptions(), null, CancellationToken.None));
        Assert.StartsWith("avrdude could not flash 'Blink.hex' to the board on COM11 (exit code 1). The bootloader on COM11 did " +
            "not answer as Caterina should: it waits about 8 s after a reset", error.Message);
    }

    /// <summary>
    /// A board as the ports show it: the list now, the lists from times on (scripted, or from the touch), the ports
    /// touched; a clock that the waits move on.
    /// </summary>
    private sealed class FakeBoard
    {
        private readonly List<(TimeSpan At, SerialPortInfo[] Ports)> _changes = [];
        private SerialPortInfo[] _ports;

        public FakeBoard(IEnumerable<SerialPortInfo> ports)
        {
            _ports = [.. ports];
            Ports = new CaterinaPorts(List, Touch, Delay, () => Now);
        }

        public CaterinaPorts Ports { get; }

        public TimeSpan Now { get; private set; }

        public List<string> Touched { get; } = [];

        /// <summary>Whether a touched port opens.</summary>
        public bool Opens { get; init; } = true;

        /// <summary>What the board does when its port is touched: its changes, from then on.</summary>
        public Action? OnTouch { get; set; }

        /// <summary>The ports become <paramref name="ports"/> <paramref name="delay"/> from now.</summary>
        public void After(TimeSpan delay, IEnumerable<SerialPortInfo> ports) => _changes.Add((Now + delay, [.. ports]));

        private IReadOnlyList<SerialPortInfo> List()
        {
            foreach (var change in _changes.Where(change => change.At <= Now).OrderBy(change => change.At).ToList())
            {
                _ports = change.Ports;
                _changes.Remove(change);
            }

            return _ports;
        }

        private bool Touch(string port)
        {
            Touched.Add(port);
            if (Opens)
            {
                OnTouch?.Invoke();
            }

            return Opens;
        }

        private Task Delay(TimeSpan time, CancellationToken cancellationToken)
        {
            Assert.Equal(CaterinaPorts.Poll, time);
            Now += time;
            return Task.CompletedTask;
        }
    }

    /// <summary>Keeps every stage reported, in order, as it comes.</summary>
    private sealed class Stages(List<FlashProgress> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value);
    }
}

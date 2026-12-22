using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Flasher.Shared;
using ChipSharp.Flasher.Uf2Copy;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// The flasher "uf2-copy", for the Pico: the .uf2 copied to the boot loader's drive (RPI-RP2), found by its name or
/// given, with folders standing in for drives; and what it says when there is none, or more than one.
/// </summary>
public sealed class Uf2CopyFlasherTests : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public async Task The_uf2_is_copied_to_the_one_drive_named_RPI_RP2()
    {
        var pico = Shipped.Load("pico");
        Assert.Equal(("uf2-copy", "RPI-RP2"), (pico.Flasher, pico.Setting("uf2Drive")));
        Assert.IsType<Uf2CopyFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("uf2-copy"));

        var drive = BootDrive("e");
        var other = Folder("c");
        var uf2 = Image();
        var flasher = new Uf2CopyFlasher(() => [new Uf2Drive(other, "Windows"), new Uf2Drive(drive, "RPI-RP2")]);
        var stages = new List<string>();

        await flasher.FlashAsync(uf2, pico, new FlashOptions(), new Stages(stages), CancellationToken.None);

        Assert.Equal(File.ReadAllBytes(uf2), File.ReadAllBytes(Path.Combine(drive, "Blink.uf2")));
        Assert.Equal(
            [
                $"{drive}: copying Blink.uf2 (1024 bytes)",
                $"{drive}: copied; the pico writes it into its flash, restarts and runs it",
            ],
            stages);
        Assert.Empty(Directory.GetFiles(other));
    }

    [Fact]
    public async Task A_drive_given_is_taken_when_it_is_a_boot_loaders_and_found_by_its_folder_name_on_Linux()
    {
        var pico = Shipped.Load("pico");
        var uf2 = Image();
        var given = BootDrive("given");
        var flasher = new Uf2CopyFlasher(() => throw new InvalidOperationException("A drive was given."));

        await flasher.FlashAsync(uf2, pico, new FlashOptions(given), null, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(given, "Blink.uf2")));

        var notBoot = Folder("documents");
        var error = await Assert.ThrowsAsync<ChipSharpException>(() =>
            flasher.FlashAsync(uf2, pico, new FlashOptions(notBoot), null, CancellationToken.None));
        Assert.Equal(
            $"'{notBoot}' is not a UF2 boot loader's drive (it has no INFO_UF2.TXT): give the board's (RPI-RP2), which " +
            "shows when BOOTSEL is held while the board is plugged in.",
            error.Message);
        Assert.Empty(Directory.GetFiles(notBoot));

        // Linux mounts a drive as a folder named after it, e.g. /media/me/RPI-RP2
        var mounted = BootDrive(Path.Combine("media", "RPI-RP2"));
        await new Uf2CopyFlasher(() => [new Uf2Drive(mounted + Path.DirectorySeparatorChar, null)])
            .FlashAsync(uf2, pico, new FlashOptions(), null, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(mounted, "Blink.uf2")));
    }

    /// <summary>
    /// The boards whose console is on a UART and whose drive is the RP2040's boot ROM's: the Pico and the generic RP2040
    /// board (rp2040-w25q128), whose .uf2 goes to RPI-RP2 as the Pico's does, with no port touched.
    /// </summary>
    [Theory]
    [InlineData("pico", "RPI-RP2")]
    [InlineData("rp2040-w25q128", "RPI-RP2")]
    public async Task A_board_with_its_console_on_a_UART_has_its_uf2_copied_to_the_boot_ROMs_drive(string name, string label)
    {
        var target = Shipped.Load(name);
        Assert.Equal(("uart0", "uf2-copy", label), (target.Setting("consolePort"), target.Flasher, target.Setting("uf2Drive")));
        var drive = BootDrive("e");
        var uf2 = Image();
        var stages = new List<string>();

        await new Uf2CopyFlasher(() => [new Uf2Drive(Folder("c"), "Windows"), new Uf2Drive(drive, label)])
            .FlashAsync(uf2, target, new FlashOptions(), new Stages(stages), CancellationToken.None);

        Assert.Equal(File.ReadAllBytes(uf2), File.ReadAllBytes(Path.Combine(drive, "Blink.uf2")));
        Assert.Equal(
            [
                $"{drive}: copying Blink.uf2 (1024 bytes)",
                $"{drive}: copied; the {name} writes it into its flash, restarts and runs it",
            ],
            stages);
    }

    [Fact]
    public void Without_the_drive_or_with_two_the_error_says_what_to_do()
    {
        var none = Assert.Throws<ChipSharpException>(() => new Uf2CopyFlasher(() => [new Uf2Drive(@"C:\", "Windows")])
            .FindDrive("RPI-RP2"));
        Assert.Equal(
            "No drive named RPI-RP2 was found: hold the board's BOOTSEL button while plugging it in by USB (or while " +
            "pressing its reset), and its boot loader shows as a drive of that name; or give the drive with --port, " +
            @"e.g. --port E:\.",
            none.Message);

        var two = Assert.Throws<ChipSharpException>(() => new Uf2CopyFlasher(() =>
            [new Uf2Drive(@"E:\", "RPI-RP2"), new Uf2Drive(@"F:\", "rpi-rp2")]).FindDrive("RPI-RP2"));
        Assert.Equal(@"2 drives are named RPI-RP2: E:\, F:\. Say which is the board's with --port, e.g. --port E:\.",
            two.Message);
    }

    // ---- A board whose console is its USB port: the 1200-baud touch into BOOTSEL first (Uf2Touch) ------------------
    //
    // All with stand-ins: the drives and the ports are lists that change with a clock the waits move on, the touch is
    // recorded. No real port is opened, and none but the program's is touched (the PC's Bluetooth ports, COM3 to COM6,
    // and a pico-sdk program's port are in every list).

    private static readonly SerialPortInfo[] Bluetooth =
    [
        new("COM3", "Standard Serial over Bluetooth link"), new("COM4", "Standard Serial over Bluetooth link"),
        new("COM5", "Standard Serial over Bluetooth link"), new("COM6", "Standard Serial over Bluetooth link"),
    ];

    /// <summary>Another board's program: pico-sdk's stdio_usb on an RP2040 (2E8A:000A), which is never touched.</summary>
    private static readonly SerialPortInfo PicoSdk = new("COM12", "USB Serial Device", 0x2e8a, 0x000a);

    /// <summary>The program's port: a ChipSharp program's USB console, pid.codes' test ids.</summary>
    private static readonly SerialPortInfo Program = new("COM10", "USB Serial Device", 0x1209, 0x0001);

    [Theory]
    [InlineData("pico-usb", "RPI-RP2")]
    [InlineData("rp2040-w25q128-usb", "RPI-RP2")]
    [InlineData("rp2350-zero-usb", "RP2350")]
    [InlineData("nrf52840-supermini-usb", "NICENANO")]
    public async Task A_board_with_its_console_on_USB_is_touched_into_BOOTSEL_and_the_uf2_copied_to_the_drive_that_comes(
        string name, string label)
    {
        var target = Shipped.Load(name);
        Assert.Equal(("usb", "uf2-copy", label), (target.Setting("consolePort"), target.Flasher, target.Setting("uf2Drive")));
        var drive = BootDrive("e");
        var board = new FakeBoard([.. Bluetooth, PicoSdk, Program]);
        board.OnTouch = () => board.After(TimeSpan.FromSeconds(1.5), new Uf2Drive(drive, label));
        var stages = new List<string>();

        await board.Flasher.FlashAsync(Image(), target, new FlashOptions(), new Stages(stages), CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(drive, "Blink.uf2")));
        Assert.Equal(["COM10"], board.Touched);
        Assert.InRange(board.Now.TotalSeconds, 1.5, 1.75);
        Assert.Equal(
            [
                $"COM10: opened at 1200 baud and closed, which restarts the board as its boot loader's drive ({label})",
                $"{drive}: copying Blink.uf2 (1024 bytes)",
                $"{drive}: copied; the {name} writes it into its flash, restarts and runs it",
            ],
            stages);
    }

    [Fact]
    public async Task The_drive_there_already_is_taken_at_once_and_no_port_is_touched()
    {
        var drive = BootDrive("e");
        var board = new FakeBoard([.. Bluetooth, Program], new Uf2Drive(drive, "RPI-RP2"));

        await board.Flasher.FlashAsync(Image(), Shipped.Load("pico-usb"), new FlashOptions(), null, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(drive, "Blink.uf2")));
        Assert.Empty(board.Touched);
        Assert.Equal(TimeSpan.Zero, board.Now);
    }

    [Fact]
    public async Task With_no_programs_port_or_one_that_does_not_open_it_asks_for_BOOTSEL_and_takes_the_drive_that_comes()
    {
        var target = Shipped.Load("pico-usb");
        var drive = BootDrive("e");
        var none = new FakeBoard(Bluetooth);
        none.After(TimeSpan.FromSeconds(5), new Uf2Drive(drive, "RPI-RP2"));
        var stages = new List<string>();

        await none.Flasher.FlashAsync(Image(), target, new FlashOptions(), new Stages(stages), CancellationToken.None);

        Assert.Empty(none.Touched);
        Assert.InRange(none.Now.TotalSeconds, 5, 5.25);
        Assert.Equal("No serial port is the board's program (COM3 (Standard Serial over Bluetooth link), COM4 (Standard " +
            "Serial over Bluetooth link), COM5 (Standard Serial over Bluetooth link), COM6 (Standard Serial over Bluetooth " +
            "link)): hold the board's BOOTSEL button while plugging it in by USB (or while pressing its reset); waiting 30 s " +
            "for the drive RPI-RP2", stages[0]);

        // a port a terminal has open: no reset, so the same ask at once
        var busy = new FakeBoard([.. Bluetooth, Program]) { Opens = false };
        busy.After(TimeSpan.FromSeconds(3), new Uf2Drive(BootDrive("f"), "RPI-RP2"));
        stages.Clear();

        await busy.Flasher.FlashAsync(Image(), target, new FlashOptions(), new Stages(stages), CancellationToken.None);

        Assert.Equal(["COM10"], busy.Touched);
        Assert.InRange(busy.Now.TotalSeconds, 3, 3.25);
        Assert.StartsWith("COM10 did not open at 1200 baud (a terminal may have it open): hold the board's BOOTSEL button",
            stages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_touch_no_drive_answers_ends_after_the_ask_with_an_error_that_says_what_to_do()
    {
        var board = new FakeBoard([.. Bluetooth, Program]);
        var stages = new List<string>();

        var error = await Assert.ThrowsAsync<ChipSharpException>(() => board.Flasher.FlashAsync(Image(),
            Shipped.Load("pico-usb"), new FlashOptions(), new Stages(stages), CancellationToken.None));

        Assert.Equal(["COM10"], board.Touched);
        Assert.InRange(board.Now.TotalSeconds, 40, 40.25);
        Assert.Equal("No drive named RPI-RP2 came within 10 s of the touch on COM10, and no drive named RPI-RP2 came within " +
            "30 s: hold the board's BOOTSEL button while plugging it in by USB (or while pressing its reset), and run " +
            "chipsharp flash again; or give the drive with --port.", error.Message);
        Assert.Equal(2, stages.Count);
        Assert.StartsWith("No drive named RPI-RP2 came within 10 s of the touch on COM10: hold the board's BOOTSEL button",
            stages[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_port_given_is_touched_as_it_is_and_a_folder_given_is_the_drive()
    {
        var target = Shipped.Load("pico-usb");
        var drive = BootDrive("e");
        var given = new FakeBoard(Bluetooth);
        given.OnTouch = () => given.After(TimeSpan.FromSeconds(1), new Uf2Drive(drive, "RPI-RP2"));

        await given.Flasher.FlashAsync(Image(), target, new FlashOptions("COM7"), null, CancellationToken.None);

        Assert.Equal(["COM7"], given.Touched);
        Assert.True(File.Exists(Path.Combine(drive, "Blink.uf2")));

        var folder = BootDrive("given");
        var flasher = new Uf2CopyFlasher(() => throw new InvalidOperationException("A drive was given."),
            new Uf2Touch(() => throw new InvalidOperationException("A drive was given."),
                () => throw new InvalidOperationException("No port is listed."), _ => throw new InvalidOperationException(
                    "No port is touched."), (_, _) => Task.CompletedTask, () => TimeSpan.Zero));
        await flasher.FlashAsync(Image(), target, new FlashOptions(folder), null, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(folder, "Blink.uf2")));
    }

    [Fact]
    public void The_programs_port_is_the_one_with_the_targets_usb_ids_and_two_are_an_error()
    {
        var target = Shipped.Load("pico-usb");

        Assert.Equal("COM10", Uf2Touch.ProgramPort(target, [.. Bluetooth, PicoSdk, Program]));
        Assert.Null(Uf2Touch.ProgramPort(target, [.. Bluetooth, PicoSdk]));
        var two = Assert.Throws<ChipSharpException>(() => Uf2Touch.ProgramPort(target,
            [Program, new SerialPortInfo("COM11", "USB Serial Device", 0x1209, 0x0001)]));
        Assert.Equal("2 serial ports look like the board's program: COM10 (USB Serial Device), COM11 (USB Serial Device). " +
            "Say which is the board's with --port, e.g. --port COM10.", two.Message);
        Assert.True(Uf2Touch.ConsoleOnUsb(target));
        Assert.False(Uf2Touch.ConsoleOnUsb(Shipped.Load("pico")));
    }

    /// <summary>
    /// A board as the PC sees it: its ports, the drives (some coming at a time), the ports touched; a clock that the waits
    /// move on; the flasher and its touch on them.
    /// </summary>
    private sealed class FakeBoard
    {
        private readonly List<(TimeSpan At, Uf2Drive Drive)> _coming = [];
        private readonly List<Uf2Drive> _drives;
        private readonly List<SerialPortInfo> _ports;

        public FakeBoard(IEnumerable<SerialPortInfo> ports, params Uf2Drive[] drives)
        {
            _ports = [.. ports];
            _drives = [.. drives];
            var touch = new Uf2Touch(Drives, () => _ports, Touch, Delay, () => Now);
            Flasher = new Uf2CopyFlasher(Drives, touch);
        }

        public Uf2CopyFlasher Flasher { get; }

        public TimeSpan Now { get; private set; }

        public List<string> Touched { get; } = [];

        /// <summary>Whether a touched port opens.</summary>
        public bool Opens { get; init; } = true;

        /// <summary>What the board does when its port is touched.</summary>
        public Action? OnTouch { get; set; }

        /// <summary><paramref name="drive"/> appears <paramref name="delay"/> from now.</summary>
        public void After(TimeSpan delay, Uf2Drive drive) => _coming.Add((Now + delay, drive));

        private List<Uf2Drive> Drives()
        {
            foreach (var coming in _coming.Where(coming => coming.At <= Now).ToList())
            {
                _drives.Add(coming.Drive);
                _coming.Remove(coming);
            }

            return [.. _drives];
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
            Assert.Equal(Uf2Touch.Poll, time);
            Now += time;
            return Task.CompletedTask;
        }
    }

    private string Image()
    {
        var path = Path.Combine(Folder("program"), "Blink.uf2");
        File.WriteAllBytes(path, [.. Enumerable.Range(0, 1024).Select(i => (byte)i)]);
        return path;
    }

    /// <summary>A folder that stands for a boot loader's drive: it has INFO_UF2.TXT, as the RP2040's has.</summary>
    private string BootDrive(string name)
    {
        var folder = Folder(name);
        File.WriteAllText(Path.Combine(folder, Uf2CopyFlasher.InfoFile), "UF2 Bootloader v3.0\r\nModel: Raspberry Pi RP2\r\n");
        return folder;
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_scratch, name)).FullName;

    private sealed class Stages(List<string> stages) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => stages.Add(value.Stage);
    }
}

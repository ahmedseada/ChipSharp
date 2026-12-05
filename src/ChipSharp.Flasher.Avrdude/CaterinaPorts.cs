using System.Globalization;
using System.IO.Ports;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Avrdude;

/// <summary>
/// The port of an ATmega32U4 board's bootloader (Caterina: the Pro Micro's, the Leonardo's), which comes up as a serial
/// port of its own only after a reset it stays for, under other USB ids than the program's port, for about 8 s
/// (Caterina.c: TIMEOUT_PERIOD 8000). As the Arduino IDE does it (boards.txt: upload.use_1200bps_touch=true and
/// upload.wait_for_upload_port=true): the program's port is opened at 1200 baud and closed (the "1200-baud touch",
/// which the program's USB console answers with a watchdog reset into the bootloader: atmega32u4_usb.c), then the port
/// that appears is the bootloader's. When no port answers the touch (none is the program's, it does not open, or no new
/// port comes), the board is reset by hand (RST to GND twice, quickly: Caterina then stays), and the wait goes on.
/// Not yet tried on a real board: the waits are tested with stand-ins for the ports and the touch.
/// </summary>
public sealed class CaterinaPorts
{
    /// <summary>How long the bootloader's port may take to come after the touch: 8 s, Caterina's own time.</summary>
    public static readonly TimeSpan TouchWait = TimeSpan.FromSeconds(8);

    /// <summary>How long to wait after asking for a reset by hand.</summary>
    public static readonly TimeSpan HandWait = TimeSpan.FromSeconds(30);

    /// <summary>How often the ports are listed while waiting.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The USB ids of the ATmega32U4 bootloaders this flasher knows (Arduino's boards.txt, the first vid/pid of
    /// leonardo and micro, 2341 and 2A03; SparkFun's boards.txt, promicro's build.pid.0: 9205 at 16 MHz, 9203 at 8 MHz).
    /// A port with one of them is a bootloader already waiting (after a reset by hand): it is taken as it is.
    /// </summary>
    public static IReadOnlyList<(int Vendor, int Product)> Bootloaders { get; } =
        [(0x2341, 0x0036), (0x2341, 0x0037), (0x2a03, 0x0036), (0x2a03, 0x0037), (0x1b4f, 0x9205), (0x1b4f, 0x9203)];

    /// <summary>
    /// The USB ids of the programs of the same boards (their second vid/pid: 8036, 8037; SparkFun's 9206 and 9204), which
    /// the touch resets as it does a ChipSharp program (whose ids are the target's "usb.vid" and "usb.pid").
    /// </summary>
    public static IReadOnlyList<(int Vendor, int Product)> Programs { get; } =
        [(0x2341, 0x8036), (0x2341, 0x8037), (0x2a03, 0x8036), (0x2a03, 0x8037), (0x1b4f, 0x9206), (0x1b4f, 0x9204)];

    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly Func<string, bool> _touch;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<TimeSpan> _clock;

    /// <summary>The ports of this computer, the real touch (<see cref="Touch"/>), real time.</summary>
    public CaterinaPorts()
        : this(SerialPorts.List, Touch, Task.Delay, Stopwatch())
    {
    }

    /// <summary>
    /// For tests: lists the ports with <paramref name="ports"/>, touches a port with <paramref name="touch"/> (true when it
    /// opened), waits with <paramref name="delay"/> and reads the time waited with <paramref name="clock"/>.
    /// </summary>
    internal CaterinaPorts(Func<IReadOnlyList<SerialPortInfo>> ports, Func<string, bool> touch,
        Func<TimeSpan, CancellationToken, Task> delay, Func<TimeSpan> clock)
    {
        _ports = ports;
        _touch = touch;
        _delay = delay;
        _clock = clock;
    }

    /// <summary>
    /// The bootloader's port: a bootloader's port that is there already (unless a port is given); else the program's
    /// port (<paramref name="givenPort"/>, or the one port with the program's ids) is touched at 1200 baud and the port
    /// that appears within <see cref="TouchWait"/> taken; else, after asking for a reset by hand, the port that appears
    /// within <see cref="HandWait"/> more. Each step is reported to <paramref name="progress"/>.
    /// </summary>
    /// <exception cref="ChipSharpException">Several ports look like the program's, or no bootloader came.</exception>
    public async Task<string> FindAsync(TargetDescription target, string? givenPort, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var before = _ports();
        if (string.IsNullOrWhiteSpace(givenPort)
            && before.FirstOrDefault(port => Bootloaders.Contains((port.VendorId ?? -1, port.ProductId ?? -1))) is { } waiting)
        {
            progress?.Report(new FlashProgress($"{waiting.Name}: the bootloader is waiting already", 0));
            return waiting.Name;
        }

        var program = string.IsNullOrWhiteSpace(givenPort) ? ProgramPort(target, before) : givenPort.Trim();
        string why;
        if (program is null)
        {
            why = "No serial port is the board's program (" +
                (before.Count == 0 ? "there is none" : string.Join(", ", before)) + ")";
        }
        else if (!_touch(program))
        {
            why = $"{program} did not open at 1200 baud";
        }
        else
        {
            progress?.Report(new FlashProgress($"{program}: opened at 1200 baud and closed, which resets the board into " +
                "its bootloader", 0));
            if (await NewPortAsync(before, _clock() + TouchWait, cancellationToken).ConfigureAwait(false) is { } found)
            {
                progress?.Report(new FlashProgress($"{found}: the bootloader's port", 0));
                return found;
            }

            why = $"No bootloader's port came within {TouchWait.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s " +
                $"of the touch on {program}";
        }

        progress?.Report(new FlashProgress($"{why}: reset the board into its bootloader by hand, RST to GND twice " +
            $"within a second (a double tap); waiting {HandWait.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s " +
            "for its port", 0));
        return await NewPortAsync(before, _clock() + HandWait, cancellationToken).ConfigureAwait(false) is { } port
            ? port
            : throw new ChipSharpException($"{why}, and no bootloader's port came within " +
                $"{HandWait.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s: the board's bootloader (Caterina) " +
                "comes up as a serial port of its own for about 8 s after a double tap of RST to GND. Plug the board in, " +
                "double-tap RST and run chipsharp flash again within those seconds, or give the program's port with --port.");
    }

    /// <summary>
    /// The port with the program's USB ids: the target's ("usb.vid", "usb.pid": a ChipSharp program's) or an Arduino
    /// program's on the same boards (<see cref="Programs"/>); null when none has them. A port of another kind (Bluetooth,
    /// another board) is never touched.
    /// </summary>
    /// <exception cref="ChipSharpException">Several ports have them.</exception>
    public static string? ProgramPort(TargetDescription target, IReadOnlyList<SerialPortInfo> ports)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ports);
        var own = (Id(target.Setting("usb.vid")), Id(target.Setting("usb.pid")));
        var programs = ports.Where(port => port.VendorId is { } vendor && port.ProductId is { } product
            && ((vendor, product) == own || Programs.Contains((vendor, product)))).ToList();
        return programs.Count switch
        {
            0 => null,
            1 => programs[0].Name,
            _ => throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{programs.Count} serial ports look like the board's program: {string.Join(", ", programs)}. Say which " +
                $"is the board's with --port, e.g. --port {programs[0].Name}.")),
        };
    }

    /// <summary>
    /// Waits until a port is there that was not (or one that was, with other USB ids: a bootloader under a name the
    /// system gave again), and returns it; null at <paramref name="until"/>. A bootloader's ids come first, when two come.
    /// </summary>
    private async Task<string?> NewPortAsync(IReadOnlyList<SerialPortInfo> before, TimeSpan until,
        CancellationToken cancellationToken)
    {
        var known = before.ToDictionary(port => port.Name, port => (port.VendorId, port.ProductId), StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var now = _ports();
            var fresh = now.Where(port => !known.TryGetValue(port.Name, out var ids) || ids != (port.VendorId, port.ProductId))
                .OrderBy(port => Bootloaders.Contains((port.VendorId ?? -1, port.ProductId ?? -1)) ? 0 : 1).ToList();
            if (fresh.Count > 0)
            {
                return fresh[0].Name;
            }

            if (_clock() >= until)
            {
                return null;
            }

            await _delay(Poll, cancellationToken).ConfigureAwait(false);
        }
    }

    private static int Id(string? text) =>
        text is { Length: > 2 } && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
            ? id
            : -1;

    /// <summary>
    /// The 1200-baud touch, as PlatformIO's and the Arduino IDE's: the port opened at 1200 baud with DTR on, DTR off, and
    /// closed, so that the board sees the line coding 1200 and DTR fall (CDC.cpp, atmega32u4_usb.c). True when the port
    /// opened.
    /// </summary>
    public static bool Touch(string port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(port);
        try
        {
            using var serial = new SerialPort(port, 1200) { DtrEnable = true };
            serial.Open();
            serial.DtrEnable = false;
            try
            {
                serial.Close();
            }
            catch (IOException)
            {
                // the board may reset (and its port go) before the port is closed
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidOperationException)
        {
            return false;
        }
    }

    private static Func<TimeSpan> Stopwatch()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        return () => watch.Elapsed;
    }
}

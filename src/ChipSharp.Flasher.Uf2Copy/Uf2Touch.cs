using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Flasher.Uf2Copy;

/// <summary>
/// The way to the boot loader's drive of a board whose console is its chip's own USB port (the target's "consolePort":
/// "usb": the boards "pico-usb" and "rp2350-zero-usb"), whose program reboots the chip into BOOTSEL when the PC opens its
/// port at 1200 baud and closes it (chipsharp_usb_cdc.c): a drive of that name there already is taken at once; else the
/// program's port (given, or the one port with the target's USB ids, "usb.vid" and "usb.pid") is touched at 1200 baud and
/// the drive that appears within <see cref="TouchWait"/> taken; else, after asking for BOOTSEL held while the board is
/// plugged in, the drive that appears within <see cref="HandWait"/> more. A port of another kind (Bluetooth, another
/// board) is never touched. Not yet tried on a real board: the waits are tested with stand-ins for the drives, the ports
/// and the touch.
/// </summary>
public sealed class Uf2Touch
{
    /// <summary>
    /// How long the drive may take to come after the touch: the program waits 2 ms, the boot ROM reboots, its drive is
    /// enumerated and mounted (a few seconds on Windows).
    /// </summary>
    public static readonly TimeSpan TouchWait = TimeSpan.FromSeconds(10);

    /// <summary>How long to wait after asking for BOOTSEL by hand.</summary>
    public static readonly TimeSpan HandWait = TimeSpan.FromSeconds(30);

    /// <summary>How often the drives are listed while waiting.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    private readonly Func<IEnumerable<Uf2Drive>> _drives;
    private readonly Func<IReadOnlyList<SerialPortInfo>> _ports;
    private readonly Func<string, bool> _touch;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<TimeSpan> _clock;

    /// <summary>
    /// The drives from <paramref name="drives"/>, this computer's serial ports, the real touch
    /// (<see cref="SerialTouch.Touch1200"/>), real time.
    /// </summary>
    public Uf2Touch(Func<IEnumerable<Uf2Drive>> drives)
        : this(drives, SerialPorts.List, SerialTouch.Touch1200, Task.Delay, Stopwatch())
    {
    }

    /// <summary>
    /// For tests: lists the drives with <paramref name="drives"/> and the ports with <paramref name="ports"/>, touches a
    /// port with <paramref name="touch"/> (true when it opened), waits with <paramref name="delay"/> and reads the time
    /// waited with <paramref name="clock"/>.
    /// </summary>
    internal Uf2Touch(Func<IEnumerable<Uf2Drive>> drives, Func<IReadOnlyList<SerialPortInfo>> ports, Func<string, bool> touch,
        Func<TimeSpan, CancellationToken, Task> delay, Func<TimeSpan> clock)
    {
        _drives = drives;
        _ports = ports;
        _touch = touch;
        _delay = delay;
        _clock = clock;
    }

    /// <summary>
    /// True when <paramref name="target"/>'s console is its USB port (its "consolePort" is "usb"), so that its program
    /// answers the touch.
    /// </summary>
    public static bool ConsoleOnUsb(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return string.Equals(target.Setting("consolePort"), "usb", StringComparison.Ordinal);
    }

    /// <summary>
    /// The boot loader's drive, named <paramref name="label"/>: there already; else after the touch of the program's port
    /// (<paramref name="givenPort"/>, or the one with the target's USB ids); else after asking for BOOTSEL by hand
    /// (<paramref name="enter"/>, the target's "uf2Enter", says how). Each step is reported to <paramref name="progress"/>.
    /// </summary>
    /// <exception cref="ChipSharpException">Two drives or several ports look like the board's, or no drive came.</exception>
    public async Task<string> FindDriveAsync(TargetDescription target, string label, string? givenPort, string? enter,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (Drive(label) is { } there)
        {
            return there;
        }

        var before = _ports();
        var program = string.IsNullOrWhiteSpace(givenPort) ? ProgramPort(target, before) : givenPort.Trim();
        string why;
        if (program is null)
        {
            why = "No serial port is the board's program (" +
                (before.Count == 0 ? "there is none" : string.Join(", ", before)) + ")";
        }
        else if (!_touch(program))
        {
            why = $"{program} did not open at 1200 baud (a terminal may have it open)";
        }
        else
        {
            progress?.Report(new FlashProgress($"{program}: opened at 1200 baud and closed, which restarts the board as its " +
                $"boot loader's drive ({label})", 0));
            if (await DriveAsync(label, _clock() + TouchWait, cancellationToken).ConfigureAwait(false) is { } found)
            {
                return found;
            }

            why = $"No drive named {label} came within {Seconds(TouchWait)} s of the touch on {program}";
        }

        progress?.Report(new FlashProgress($"{why}: {Uf2CopyFlasher.Enter(enter)}; waiting {Seconds(HandWait)} s for the " +
            $"drive {label}", 0));
        return await DriveAsync(label, _clock() + HandWait, cancellationToken).ConfigureAwait(false) is { } drive
            ? drive
            : throw new ChipSharpException($"{why}, and no drive named {label} came within {Seconds(HandWait)} s: " +
                $"{Uf2CopyFlasher.Enter(enter)}, and run chipsharp flash again; or give the drive with --port.");
    }

    /// <summary>
    /// The port with the target's USB ids ("usb.vid", "usb.pid": a ChipSharp program's console); null when none has them.
    /// </summary>
    /// <exception cref="ChipSharpException">Several ports have them.</exception>
    public static string? ProgramPort(TargetDescription target, IReadOnlyList<SerialPortInfo> ports)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ports);
        var ids = (Id(target.Setting("usb.vid")), Id(target.Setting("usb.pid")));
        var programs = ports.Where(port => port.VendorId is { } vendor && port.ProductId is { } product
            && (vendor, product) == ids).ToList();
        return programs.Count switch
        {
            0 => null,
            1 => programs[0].Name,
            _ => throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{programs.Count} serial ports look like the board's program: {string.Join(", ", programs)}. Say which " +
                $"is the board's with --port, e.g. --port {programs[0].Name}.")),
        };
    }

    /// <summary>The one drive named <paramref name="label"/> now, or null; two are an error.</summary>
    private string? Drive(string label)
    {
        var drives = _drives().Where(drive => Uf2CopyFlasher.IsNamed(drive, label)).ToList();
        return drives.Count switch
        {
            0 => null,
            1 => drives[0].Root,
            _ => throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{drives.Count} drives are named {label}: {string.Join(", ", drives.Select(d => d.Root))}. Say which " +
                $"is the board's with --port, e.g. --port {drives[0].Root}.")),
        };
    }

    /// <summary>Waits until a drive named <paramref name="label"/> is there and returns it; null at <paramref name="until"/>.</summary>
    private async Task<string?> DriveAsync(string label, TimeSpan until, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (Drive(label) is { } drive)
            {
                return drive;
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

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString(CultureInfo.InvariantCulture);

    private static Func<TimeSpan> Stopwatch()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        return () => watch.Elapsed;
    }
}

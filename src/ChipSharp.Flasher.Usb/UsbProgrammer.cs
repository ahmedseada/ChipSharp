using System.Globalization;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.Usb;

/// <summary>
/// A kind of USB programmer one of ChipSharp's own flashers talks to (an ST-LINK, a WCH-LinkE, a Digispark's
/// bootloader): what messages call it, the USB ids it may have, the interface its protocol is on, and what to say when it
/// is not there or cannot be opened. <see cref="Open"/> finds the one to use and opens it, or fails saying why and what
/// to do.
/// </summary>
/// <param name="Name">What messages call it: "ST-LINK", "WCH-LinkE", "Digispark bootloader".</param>
/// <param name="Ids">The USB ids it may have (an ST-LINK V2's, V2-1's, V3's).</param>
/// <param name="Interface">The interface its protocol is on (its number).</param>
public sealed record UsbProgrammer(string Name, IReadOnlyList<UsbId> Ids, int Interface)
{
    /// <summary>What Windows needs for ChipSharp to talk to a programmer: WinUSB, which Zadig installs.</summary>
    public const string ZadigWinUsb =
        "WinUSB, which Zadig installs (https://zadig.akeo.ie: Options > List All Devices, pick the device, WinUSB, " +
        "Replace Driver or Install Driver)";

    /// <summary>What Windows needs for ChipSharp to talk to it, for messages: by default <see cref="ZadigWinUsb"/>.</summary>
    public string WindowsDriver { get; init; } = ZadigWinUsb;

    /// <summary>The registered flasher that does the same through the outside tool ("probe-rs"), for messages; null for none.</summary>
    public string? Fallback { get; init; }

    /// <summary>What a message adds when none is plugged in: how it is wired to the board; null for nothing.</summary>
    public string? Wiring { get; init; }

    /// <summary>
    /// A sentence a message ends with when none is plugged in, after the wiring: what to do with another kind of programmer
    /// ("A probe of another kind ... is flashed with --flasher probe-rs."); null for none.
    /// </summary>
    public string? OtherKinds { get; init; }

    /// <summary>What else may have it open, for messages ("STM32CubeProgrammer, OpenOCD, probe-rs").</summary>
    public string Others { get; init; } = "another flasher or debugger";

    /// <summary>
    /// The ones plugged in now: every device with one of its <see cref="Ids"/>; on Windows, for a composite device, the
    /// node of its <see cref="Interface"/> (which has the driver of its own) in place of the whole device's.
    /// </summary>
    public IReadOnlyList<UsbFound> Find(IUsbHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var found = new List<UsbFound>();
        foreach (var id in Ids)
        {
            var all = host.Find(id);
            var own = all.Where(device => device.Interface == Interface).ToList();
            found.AddRange(own.Count > 0 ? own : all.Where(device => device.Interface is null));
        }

        return found;
    }

    /// <summary>
    /// The one to use, opened, with its <see cref="Interface"/> claimed: the one plugged in, or among several the one
    /// whose serial number is <paramref name="port"/> (<c>--port</c>). Fails with a <see cref="ChipSharpException"/> that
    /// says why and what to do: none, several and no --port, none with that serial number, no permission, in use, not
    /// WinUSB, or not a system ChipSharp talks to USB on.
    /// </summary>
    public IUsbLink Open(IUsbHost host, string? port)
    {
        ArgumentNullException.ThrowIfNull(host);

        IReadOnlyList<UsbFound> found;
        try
        {
            found = Find(host);
        }
        catch (UsbException e)
        {
            throw new ChipSharpException(Failure(e, null), e);
        }

        var device = Choose(found, string.IsNullOrWhiteSpace(port) ? null : port.Trim());
        try
        {
            return host.Open(device, Interface);
        }
        catch (UsbException e)
        {
            throw new ChipSharpException(Failure(e, device), e);
        }
    }

    /// <summary>"0483:3748 or 0483:374b".</summary>
    public string IdList => string.Join(" or ", Ids);

    /// <summary>The device to use among <paramref name="found"/>: the one there is, or the one with the serial number <paramref name="port"/>.</summary>
    internal UsbFound Choose(IReadOnlyList<UsbFound> found, string? port)
    {
        if (found.Count == 0)
        {
            throw new ChipSharpException($"No {Name} is plugged in (no USB device has its ids, {IdList}): plug it in by USB" +
                (Wiring is null ? "." : $", and wire it to the board: {Wiring}.") + (OtherKinds is null ? "" : $" {OtherKinds}"));
        }

        if (port is not null)
        {
            var named = found.Where(device => string.Equals(device.SerialNumber, port, StringComparison.OrdinalIgnoreCase)
                || string.Equals(device.Path, port, StringComparison.Ordinal)).ToList();
            return named.Count == 1
                ? named[0]
                : throw new ChipSharpException(named.Count == 0
                    ? $"No {Name} with the serial number {port} is plugged in; there is {List(found)}."
                    : $"More than one {Name} answers to {port} ({List(named)}): unplug all but one.");
        }

        if (found.Count == 1)
        {
            return found[0];
        }

        var serials = found.Select(device => device.SerialNumber).ToList();
        return serials.All(serial => serial is not null) && serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() == serials.Count
            ? throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{found.Count} {Name}s are plugged in ({List(found)}): say which with --port and its serial number " +
                $"(--port {serials[0]})."))
            : throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"{found.Count} {Name}s are plugged in ({List(found)}), and their serial numbers do not tell them apart: " +
                $"unplug all but one."));
    }

    /// <summary>What a failed find or open says: why, and what to do (<paramref name="device"/> null for a find).</summary>
    internal string Failure(UsbException e, UsbFound? device)
    {
        var it = device is null ? $"the {Name}" : $"the {Describe(device)}";
        var fallback = Fallback is null ? "" : $" Or flash with --flasher {Fallback}, which runs the outside tool instead.";
        return e.Failure switch
        {
            UsbFailure.Unsupported => $"ChipSharp's own flasher for the {Name} talks to USB on Windows and Linux only." +
                (Fallback is null ? "" : $" Flash with --flasher {Fallback}, which runs the outside tool."),
            UsbFailure.Access => $"Linux does not let you open {it} ({device?.Path}): a udev rule must give your user access " +
                $"to it (or run as root). Put the line {UdevRule(device?.Id ?? Ids[0])} in a file such as " +
                "/etc/udev/rules.d/70-chipsharp.rules, then sudo udevadm control --reload-rules, and plug it in again " +
                "(chipsharp setup -t <board> checks for one).",
            UsbFailure.Busy => $"{Capital(it)} is in use ({e.Message}): close what else may have it ({Others}), unplug it " +
                "and plug it in again.",
            UsbFailure.Driver => $"{Capital(it)} has {(device?.Driver is { } driver ? $"the driver {driver}" : "no driver")}, " +
                $"but ChipSharp talks to it through WinUSB: install {WindowsDriver}.{fallback}",
            UsbFailure.Disconnected => $"{Capital(it)} went away as it was opened: plug it in again, and flash again.",
            _ => $"{Capital(it)} could not be opened: {e.Message}.{fallback}",
        };
    }

    /// <summary>The udev rule line that lets the logged-in user open a device with these ids.</summary>
    public static string UdevRule(UsbId id) => string.Create(CultureInfo.InvariantCulture,
        $"SUBSYSTEM==\"usb\", ATTR{{idVendor}}==\"{id.VendorId:x4}\", ATTR{{idProduct}}==\"{id.ProductId:x4}\", " +
        $"MODE=\"0660\", TAG+=\"uaccess\"");

    private string List(IEnumerable<UsbFound> devices) => string.Join(", ", devices.Select(Describe));

    /// <summary>
    /// A device as messages name it: what it calls itself (<see cref="UsbFound.ToString"/>), or, when it says nothing (a
    /// Digispark's bootloader on Linux), this programmer's name: "Digispark bootloader (USB 16d0:0753)".
    /// </summary>
    private string Describe(UsbFound device) =>
        device.Product is null ? device.ToString().Replace("a USB device (", $"{Name} (", StringComparison.Ordinal) : device.ToString();

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

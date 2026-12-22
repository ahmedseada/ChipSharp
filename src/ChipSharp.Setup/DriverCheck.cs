using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Setup;

/// <summary>
/// What Windows can tell of a driver hint (a target's "tools.drivers"): for each "USB vvvv:pppp" in it, whether a driver
/// package that names that device is installed, which is an oem*.inf in %SystemRoot%\INF (a driver Windows Update, a
/// vendor's installer or Zadig installed). Offline, read-only, and best effort: a device whose driver is Windows' own
/// (usbser, WinUSB through its descriptors) has no such file, and a hint with no USB id is not checked.
/// <para>
/// On Linux the kernel has the drivers, so it says instead what lets the user open the device: for a USB-serial bridge
/// (a hint that says "USB-serial" or "USB-UART"), the group that owns its /dev/ttyUSB* or /dev/ttyACM* port (dialout, or
/// uucp on Arch) and whether the user is in it, read from /etc/group and /etc/passwd; for a device a flasher opens
/// through libusb (an ST-LINK, a WCH-LinkE, a USBasp, the Digispark's bootloader), whether a udev rule names its USB id,
/// read from the udev rules folders. It changes nothing: no group, no rule, no sudo.
/// </para>
/// </summary>
public sealed partial class DriverCheck
{
    /// <summary>Where udev reads its rules from, the administrator's first.</summary>
    private static readonly string[] UdevFolders = ["/etc/udev/rules.d", "/usr/lib/udev/rules.d", "/lib/udev/rules.d"];

    private readonly string? _infFolder;
    private readonly LinuxUsb? _linux;
    private readonly Func<int, IReadOnlyList<UsbDeviceInfo>?>? _devices;
    private List<(string Path, string Text)>? _infs;
    private List<(string Path, string Text)>? _rules;

    /// <param name="infFolder">The folder of the installed driver packages; null for Windows' own (%SystemRoot%\INF), none elsewhere.</param>
    /// <param name="devices">
    /// The USB devices of a vendor plugged in now, with their drivers (null: cannot say), which a hint that names WinUSB
    /// trusts over the packages; null for Windows' own (<see cref="UsbDevices.List"/>) with Windows' packages, none with
    /// another folder of packages.
    /// </param>
    public DriverCheck(string? infFolder = null, Func<int, IReadOnlyList<UsbDeviceInfo>?>? devices = null)
    {
        _infFolder = infFolder ?? (OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF")
            : null);
        _devices = devices ?? (infFolder is null && OperatingSystem.IsWindows() ? UsbDevices.List : null);
        _linux = infFolder is null && OperatingSystem.IsLinux()
            ? new LinuxUsb("/etc/group", "/etc/passwd", UdevFolders, Environment.UserName)
            : null;
    }

    /// <summary>A check of Linux's view of the devices, from these files, for the user <see cref="LinuxUsb.User"/>.</summary>
    public DriverCheck(LinuxUsb linux)
    {
        _linux = linux ?? throw new ArgumentNullException(nameof(linux));
    }

    /// <summary>The line above the hints.</summary>
    public string Heading => _linux is null
        ? "Drivers, which chipsharp setup does not install:"
        : "USB devices on Linux, whose access chipsharp setup does not change:";

    /// <summary>
    /// A hint as the list shows it: as the target says on Windows; on Linux without its Windows driver, which Linux does not
    /// need ("CH340 USB-serial of a clone, USB 1a86:7523").
    /// </summary>
    public string Show(string hint)
    {
        ArgumentNullException.ThrowIfNull(hint);
        if (_linux is null || UsbId().Match(hint) is not { Success: true } match)
        {
            return hint;
        }

        return hint[..(match.Index + match.Length)];
    }

    /// <summary>The USB ids in a hint: "1a86:7523" for "CH340 USB-serial, USB 1a86:7523: ...".</summary>
    public static IReadOnlyList<(string Vendor, string Product)> UsbIds(string hint)
    {
        ArgumentNullException.ThrowIfNull(hint);
        return [.. UsbId().Matches(hint).Select(match => (match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value.ToUpperInvariant()))];
    }

    /// <summary>
    /// "a driver is installed (C:\Windows\INF\oem65.inf)", "no driver for USB 1a86:7523 is installed yet", or null when
    /// it cannot tell (no USB id in the hint, or not Windows). A hint that names WinUSB (a device one of ChipSharp's own
    /// USB flashers talks to, through WinUSB) is told which driver the package installs: "WinUSB is installed for it
    /// (...)", or "a driver is installed (...), but it is libusb-win32, not WinUSB"; and when the device is plugged in, what
    /// Windows gave it is told instead, as it is surer (a device with Microsoft OS descriptors gets WinUSB with no package
    /// at all). On Linux: what lets the user open the device, and whether it is there.
    /// </summary>
    public string? Check(string hint)
    {
        var ids = UsbIds(hint);
        if (_linux is not null)
        {
            return ids.Count == 0 ? null : CheckLinux(hint, ids, _linux);
        }

        if (ids.Count == 0 || _infFolder is null || !Directory.Exists(_infFolder))
        {
            return null;
        }

        var winUsb = WinUsb().IsMatch(hint);
        if (winUsb && PluggedIn(ids) is { } plugged)
        {
            return plugged;
        }

        foreach (var (vendor, product) in ids)
        {
            var key = $"VID_{vendor}&PID_{product}";
            var named = Infs().Where(inf => inf.Text.Contains(key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 0)
            {
                continue;
            }

            if (!winUsb)
            {
                return $"a driver is installed ({named[0].Path})";
            }

            // a WinUSB package (Zadig's, ST's STSW-LINK009) names WinUSB's service; another (libusb-win32, WCH's) does not
            return named.FirstOrDefault(inf => WinUsb().IsMatch(inf.Text)) is { Path: { } path }
                ? $"WinUSB is installed for it ({path})"
                : $"a driver is installed ({named[0].Path}), but it is {DriverName(named[0].Text)}, not WinUSB";
        }

        return $"no driver for USB {string.Join(" or ", ids.Select(id => $"{id.Vendor}:{id.Product}".ToLowerInvariant()))} " +
            "is installed yet";
    }

    /// <summary>Linux: the serial port's group for a USB-serial bridge, else a udev rule for a device libusb opens.</summary>
    private string CheckLinux(string hint, IReadOnlyList<(string Vendor, string Product)> ids, LinuxUsb linux)
    {
        var root = linux.User == "root";
        if (SerialBridge().IsMatch(hint))
        {
            var group = linux.SerialGroup();
            var state = root ? "you run as root, which needs no group"
                : group is null ? "this system has no dialout or uucp group, so ask its administrator which group owns /dev/ttyUSB0"
                : linux.InGroup(group) ? $"you ({linux.User}) are in it"
                : $"you ({linux.User}) are not in it yet: sudo usermod -aG {group} {linux.User}, then log out and in again";
            return $"on Linux: the kernel's own driver serves it, as the port /dev/ttyUSB0 or /dev/ttyACM0 (the next number for " +
                $"each more); opening it takes the group that owns the port{(group is null ? "" : $", {group}")}: {state}";
        }

        foreach (var (vendor, product) in ids)
        {
            if (Rules(linux).FirstOrDefault(rule => rule.Text.Contains(vendor, StringComparison.OrdinalIgnoreCase)
                    && rule.Text.Contains(product, StringComparison.OrdinalIgnoreCase)) is { Path: { } path })
            {
                return $"on Linux: it needs no driver; a udev rule names it ({path}), which lets the flasher open it";
            }
        }

        var (v, p) = (ids[0].Vendor.ToLowerInvariant(), ids[0].Product.ToLowerInvariant());
        return "on Linux: it needs no driver, but a udev rule must let your user open it" +
            (root ? " (you run as root, which needs none)" : "") + ", and none names it yet: put the line " +
            $"SUBSYSTEM==\"usb\", ATTR{{idVendor}}==\"{v}\", ATTR{{idProduct}}==\"{p}\", MODE=\"0660\", TAG+=\"uaccess\" " +
            "in a file such as /etc/udev/rules.d/70-chipsharp.rules, then sudo udevadm control --reload-rules and plug it in again";
    }

    /// <summary>
    /// For a hint that names WinUSB, what Windows gave the device when it is plugged in now: "plugged in now (WCH-Link (USB
    /// 1a86:8010)), with WinUSB" (on the device or one of its interfaces), or "..., with the driver WCHLinkDrv, not WinUSB";
    /// null when none is plugged in, or this computer cannot say.
    /// </summary>
    private string? PluggedIn(IReadOnlyList<(string Vendor, string Product)> ids)
    {
        foreach (var (vendor, product) in ids)
        {
            var vendorId = int.Parse(vendor, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var productId = int.Parse(product, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (_devices?.Invoke(vendorId)?.FirstOrDefault(device => device.ProductId == productId) is not { } device)
            {
                continue;
            }

            var drivers = new[] { device.Driver }.Concat(device.InterfaceDrivers.Values).OfType<string>().ToList();
            if (drivers.Any(driver => driver.Equals("WinUSB", StringComparison.OrdinalIgnoreCase)))
            {
                return $"plugged in now ({device}), with WinUSB";
            }

            // a composite device's own driver (usbccgp) is not the one that matters: its interfaces' are
            var shown = device.InterfaceDrivers.Count > 0 ? device.InterfaceDrivers.Values.OfType<string>().ToList() : drivers;
            return shown.Count == 0
                ? $"plugged in now ({device}), with no driver: it needs WinUSB"
                : $"plugged in now ({device}), with the driver {string.Join(", ", shown.Distinct(StringComparer.OrdinalIgnoreCase))}, not WinUSB";
        }

        return null;
    }

    /// <summary>What a driver package that is not WinUSB installs, from its text: "libusb-win32", "libusbK", "WCH's own driver".</summary>
    private static string DriverName(string inf) =>
        inf.Contains("libusb0", StringComparison.OrdinalIgnoreCase) ? "libusb-win32"
        : inf.Contains("libusbk", StringComparison.OrdinalIgnoreCase) ? "libusbK"
        : inf.Contains("WCH", StringComparison.OrdinalIgnoreCase) ? "WCH's own driver"
        : "another driver";

    private List<(string Path, string Text)> Infs() => _infs ??= ReadAll([_infFolder!], "oem*.inf");

    private List<(string Path, string Text)> Rules(LinuxUsb linux) => _rules ??= ReadAll(linux.UdevFolders, "*.rules");

    /// <summary>The files matching <paramref name="pattern"/> in the folders, in order; one that cannot be read is not counted.</summary>
    private static List<(string Path, string Text)> ReadAll(IEnumerable<string> folders, string pattern)
    {
        var files = new List<(string Path, string Text)>();
        foreach (var folder in folders.Where(Directory.Exists))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, pattern).Order(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        files.Add((file, File.ReadAllText(file)));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // one that cannot be read is not counted
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be listed: nothing is found
            }
        }

        return files;
    }

    [GeneratedRegex(@"\bUSB ([0-9A-Fa-f]{4}):([0-9A-Fa-f]{4})\b")]
    private static partial Regex UsbId();

    [GeneratedRegex(@"\bUSB-(serial|UART)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SerialBridge();

    [GeneratedRegex(@"\bWinUSB\b", RegexOptions.IgnoreCase)]
    private static partial Regex WinUsb();
}

/// <summary>
/// What Linux's files say of a user's access to USB devices, for <see cref="DriverCheck"/>: the group file (/etc/group),
/// the user file (/etc/passwd), the udev rules folders and the user's name. Read only.
/// </summary>
/// <param name="GroupFile">/etc/group: "dialout:x:20:alice,bob".</param>
/// <param name="PasswdFile">/etc/passwd: "alice:x:1000:1000:...", for the user's own (primary) group.</param>
/// <param name="UdevFolders">The folders of udev's rules, each "*.rules".</param>
/// <param name="User">The user's name.</param>
public sealed record LinuxUsb(string GroupFile, string PasswdFile, IReadOnlyList<string> UdevFolders, string User)
{
    /// <summary>The group that owns USB serial ports here: dialout (Debian, Ubuntu, Fedora), else uucp (Arch); null for neither.</summary>
    public string? SerialGroup()
    {
        var groups = Lines(GroupFile).Select(line => line.Split(':')[0]).ToHashSet(StringComparer.Ordinal);
        return groups.Contains("dialout") ? "dialout" : groups.Contains("uucp") ? "uucp" : null;
    }

    /// <summary>True when <see cref="User"/> is in <paramref name="group"/>: a member in the group file, or it is the user's own.</summary>
    public bool InGroup(string group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var entry = Lines(GroupFile).Select(line => line.Split(':')).FirstOrDefault(parts => parts.Length >= 4 && parts[0] == group);
        if (entry is null)
        {
            return false;
        }

        if (entry[3].Split(',', StringSplitOptions.TrimEntries).Contains(User, StringComparer.Ordinal))
        {
            return true;
        }

        var own = Lines(PasswdFile).Select(line => line.Split(':')).FirstOrDefault(parts => parts.Length >= 4 && parts[0] == User);
        return own is not null && own[3] == entry[2];
    }

    private static IEnumerable<string> Lines(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllLines(file) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

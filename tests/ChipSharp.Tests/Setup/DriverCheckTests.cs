using ChipSharp.Flasher.Shared;
using ChipSharp.Setup;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Setup;

/// <summary>
/// W6d setup: what <c>chipsharp setup --check</c> says of a board's driver hints. On Windows, read from a folder of driver
/// packages (oem*.inf) and a list of the devices plugged in, never this computer's: a hint that names WinUSB (a device one
/// of ChipSharp's own USB flashers opens) is told which driver its package installs (WinUSB, libusb-win32, libusbK, WCH's
/// own, another), and when the device is plugged in, what Windows gave it, on the device or one of its interfaces, which is
/// surer; any other hint whether a package names its device. On Linux, read from a group file, a user file and udev rules
/// folders: a USB-serial bridge's group and whether the user is in it, a libusb device's udev rule.
/// </summary>
public sealed class DriverCheckTests : IDisposable
{
    private const string WchLinkHint = "WCH-LinkE, USB 1a86:8010: WinUSB with Zadig, which ChipSharp's own flasher talks to it through";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("[Strings]\r\nDeviceName = \"WCH-Link\"\r\n[Install.NTamd64]\r\nInclude=winusb.inf\r\nAddService = WinUSB,0x00000002\r\n",
        "WinUSB is installed for it ({0})")]
    [InlineData("[Install]\r\nCopyFiles = libusb0.sys\r\n", "a driver is installed ({0}), but it is libusb-win32, not WinUSB")]
    [InlineData("[Install]\r\nCopyFiles = libusbK.sys\r\n", "a driver is installed ({0}), but it is libusbK, not WinUSB")]
    [InlineData("[Manufacturer]\r\n%WCH% = WCH, NTamd64\r\nAddService = WCHLinkDrv\r\n", "a driver is installed ({0}), but it is WCH's own driver, not WinUSB")]
    [InlineData("[Install]\r\nAddService = SomeDriver\r\n", "a driver is installed ({0}), but it is another driver, not WinUSB")]
    public void A_WinUSB_hint_is_told_which_driver_its_package_installs(string inf, string expected)
    {
        var folder = Infs(("oem12.inf", "[Devices]\r\n%Name% = Install, USB\\VID_1A86&PID_8010\r\n" + inf));

        var line = new DriverCheck(folder, _ => []).Check(WchLinkHint);

        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, expected, Path.Combine(folder, "oem12.inf")), line);
    }

    [Fact]
    public void A_device_plugged_in_now_says_what_Windows_gave_it_on_it_or_its_interfaces()
    {
        var folder = Infs(("oem3.inf", "USB\\VID_1A86&PID_8010\r\nCopyFiles = libusb0.sys\r\n"));
        IReadOnlyList<UsbDeviceInfo> Plugged(UsbDeviceInfo device) => [new UsbDeviceInfo(0x1A86, 0x7523, "USB-SERIAL CH340", "CH341SER_A64"), device];

        Assert.Equal("plugged in now (WCH-Link (USB 1a86:8010)), with WinUSB",
            new DriverCheck(folder, _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8010, "WCH-Link", "usbccgp")
            {
                InterfaceDrivers = new Dictionary<int, string?> { [0] = "WinUSB", [1] = "usbser" },
            })).Check(WchLinkHint));
        Assert.Equal("plugged in now (WCH-Link (USB 1a86:8010)), with WinUSB",
            new DriverCheck(folder, _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8010, "WCH-Link", "WinUSB"))).Check(WchLinkHint));
        // a composite device's own driver (usbccgp) is not the one that matters: its interfaces' are
        Assert.Equal("plugged in now (WCH-Link (USB 1a86:8010)), with the driver WCHLinkDrv, usbser, not WinUSB",
            new DriverCheck(folder, _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8010, "WCH-Link", "usbccgp")
            {
                InterfaceDrivers = new Dictionary<int, string?> { [0] = "WCHLinkDrv", [1] = "usbser", [2] = "usbser" },
            })).Check(WchLinkHint));
        Assert.Equal("plugged in now (a USB device (USB 1a86:8010)), with the driver libusb0, not WinUSB",
            new DriverCheck(folder, _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8010, null, "libusb0"))).Check(WchLinkHint));
        Assert.Equal("plugged in now (WCH-Link (USB 1a86:8010)), with no driver: it needs WinUSB",
            new DriverCheck(folder, _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8010, "WCH-Link"))).Check(WchLinkHint));

        // unplugged, or a computer that cannot say: the package scan
        var scanned = $"a driver is installed ({Path.Combine(folder, "oem3.inf")}), but it is libusb-win32, not WinUSB";
        Assert.Equal(scanned, new DriverCheck(folder, _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8012, "other"))).Check(WchLinkHint));
        Assert.Equal(scanned, new DriverCheck(folder, _ => null).Check(WchLinkHint));
        // a hint that does not name WinUSB is not told what is plugged in
        Assert.Equal($"a driver is installed ({Path.Combine(folder, "oem3.inf")})", new DriverCheck(folder,
            _ => Plugged(new UsbDeviceInfo(0x1A86, 0x8010, "WCH-Link", "WinUSB"))).Check("WCH-LinkE, USB 1a86:8010: WCH's driver"));
    }

    [Fact]
    public void A_hint_with_no_package_is_none_yet_and_one_with_no_USB_id_or_no_folder_cannot_be_told()
    {
        var folder = Infs(("oem1.inf", "USB\\VID_0483&PID_3748\r\n"), ("readme.txt", "USB\\VID_1A86&PID_8010"));
        var check = new DriverCheck(folder, _ => []);

        Assert.Equal("no driver for USB 1a86:8010 is installed yet", check.Check(WchLinkHint));
        Assert.Equal("no driver for USB 0483:374b or 0483:3752 is installed yet",
            check.Check("ST-LINK V2-1, USB 0483:374B or USB 0483:3752: WinUSB"));
        Assert.Equal($"a driver is installed ({Path.Combine(folder, "oem1.inf")})", check.Check("ST-LINK V2, USB 0483:3748: ST's driver"));
        Assert.Null(check.Check("a driver without a USB id"));
        Assert.Null(new DriverCheck(Path.Combine(_scratch, "missing"), _ => []).Check(WchLinkHint));
        Assert.Equal([("1A86", "8010"), ("0483", "374B")], DriverCheck.UsbIds("USB 1a86:8010 and USB 0483:374b"));
        Assert.Empty(DriverCheck.UsbIds("USB 1a86 8010, USB-1a86:8010"));
        Assert.Equal("Drivers, which chipsharp setup does not install:", check.Heading);
        Assert.Equal(WchLinkHint, check.Show(WchLinkHint));
    }

    // ---- Linux ----

    [Theory]
    [InlineData("dialout:x:20:alice,bob", "alice", "dialout: you (alice) are in it")]
    [InlineData("dialout:x:20:bob", "alice", "dialout: you (alice) are not in it yet: sudo usermod -aG dialout alice, then log out and in again")]
    [InlineData("dialout:x:1000:", "alice", "dialout: you (alice) are in it")]   // alice's own group (her passwd entry's 1000)
    [InlineData("uucp:x:14:alice", "alice", "uucp: you (alice) are in it")]
    [InlineData("root:x:0:\ndialout:x:20:", "root", "dialout: you run as root, which needs no group")]
    public void On_Linux_a_USB_serial_bridge_takes_the_group_of_its_port(string groups, string user, string end)
    {
        var check = Linux(groups, user);

        Assert.Equal("on Linux: the kernel's own driver serves it, as the port /dev/ttyUSB0 or /dev/ttyACM0 (the next number for each " +
            $"more); opening it takes the group that owns the port, {end}", check.Check("CH340 USB-serial of a clone, USB 1a86:7523: WCH's driver"));
        Assert.Equal("USB devices on Linux, whose access chipsharp setup does not change:", check.Heading);
        Assert.Equal("CH340 USB-serial of a clone, USB 1a86:7523", check.Show("CH340 USB-serial of a clone, USB 1a86:7523: WCH's driver"));
    }

    [Fact]
    public void On_Linux_a_system_with_no_serial_group_says_to_ask_and_a_libusb_device_needs_a_udev_rule()
    {
        Assert.Equal("on Linux: the kernel's own driver serves it, as the port /dev/ttyUSB0 or /dev/ttyACM0 (the next number for each " +
            "more); opening it takes the group that owns the port: this system has no dialout or uucp group, so ask its administrator " +
            "which group owns /dev/ttyUSB0", Linux("users:x:100:alice", "alice").Check("CP2102 USB-UART adapter, USB 10c4:ea60"));

        const string Rule = "SUBSYSTEM==\"usb\", ATTR{idVendor}==\"0483\", ATTR{idProduct}==\"3748\", MODE=\"0660\", TAG+=\"uaccess\"";
        Assert.Equal($"on Linux: it needs no driver, but a udev rule must let your user open it, and none names it yet: put the line " +
            $"{Rule} in a file such as /etc/udev/rules.d/70-chipsharp.rules, then sudo udevadm control --reload-rules and plug it in again",
            Linux("dialout:x:20:alice", "alice").Check("ST-LINK V2, USB 0483:3748: WinUSB"));
        Assert.Contains("must let your user open it (you run as root, which needs none), and none names it yet",
            Linux("dialout:x:20:", "root").Check("ST-LINK V2, USB 0483:3748: WinUSB"), StringComparison.Ordinal);

        var rules = Path.Combine(_scratch, "rules.d");
        Directory.CreateDirectory(rules);
        File.WriteAllText(Path.Combine(rules, "49-stlinkv2.rules"), "ATTRS{idVendor}==\"0483\", ATTRS{idProduct}==\"3748\", MODE=\"660\"\n");
        Assert.Equal($"on Linux: it needs no driver; a udev rule names it ({Path.Combine(rules, "49-stlinkv2.rules")}), which lets the " +
            "flasher open it", Linux("dialout:x:20:alice", "alice", rules).Check("ST-LINK V2, USB 0483:3748: WinUSB"));
        Assert.Null(Linux("dialout:x:20:alice", "alice").Check("a hint with no USB id"));
    }

    // ---- helpers ----

    private string Infs(params (string Name, string Text)[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "inf-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        foreach (var (name, text) in files)
        {
            File.WriteAllText(Path.Combine(folder, name), text);
        }

        return folder;
    }

    private DriverCheck Linux(string groups, string user, params string[] udev)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "etc-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        File.WriteAllText(Path.Combine(folder, "group"), groups.Replace("\\n", "\n", StringComparison.Ordinal) + "\n");
        File.WriteAllText(Path.Combine(folder, "passwd"), "root:x:0:0:root:/root:/bin/bash\nalice:x:1000:1000::/home/alice:/bin/bash\n");
        return new DriverCheck(new LinuxUsb(Path.Combine(folder, "group"), Path.Combine(folder, "passwd"),
            udev.Length > 0 ? udev : [Path.Combine(folder, "no-rules")], user));
    }
}

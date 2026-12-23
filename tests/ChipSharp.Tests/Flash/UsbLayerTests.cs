using ChipSharp.Abstractions;
using ChipSharp.Flasher.Usb;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// W6d's USB layer for ChipSharp's own USB flashers (src/ChipSharp.Flasher.Usb), with no USB device: the ids and setup
/// packets; <see cref="ScriptedUsbLink"/>, the fake device that expects transfers in an exact order (each mismatch and
/// failure word for word); the traces CHIPSHARP_USB_TRACE writes (<see cref="UsbTrace"/>: one line per open, transfer and
/// close, a failure after "!") read back as a script; <see cref="FakeUsbHost"/>; and <see cref="UsbProgrammer"/>, which
/// picks the device (the one there is, or by --port's serial number; a composite device's own interface on Windows) and
/// turns each failure into what to do (the udev rule, the driver, the outside tool by --flasher).
/// </summary>
public sealed class UsbLayerTests : IDisposable
{
    private static readonly UsbFound StLink = new(new UsbId(0x0483, 0x3748), "/dev/bus/usb/001/007")
    {
        SerialNumber = "066DFF", Product = "STM32 STLink",
    };

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Fact]
    public void Ids_devices_and_setup_packets_are_written_as_USB_tools_write_them()
    {
        Assert.Equal("0483:3748", new UsbId(0x0483, 0x3748).ToString());
        Assert.Equal("STM32 STLink (USB 0483:3748, serial 066DFF)", StLink.ToString());
        Assert.Equal("a USB device (USB 16d0:0753)", new UsbFound(new UsbId(0x16D0, 0x0753), "").ToString());

        // bmRequestType: bit 7 to the computer, bits 6-5 the type (class 1, vendor 2), bits 4-0 the recipient
        Assert.Equal(new UsbRequest(0xC0, 1, 2, 3), UsbRequest.VendorIn(1, 2, 3));
        Assert.Equal(new UsbRequest(0x40, 1, 0, 0), UsbRequest.VendorOut(1));
        Assert.Equal(new UsbRequest(0xC1, 1, 0, 0), UsbRequest.VendorIn(1, recipient: UsbRecipient.Interface));
        Assert.Equal(new UsbRequest(0xA1, 0xFE, 0, 0), UsbRequest.ClassIn(0xFE));
        Assert.Equal(new UsbRequest(0x21, 0x20, 0, 0), UsbRequest.ClassOut(0x20));
        Assert.Equal(new UsbRequest(0x80, 6, 0x0100, 0), UsbRequest.StandardIn(6, 0x0100));
        Assert.True(UsbRequest.VendorIn(1).IsIn);
        Assert.False(UsbRequest.VendorOut(1).IsIn);
    }

    // ---- ScriptedUsbLink ----

    [Fact]
    public void A_script_answers_each_transfer_in_its_order_and_says_when_every_step_was_taken()
    {
        var link = new ScriptedUsbLink(StLink,
        [
            new UsbWrite(2, [0xF1, 0x80]),
            new UsbRead(1, [0x26, 0x00, 0x83, 0x04]),
            new UsbControlIn(UsbRequest.VendorIn(1), [9, 8], Asked: 4),
            new UsbControlOut(UsbRequest.VendorOut(2, 1), [0xAA]),
        ], interfaceNumber: 3);

        Assert.Equal((StLink, 3), (link.Device, link.Interface));
        link.Write(2, [0xF1, 0x80], 1000);
        var reply = new byte[64];
        Assert.Equal(4, link.Read(1, reply, 1000));
        Assert.Equal([0x26, 0x00, 0x83, 0x04], reply[..4]);
        Assert.False(link.Done);
        Assert.Equal(2, link.Taken);
        Assert.Equal(2, link.ControlIn(UsbRequest.VendorIn(1), reply.AsSpan(0, 4), 1000));
        link.ControlOut(UsbRequest.VendorOut(2, 1), [0xAA], 1000);
        Assert.True(link.Done);

        Assert.Equal("The script has 4 steps, all taken, and then came: read 1 (64)",
            Assert.Throws<UsbScriptException>(() => link.Read(1, reply, 1000)).Message);
        link.Dispose();
        Assert.True(link.Closed);
        Assert.Throws<ObjectDisposedException>(() => link.Write(2, [1], 1000));
    }

    [Fact]
    public void A_transfer_the_script_does_not_expect_shows_both()
    {
        Assert.Equal("Step 1 of the script: expected write 2: f1 80\n  but came write 2: f2 30 a3",
            Mismatch([new UsbWrite(2, [0xF1, 0x80])], link => link.Write(2, [0xF2, 0x30, 0xA3], 1000)));
        Assert.Equal("Step 1 of the script: expected write 1: f1\n  but came write 2: f1",
            Mismatch([new UsbWrite(1, [0xF1])], link => link.Write(2, [0xF1], 1000)));
        Assert.Equal("Step 1 of the script: expected read 1\n  but came write 2: aa",
            Mismatch([new UsbRead(1, [])], link => link.Write(2, [0xAA], 1000)));
        Assert.Equal("Step 1 of the script: expected read 1\n  but came read 2 (64)",
            Mismatch([new UsbRead(1, [])], link => link.Read(2, new byte[64], 1000)));
        Assert.Equal("Step 1 of the script: expected control-in c0 01 0000 0000 (8)\n  but came control-in c0 01 0000 0000 (4)",
            Mismatch([new UsbControlIn(UsbRequest.VendorIn(1), [], Asked: 8)], link => link.ControlIn(UsbRequest.VendorIn(1), new byte[4], 1000)));
        Assert.Equal("Step 1 of the script: expected control-out 40 02 0001 0000: aa\n  but came control-out 40 02 0001 0000: ab",
            Mismatch([new UsbControlOut(UsbRequest.VendorOut(2, 1), [0xAA])], link => link.ControlOut(UsbRequest.VendorOut(2, 1), [0xAB], 1000)));
        Assert.Equal("Step 1 of the script: expected control-out 40 04 0000 0000: \n  but came control-in c0 00 0000 0000 (8)",
            Mismatch([new UsbControlOut(UsbRequest.VendorOut(4), [])], link => link.ControlIn(UsbRequest.VendorIn(0), new byte[8], 1000)));

        static string Mismatch(UsbStep[] steps, Action<ScriptedUsbLink> act) =>
            Assert.Throws<UsbScriptException>(() => act(new ScriptedUsbLink(StLink, steps))).Message;
    }

    [Theory]
    [InlineData(UsbFailure.Timeout, "the script's timeout")]
    [InlineData(UsbFailure.Stall, "the script's stall")]
    [InlineData(UsbFailure.Disconnected, "the script's disconnected")]
    public void A_step_that_fails_throws_the_USB_failure_and_a_reply_longer_than_asked_is_an_overflow(UsbFailure failure, string message)
    {
        var link = new ScriptedUsbLink(StLink, [new UsbRead(1, [1, 2, 3]) { Fails = failure }, new UsbRead(1, [1, 2, 3]),
            new UsbControlIn(UsbRequest.VendorIn(0), [1, 2, 3])]);

        var error = Assert.Throws<UsbException>(() => link.Read(1, new byte[8], 1000));
        Assert.Equal((failure, message), (error.Failure, error.Message));
        Assert.Equal("overflow: 3 bytes came for a read of 2", Assert.Throws<UsbException>(() => link.Read(1, new byte[2], 1000)).Message);
        Assert.Equal("overflow: the reply is longer than the length asked for",
            Assert.Throws<UsbException>(() => link.ControlIn(UsbRequest.VendorIn(0), new byte[2], 1000)).Message);
    }

    [Fact]
    public void A_trace_is_read_back_as_a_script_skipping_opens_closes_comments_and_blank_lines()
    {
        var steps = ScriptedUsbLink.FromTrace("""
            # an ST-LINK V2, recorded
            open 0483:3748 interface 0: STM32 STLink (USB 0483:3748, serial 066DFF)
            write 2: f1 80 00 00 00 00 00 00 00 00 00 00 00 00 00 00
            read 1 (6): 26 00 83 04 48 37

            control-in c0 01 0000 0000 (4): 01 02 03 04
            control-out 40 02 0001 0000: aa bb
            control-out 40 04 0000 0000:
            read 1 (64) ! timeout
            close
            """.Replace("\r\n", "\n", StringComparison.Ordinal));

        Assert.Equal(6, steps.Count);
        var write = Assert.IsType<UsbWrite>(steps[0]);
        Assert.Equal((2, 16, 0xF1), (write.Endpoint, write.Data.Length, (int)write.Data[0]));
        Assert.Equal([0x26, 0x00, 0x83, 0x04, 0x48, 0x37], Assert.IsType<UsbRead>(steps[1]).Reply);
        var controlIn = Assert.IsType<UsbControlIn>(steps[2]);
        Assert.Equal((UsbRequest.VendorIn(1), 4), (controlIn.Request, controlIn.Asked));
        Assert.Equal([1, 2, 3, 4], controlIn.Reply);
        var controlOut = Assert.IsType<UsbControlOut>(steps[3]);
        Assert.Equal((UsbRequest.VendorOut(2, 1), (byte[])[0xAA, 0xBB]), (controlOut.Request, controlOut.Data), new DataComparer());
        Assert.Empty(Assert.IsType<UsbControlOut>(steps[4]).Data);
        Assert.Equal(UsbFailure.Timeout, Assert.IsType<UsbRead>(steps[5]).Fails);

        Assert.Equal("Trace line 2 is not a transfer: writes 2: f1",
            Assert.Throws<FormatException>(() => ScriptedUsbLink.FromTrace("write 2: f1\nwrites 2: f1")).Message);
    }

    [Fact]
    public void A_traced_host_writes_a_line_for_each_open_transfer_failure_and_close_which_replays_as_its_script()
    {
        var file = Path.Combine(Directory.CreateDirectory(_scratch).FullName, "usb.trace");
        var refused = new UsbFound(new UsbId(0x16C0, 0x05DC), "/dev/bus/usb/001/009") { Product = "USBasp" };
        var steps = new UsbStep[]
        {
            new UsbWrite(2, [0xF1, 0x80]),
            new UsbRead(1, [0x26, 0x00]),
            new UsbControlIn(UsbRequest.VendorIn(1, 2, 3), [7]),
            new UsbControlOut(UsbRequest.VendorOut(4), []),
            new UsbRead(1, []) { Fails = UsbFailure.Stall },
        };
        var host = new UsbTrace(new FakeUsbHost().Add(StLink, interfaceNumber => new ScriptedUsbLink(StLink, steps, interfaceNumber))
            .Refuse(refused, UsbFailure.Access), file);

        Assert.Equal([StLink], host.Find(StLink.Id));
        using (var link = host.Open(StLink, 0))
        {
            link.Write(2, [0xF1, 0x80], 1000);
            var reply = new byte[6];
            link.Read(1, reply, 1000);
            link.ControlIn(UsbRequest.VendorIn(1, 2, 3), reply.AsSpan(0, 4), 1000);
            link.ControlOut(UsbRequest.VendorOut(4), [], 1000);
            Assert.Equal(UsbFailure.Stall, Assert.Throws<UsbException>(() => link.Read(1, reply, 1000)).Failure);
        }

        Assert.Equal(UsbFailure.Access, Assert.Throws<UsbException>(() => host.Open(refused, 0)).Failure);
        var lines = File.ReadAllText(file).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([
            "open 0483:3748 interface 0: STM32 STLink (USB 0483:3748, serial 066DFF)",
            "write 2: f1 80",
            "read 1 (6): 26 00",
            "control-in c0 01 0002 0003 (4): 07",
            "control-out 40 04 0000 0000: ",
            "read 1 (6) ! stall",
            "close",
            "open 16c0:05dc interface 0 ! access",
        ], lines);

        // the trace, read back, is the script the transfers followed
        var replayed = ScriptedUsbLink.FromTrace(File.ReadAllText(file));
        Assert.Equal(steps.Length, replayed.Count);
        var replay = new ScriptedUsbLink(StLink, replayed);
        replay.Write(2, [0xF1, 0x80], 1000);
        Assert.Equal(2, replay.Read(1, new byte[6], 1000));
        Assert.Equal(1, replay.ControlIn(UsbRequest.VendorIn(1, 2, 3), new byte[4], 1000));
        replay.ControlOut(UsbRequest.VendorOut(4), [], 1000);
        Assert.Equal(UsbFailure.Stall, Assert.Throws<UsbException>(() => replay.Read(1, new byte[6], 1000)).Failure);
        Assert.True(replay.Done);
    }

    [Fact]
    public void The_hosts_USB_is_traced_when_CHIPSHARP_USB_TRACE_names_a_file()
    {
        Assert.Equal("CHIPSHARP_USB_TRACE", UsbHost.TraceVariable);
        Assert.IsNotType<UsbTrace>(UsbHost.FromEnvironment(_ => null));
        Assert.IsNotType<UsbTrace>(UsbHost.FromEnvironment(_ => ""));
        Assert.IsType<UsbTrace>(UsbHost.FromEnvironment(name => name == UsbHost.TraceVariable ? Path.Combine(_scratch, "t") : null));
    }

    [Fact]
    public void The_fake_host_lists_by_id_opens_what_it_was_given_and_refuses_what_it_was_told_to()
    {
        var other = new UsbFound(new UsbId(0x1A86, 0x8010), "/dev/bus/usb/001/010");
        var host = new FakeUsbHost().Add(StLink, number => new ScriptedUsbLink(StLink, [], number)).Refuse(other, UsbFailure.Busy);

        Assert.Equal([StLink], host.Find(new UsbId(0x0483, 0x3748)));
        Assert.Empty(host.Find(new UsbId(0x0483, 0x374B)));
        Assert.Equal(2, host.Open(StLink, 2).Interface);
        Assert.Equal(UsbFailure.Busy, Assert.Throws<UsbException>(() => host.Open(other, 0)).Failure);
        var gone = new UsbFound(new UsbId(1, 2), "x");
        Assert.Equal((UsbFailure.Disconnected, "a USB device (USB 0001:0002) is not plugged into the fake host"),
            Assert.Throws<UsbException>(() => host.Open(gone, 0)).Let(e => (e.Failure, e.Message)));
        Assert.Equal([(StLink, 2), (other, 0), (gone, 0)], host.Opened);
        Assert.Equal(UsbFailure.Unsupported, Assert.Throws<UsbException>(() => new FakeUsbHost().CannotList().Find(StLink.Id)).Failure);
    }

    // ---- UsbProgrammer ----

    private static UsbProgrammer Programmer => new("ST-LINK", [new UsbId(0x0483, 0x3748), new UsbId(0x0483, 0x374B)], 0)
    {
        Fallback = "probe-rs",
        Wiring = "its SWDIO to the board's SWDIO",
        OtherKinds = "A probe of another kind is flashed with --flasher probe-rs.",
        Others = "STM32CubeProgrammer",
        WindowsDriver = "ST's driver",
    };

    [Fact]
    public void The_programmer_is_the_one_plugged_in_or_the_one_with_ports_serial_number()
    {
        var v21 = new UsbFound(new UsbId(0x0483, 0x374B), "/dev/bus/usb/002/003") { SerialNumber = "0670FF", Product = "STM32 STLink" };
        var programmer = Programmer;
        var host = new FakeUsbHost().Add(StLink, number => new ScriptedUsbLink(StLink, [], number))
            .Add(v21, number => new ScriptedUsbLink(v21, [], number));

        Assert.Equal("0483:3748 or 0483:374b", programmer.IdList);
        Assert.Equal([StLink, v21], programmer.Find(host));
        Assert.Same(v21, programmer.Open(host, " 0670ff ").Device);
        Assert.Same(StLink, programmer.Open(host, "/dev/bus/usb/001/007").Device);
        Assert.Equal("2 ST-LINKs are plugged in (STM32 STLink (USB 0483:3748, serial 066DFF), STM32 STLink (USB 0483:374b, serial " +
            "0670FF)): say which with --port and its serial number (--port 066DFF).",
            Assert.Throws<ChipSharpException>(() => programmer.Open(host, null)).Message);
        Assert.Equal("No ST-LINK with the serial number 123 is plugged in; there is STM32 STLink (USB 0483:3748, serial 066DFF), " +
            "STM32 STLink (USB 0483:374b, serial 0670FF).", Assert.Throws<ChipSharpException>(() => programmer.Open(host, "123")).Message);

        var twins = new[] { StLink with { SerialNumber = null }, v21 with { SerialNumber = null } };
        Assert.Equal("2 ST-LINKs are plugged in (STM32 STLink (USB 0483:3748), STM32 STLink (USB 0483:374b)), and their serial " +
            "numbers do not tell them apart: unplug all but one.", Assert.Throws<ChipSharpException>(() => programmer.Choose(twins, null)).Message);
        Assert.Equal("More than one ST-LINK answers to x (STM32 STLink (USB 0483:3748, serial x), STM32 STLink (USB 0483:374b, " +
            "serial x)): unplug all but one.", Assert.Throws<ChipSharpException>(() =>
                programmer.Choose([StLink with { SerialNumber = "x" }, v21 with { SerialNumber = "x" }], "x")).Message);
        Assert.Equal("No ST-LINK is plugged in (no USB device has its ids, 0483:3748 or 0483:374b): plug it in by USB, and wire it " +
            "to the board: its SWDIO to the board's SWDIO. A probe of another kind is flashed with --flasher probe-rs.",
            Assert.Throws<ChipSharpException>(() => programmer.Open(new FakeUsbHost(), null)).Message);
        Assert.Equal("No USBASP is plugged in (no USB device has its ids, 16c0:05dc): plug it in by USB.",
            Assert.Throws<ChipSharpException>(() => new UsbProgrammer("USBASP", [new UsbId(0x16C0, 0x05DC)], 0).Choose([], null)).Message);
    }

    [Fact]
    public void On_Windows_a_composite_devices_own_interface_is_taken_in_place_of_the_whole_device()
    {
        var whole = new UsbFound(new UsbId(0x1A86, 0x8010), @"\\?\usb#vid_1a86&pid_8010") { Driver = "usbccgp" };
        var mine = new UsbFound(new UsbId(0x1A86, 0x8010), @"\\?\usb#vid_1a86&pid_8010&mi_00") { Interface = 0, Driver = "WinUSB" };
        var serial = new UsbFound(new UsbId(0x1A86, 0x8010), "") { Interface = 1, Driver = "usbser" };
        var host = new FakeUsbHost().Add(whole, _ => null!).Add(mine, _ => null!).Add(serial, _ => null!);

        Assert.Equal([mine], new UsbProgrammer("WCH-LinkE", [new UsbId(0x1A86, 0x8010)], 0).Find(host));
        Assert.Equal([whole], new UsbProgrammer("WCH-LinkE", [new UsbId(0x1A86, 0x8010)], 2).Find(host));
    }

    [Fact]
    public void Each_failure_to_open_says_why_and_what_to_do()
    {
        var programmer = Programmer;
        string Failure(UsbFailure failure, UsbFound? device) => programmer.Failure(new UsbException(failure, "busy here"), device);

        Assert.Equal("ChipSharp's own flasher for the ST-LINK talks to USB on Windows and Linux only. Flash with --flasher probe-rs, " +
            "which runs the outside tool.", Failure(UsbFailure.Unsupported, null));
        Assert.Equal("ChipSharp's own flasher for the X talks to USB on Windows and Linux only.",
            new UsbProgrammer("X", [new UsbId(1, 2)], 0).Failure(new UsbException(UsbFailure.Unsupported, ""), null));
        Assert.Equal("Linux does not let you open the STM32 STLink (USB 0483:3748, serial 066DFF) (/dev/bus/usb/001/007): a udev rule " +
            "must give your user access to it (or run as root). Put the line SUBSYSTEM==\"usb\", ATTR{idVendor}==\"0483\", " +
            "ATTR{idProduct}==\"3748\", MODE=\"0660\", TAG+=\"uaccess\" in a file such as /etc/udev/rules.d/70-chipsharp.rules, " +
            "then sudo udevadm control --reload-rules, and plug it in again (chipsharp setup -t <board> checks for one).",
            Failure(UsbFailure.Access, StLink));
        Assert.Equal("The STM32 STLink (USB 0483:3748, serial 066DFF) is in use (busy here): close what else may have it " +
            "(STM32CubeProgrammer), unplug it and plug it in again.", Failure(UsbFailure.Busy, StLink));
        Assert.Equal("The STM32 STLink (USB 0483:3748, serial 066DFF) has the driver libusb0, but ChipSharp talks to it through " +
            "WinUSB: install ST's driver. Or flash with --flasher probe-rs, which runs the outside tool instead.",
            Failure(UsbFailure.Driver, StLink with { Driver = "libusb0" }));
        Assert.Equal("The STM32 STLink (USB 0483:3748, serial 066DFF) has no driver, but ChipSharp talks to it through WinUSB: " +
            "install ST's driver. Or flash with --flasher probe-rs, which runs the outside tool instead.", Failure(UsbFailure.Driver, StLink));
        Assert.Equal("The STM32 STLink (USB 0483:3748, serial 066DFF) went away as it was opened: plug it in again, and flash again.",
            Failure(UsbFailure.Disconnected, StLink));
        Assert.Equal("The STM32 STLink (USB 0483:3748, serial 066DFF) could not be opened: busy here. Or flash with --flasher " +
            "probe-rs, which runs the outside tool instead.", Failure(UsbFailure.Timeout, StLink));
        Assert.Equal("The ST-LINK could not be opened: busy here. Or flash with --flasher probe-rs, which runs the outside tool " +
            "instead.", Failure(UsbFailure.Other, null));
        // a device that says nothing of itself is named by the programmer's name
        Assert.Equal("The Digispark bootloader (USB 16d0:0753) went away as it was opened: plug it in again, and flash again.",
            new UsbProgrammer("Digispark bootloader", [new UsbId(0x16D0, 0x0753)], 0).Failure(
                new UsbException(UsbFailure.Disconnected, ""), new UsbFound(new UsbId(0x16D0, 0x0753), "/dev/bus/usb/003/004")));

        // a failure to list the devices, and one to open the device found, both come out as these words
        var cannotList = Assert.Throws<ChipSharpException>(() => programmer.Open(new FakeUsbHost().CannotList(), null));
        Assert.StartsWith("ChipSharp's own flasher for the ST-LINK talks to USB on Windows and Linux only.", cannotList.Message,
            StringComparison.Ordinal);
        Assert.IsType<UsbException>(cannotList.InnerException);
        Assert.StartsWith("Linux does not let you open the STM32 STLink",
            Assert.Throws<ChipSharpException>(() => programmer.Open(new FakeUsbHost().Refuse(StLink, UsbFailure.Access), null)).Message,
            StringComparison.Ordinal);
        Assert.Equal("SUBSYSTEM==\"usb\", ATTR{idVendor}==\"1a86\", ATTR{idProduct}==\"8010\", MODE=\"0660\", TAG+=\"uaccess\"",
            UsbProgrammer.UdevRule(new UsbId(0x1A86, 0x8010)));
    }

    /// <summary>Compares a request and its data, the data by its bytes.</summary>
    private sealed class DataComparer : IEqualityComparer<(UsbRequest Request, byte[] Data)>
    {
        public bool Equals((UsbRequest Request, byte[] Data) x, (UsbRequest Request, byte[] Data) y) =>
            x.Request == y.Request && x.Data.AsSpan().SequenceEqual(y.Data);

        public int GetHashCode((UsbRequest Request, byte[] Data) obj) => obj.Request.GetHashCode();
    }
}

internal static class LetExtensions
{
    /// <summary>The value <paramref name="map"/> makes of <paramref name="value"/>: for one-line checks of an exception's parts.</summary>
    public static TResult Let<T, TResult>(this T value, Func<T, TResult> map) => map(value);
}

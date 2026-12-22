using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.ArmV6M;

/// <summary>
/// The USB device of a program that has other classes beside the console's serial port (ChipSharp.Hardware's UsbKeyboard,
/// UsbMouse, UsbGamepad, UsbMidi, UsbDisk), on every chip whose console is its own USB port (<see cref="UsbCdcConsole"/>): one
/// composite device, the console's two interfaces first and unchanged, then the classes'. Its descriptors as bytes
/// (<see cref="Descriptors"/>) and the C files a build adds for it (<see cref="Sources"/>).
/// <para>
/// The HID function (Device Class Definition for HID 1.11, https://www.usb.org/sites/default/files/hid1_11.pdf) is one
/// interface with one interrupt IN endpoint, whatever it has of a keyboard, a mouse and a gamepad: each is a top-level
/// collection of the report descriptor with a report ID of its own (6.2.2.7, Report ID; 1 the keyboard, 2 the mouse, 3 the
/// gamepad), so that all three fit where a chip has one endpoint left. It is not a boot interface (4.2: subclass 0): a PC's
/// firmware set-up, which reads only boot keyboards, may not see it. Usages: HID Usage Tables 1.5
/// (https://www.usb.org/sites/default/files/hut1_5.pdf): Generic Desktop (4), Keyboard/Keypad (10), LED (11), Button (12).
/// </para>
/// <para>
/// The MIDI function (Device Class Definition for MIDI Devices 1.0, https://www.usb.org/sites/default/files/midi10.pdf) is
/// an AudioControl interface with no endpoint, which that class asks for, and a MIDIStreaming interface with a bulk
/// endpoint each way and one cable: what the PC sends comes in at an embedded MIDI IN jack and leaves at an external MIDI
/// OUT jack, and the other way round for what the program sends (its Appendix B is this device).
/// </para>
/// <para>
/// The drive (Mass Storage Class, Bulk-Only Transport 1.0, https://www.usb.org/sites/default/files/usbmassbulk_10.pdf) is
/// one interface of the SCSI transparent command set with a bulk endpoint each way (4.3, 4.4), one unit. The device has no
/// serial number, which 4.1.1 asks for: it would have to differ from board to board.
/// </para>
/// </summary>
public static class UsbClassDevice
{
    /// <summary>The C file with the classes' requests and endpoints, whatever they are (src/ChipSharp.Runtime.Shared).</summary>
    public const string ClassFileName = "chipsharp_usb_class.c";

    /// <summary>The C file with the HID function, and the header that says the program has it.</summary>
    public const string HidFileName = "chipsharp_usb_hid.c", HidHeaderFileName = "chipsharp_usb_hid.h";

    /// <summary>The C file with the MIDI function, and the header that says the program has it.</summary>
    public const string MidiFileName = "chipsharp_usb_midi.c", MidiHeaderFileName = "chipsharp_usb_midi.h";

    /// <summary>The C file with the drive, and the header that says the program has it.</summary>
    public const string DiskFileName = "chipsharp_usb_disk.c", DiskHeaderFileName = "chipsharp_usb_disk.h";

    /// <summary>The C file with the device's descriptors, which <see cref="DescriptorsFile"/> writes for a target.</summary>
    public const string DescriptorsFileName = "chipsharp_usb_class_descriptors.c";

    /// <summary>The report IDs of the HID function.</summary>
    public const byte KeyboardReport = 1, MouseReport = 2, GamepadReport = 3;

    /// <summary>
    /// The most bytes a packet of the HID endpoint has: the longest report, the keyboard's 9 with its ID, rounded up to a
    /// size every chip's USB memory has room for beside the console's (the STM32F103's has 176 bytes left).
    /// </summary>
    public const byte HidPacket = 16;

    /// <summary>
    /// The most bytes a packet of a MIDI endpoint has, four events: a size a full-speed bulk endpoint may have (USB 2.0
    /// 5.8.3: 8, 16, 32 or 64), which every chip's USB memory has room for beside the others'.
    /// </summary>
    public const byte MidiPacket = 16;

    /// <summary>The bytes of the drive's packets, the most a full-speed bulk endpoint has (USB 2.0 5.8.3).</summary>
    public const byte DiskPacket = 64;

    /// <summary>The files of the classes <paramref name="classes"/> on <paramref name="target"/>.</summary>
    /// <exception cref="ChipSharpException">The chip has too few endpoints for them.</exception>
    public static RuntimeSources Sources(TargetDescription target, UsbClassSet classes)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            Source(UsbClassRuntime.HeaderFileName),
            Source(ClassFileName),
            .. (classes & UsbClassSet.Hid) != 0 ? new[] { Source(HidHeaderFileName), Source(HidFileName) } : [],
            .. (classes & UsbClassSet.Midi) != 0 ? new[] { Source(MidiHeaderFileName), Source(MidiFileName) } : [],
            .. (classes & UsbClassSet.Disk) != 0 ? new[] { Source(DiskHeaderFileName), Source(DiskFileName) } : [],
            DescriptorsFile(target, classes),
        ]);
    }

    /// <summary>
    /// The composite device of <paramref name="classes"/> on <paramref name="target"/>: the console's descriptors
    /// (<see cref="UsbCdcConsole.Descriptors"/>) with the classes' interfaces after them, in the order HID, MIDI, drive,
    /// on the endpoints of <see cref="UsbClassRuntime.Layout"/>. The device's release number (bcdDevice, USB 2.0 Table 9-8)
    /// is 1.00 and the classes' bits (1.01 a keyboard, 1.31 all five), so that a PC that keeps what it knows of a device by
    /// its numbers sees another one when the program's classes change.
    /// </summary>
    /// <exception cref="ChipSharpException">The chip has too few endpoints for them.</exception>
    public static UsbClassDescriptors Descriptors(TargetDescription target, UsbClassSet classes)
    {
        ArgumentNullException.ThrowIfNull(target);
        var layout = UsbClassRuntime.Layout(target, classes) ?? throw new ChipSharpException(
            $"Target '{target.Name}' has too few USB endpoints for the classes {classes} beside its console.");
        var console = UsbCdcConsole.Descriptors(target);
        var configuration = new List<byte>(console.Configuration);
        byte next = configuration[4]; // bNumInterfaces: the console's 2
        byte hidInterface = None;
        byte[] report = [], hid = [];
        if ((classes & UsbClassSet.Hid) != 0)
        {
            hidInterface = next++;
            report = Report(classes);
            hid =
            [
                9, 0x21, 0x11, 0x01, 0,                         // HID (6.2.1): release 1.11, no country
                1, 0x22, (byte)report.Length, (byte)(report.Length >> 8), // one class descriptor, the report's
            ];
            configuration.AddRange(
            [
                9, 4, hidInterface, 0, 1, 0x03, 0x00, 0x00, 0,  // the interface (USB 2.0 9.6.5): HID, no boot protocol
                .. hid,
                7, 5, (byte)(0x80 | layout.HidIn), 0x03, HidPacket, 0, 4, // interrupt IN, every 4 ms
            ]);
        }

        if ((classes & UsbClassSet.Midi) != 0)
        {
            configuration.AddRange(Midi(next, layout.MidiIn, layout.MidiOut));
            next += 2;
        }

        byte diskInterface = None;
        if ((classes & UsbClassSet.Disk) != 0)
        {
            diskInterface = next++;
            configuration.AddRange(
            [
                9, 4, diskInterface, 0, 2, 0x08, 0x06, 0x50, 0, // the interface: Mass Storage, SCSI, Bulk-Only
                7, 5, (byte)(0x80 | layout.DiskIn), Bulk, DiskPacket, 0, 0,
                7, 5, (byte)layout.DiskOut, Bulk, DiskPacket, 0, 0,
            ]);
        }

        configuration[2] = (byte)configuration.Count;
        configuration[3] = (byte)(configuration.Count >> 8);
        configuration[4] = next;
        var device = (byte[])console.Device.Clone();
        var release = (int)classes;
        device[12] = (byte)(release / 10 << 4 | release % 10);
        byte[] endpoints =
        [
            (byte)layout.HidIn, 0, Interrupt, HidPacket,
            (byte)layout.MidiIn, (byte)layout.MidiOut, Bulk, MidiPacket,
            (byte)layout.DiskIn, (byte)layout.DiskOut, Bulk, DiskPacket,
        ];
        return new UsbClassDescriptors(device, [.. configuration], report, hid, endpoints, [hidInterface, None, diskInterface],
            (byte)(classes & UsbClassSet.Hid));
    }

    /// <summary>An interface number the device does not have: the function is not there.</summary>
    public const byte None = 0xff;

    // USB 2.0 Table 9-13, bmAttributes' transfer type
    private const byte Bulk = 2, Interrupt = 3;

    /// <summary>
    /// The MIDI function's descriptors, its two interfaces from <paramref name="control"/> on (MIDI 1.0 section 6, and its
    /// Appendix B, whose jacks and numbers these are; that example's wTotalLength, 0041h, counts the endpoints' descriptors
    /// too, which 6.1.2.1 leaves out: 37 here).
    /// </summary>
    private static byte[] Midi(byte control, int input, int output) =>
    [
        8, 0x0b, control, 2, 0x01, 0x01, 0x00, 0,       // interface association (the IAD ECN): an Audio function of two
        9, 4, control, 0, 0, 0x01, 0x01, 0x00, 0,       // the interface: Audio, AudioControl, no endpoint
        9, 0x24, 0x01, 0x00, 0x01, 9, 0, 1, (byte)(control + 1), // its header: Audio 1.0, 9 bytes in all, one streaming one
        9, 4, (byte)(control + 1), 0, 2, 0x01, 0x03, 0x00, 0, // the interface: Audio, MIDIStreaming, two endpoints
        7, 0x24, 0x01, 0x00, 0x01, 7 + 6 + 6 + 9 + 9, 0, // its header (6.1.2.1): MIDIStreaming 1.0, the jacks' bytes with it
        6, 0x24, 0x02, 0x01, 1, 0,                      // jack 1 (6.1.2.2): embedded MIDI IN, what the PC sends
        6, 0x24, 0x02, 0x02, 2, 0,                      // jack 2: external MIDI IN, what the program sends
        9, 0x24, 0x03, 0x01, 3, 1, 2, 1, 0,             // jack 3 (6.1.2.3): embedded MIDI OUT, fed by jack 2
        9, 0x24, 0x03, 0x02, 4, 1, 1, 1, 0,             // jack 4: external MIDI OUT, fed by jack 1
        9, 5, (byte)output, Bulk, MidiPacket, 0, 0, 0, 0, // bulk OUT (6.2.1: 9 bytes, with bRefresh and bSynchAddress)
        5, 0x25, 0x01, 1, 1,                            // (6.2.2) to jack 1
        9, 5, (byte)(0x80 | input), Bulk, MidiPacket, 0, 0, 0, 0, // bulk IN
        5, 0x25, 0x01, 1, 3,                            // from jack 3
    ];

    /// <summary>
    /// The report descriptor (HID 1.11 6.2.2) of the keyboard, the mouse and the gamepad <paramref name="classes"/> has,
    /// each a top-level collection with its report ID: the keyboard as HID 1.11's E.6 (its keys up to F24), the mouse as
    /// E.10 with five buttons, movements of 16 bits and a wheel, the gamepad 16 buttons, two sticks and a hat switch.
    /// </summary>
    private static byte[] Report(UsbClassSet classes)
    {
        var report = new List<byte>();
        if (classes.HasFlag(UsbClassSet.Keyboard))
        {
            report.AddRange(
            [
                0x05, 0x01, 0x09, 0x06, 0xa1, 0x01,             // Generic Desktop: Keyboard; application collection
                0x85, KeyboardReport,
                0x05, 0x07, 0x19, 0xe0, 0x29, 0xe7,             // Keyboard/Keypad: Left Control to Right GUI
                0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x08, 0x81, 0x02, // 8 bits, input: the modifiers
                0x95, 0x01, 0x75, 0x08, 0x81, 0x01,             // a byte, constant
                0x05, 0x08, 0x19, 0x01, 0x29, 0x05,             // LED: Num Lock to Kana
                0x95, 0x05, 0x75, 0x01, 0x91, 0x02,             // 5 bits, output: the lights
                0x95, 0x01, 0x75, 0x03, 0x91, 0x01,             // 3 bits, constant
                0x05, 0x07, 0x19, 0x00, 0x29, 0x73,             // Keyboard/Keypad: none to F24
                0x15, 0x00, 0x25, 0x73, 0x95, 0x06, 0x75, 0x08, 0x81, 0x00, // 6 bytes, input, array: the keys held
                0xc0,
            ]);
        }

        if (classes.HasFlag(UsbClassSet.Mouse))
        {
            report.AddRange(
            [
                0x05, 0x01, 0x09, 0x02, 0xa1, 0x01,             // Generic Desktop: Mouse; application collection
                0x85, MouseReport,
                0x09, 0x01, 0xa1, 0x00,                         // Pointer; physical collection
                0x05, 0x09, 0x19, 0x01, 0x29, 0x05,             // Button: 1 to 5
                0x15, 0x00, 0x25, 0x01, 0x95, 0x05, 0x75, 0x01, 0x81, 0x02, // 5 bits, input
                0x95, 0x01, 0x75, 0x03, 0x81, 0x01,             // 3 bits, constant
                0x05, 0x01, 0x09, 0x30, 0x09, 0x31,             // Generic Desktop: X, Y
                0x16, 0x01, 0x80, 0x26, 0xff, 0x7f,             // -32767 to 32767
                0x75, 0x10, 0x95, 0x02, 0x81, 0x06,             // 2 of 16 bits, input, relative
                0x09, 0x38, 0x15, 0x81, 0x25, 0x7f,             // Wheel: -127 to 127
                0x75, 0x08, 0x95, 0x01, 0x81, 0x06,             // a byte, input, relative
                0xc0, 0xc0,
            ]);
        }

        if (classes.HasFlag(UsbClassSet.Gamepad))
        {
            report.AddRange(
            [
                0x05, 0x01, 0x09, 0x05, 0xa1, 0x01,             // Generic Desktop: Gamepad; application collection
                0x85, GamepadReport,
                0x05, 0x09, 0x19, 0x01, 0x29, 0x10,             // Button: 1 to 16
                0x15, 0x00, 0x25, 0x01, 0x95, 0x10, 0x75, 0x01, 0x81, 0x02, // 16 bits, input
                0x05, 0x01, 0x09, 0x30, 0x09, 0x31, 0x09, 0x32, 0x09, 0x35, // Generic Desktop: X, Y, Z, Rz
                0x15, 0x81, 0x25, 0x7f, 0x75, 0x08, 0x95, 0x04, 0x81, 0x02, // 4 bytes, input: -127 to 127
                0x09, 0x39, 0x15, 0x01, 0x25, 0x08,             // Hat Switch: 1 to 8, clockwise from up; 0 is its null state
                0x35, 0x00, 0x46, 0x3b, 0x01, 0x65, 0x14,       // 0 to 315 degrees (6.2.2.7, Unit: English rotation)
                0x75, 0x04, 0x95, 0x01, 0x81, 0x42,             // 4 bits, input, with a null state
                0x65, 0x00, 0x75, 0x04, 0x95, 0x01, 0x81, 0x01, // 4 bits, constant
                0xc0,
            ]);
        }

        return [.. report];
    }

    /// <summary>
    /// <see cref="DescriptorsFileName"/> for <paramref name="target"/>: its <see cref="Descriptors"/> as the C arrays the
    /// shared USB code reads (const: in flash), include-free like every chipsharp_*.c file.
    /// </summary>
    public static GeneratedFile DescriptorsFile(TargetDescription target, UsbClassSet classes)
    {
        var usb = Descriptors(target, classes);
        var text = new StringBuilder()
            .Append("// The USB device of target '").Append(target.Name).Append("' with ").Append(classes)
            .Append(" beside its console:\n// written by the runtime (UsbClassDevice.DescriptorsFile), for chipsharp_usb_class.c ")
            .Append("and the controller's driver.\n// Its ids are the console's (chipsharp_usb_descriptors.c says whether they ")
            .Append("may be used on a product).\n\n");
        UsbCdcConsole.Array(text, "chipsharp_usb_class_device", usb.Device);
        UsbCdcConsole.Array(text, "chipsharp_usb_class_configuration", usb.Configuration);
        text.Append("// for each of HID, MIDI, the drive: its IN endpoint, its OUT endpoint (0: none), the transfer type, a packet\n");
        UsbCdcConsole.Array(text, "chipsharp_usb_class_endpoints", usb.Endpoints);
        text.Append("// for each of them: its interface that takes requests (0xff: none)\n");
        UsbCdcConsole.Array(text, "chipsharp_usb_class_interfaces", usb.Interfaces);
        if (usb.Report.Length > 0)
        {
            UsbCdcConsole.Array(text, "chipsharp_usb_hid_descriptor", usb.Hid);
            UsbCdcConsole.Array(text, "chipsharp_usb_hid_report", usb.Report);
            text.Append("// the reports it has: 1 the keyboard's, 2 the mouse's, 4 the gamepad's\n");
            UsbCdcConsole.Array(text, "chipsharp_usb_hid_reports", [usb.Reports]);
        }

        return new GeneratedFile(DescriptorsFileName, text.ToString());
    }

    private static GeneratedFile Source(string fileName) =>
        new(fileName, EmbeddedText.Read(typeof(UsbClassDevice), fileName));
}

/// <summary>The descriptors of a device with classes beside the console (<see cref="UsbClassDevice.Descriptors"/>).</summary>
/// <param name="Device">The device descriptor, 18 bytes.</param>
/// <param name="Configuration">The configuration descriptor with every interface and endpoint, the console's first.</param>
/// <param name="Report">The HID report descriptor; empty without a HID function.</param>
/// <param name="Hid">The HID descriptor, as the configuration has it; empty without a HID function.</param>
/// <param name="Endpoints">For HID, MIDI and the drive, 4 bytes each: the IN endpoint, the OUT endpoint, the type, the packet.</param>
/// <param name="Interfaces">For HID, MIDI and the drive: the interface that takes requests; 0xff for none.</param>
/// <param name="Reports">The HID function's reports, as <see cref="UsbClassSet"/>'s bits.</param>
public sealed record UsbClassDescriptors(byte[] Device, byte[] Configuration, byte[] Report, byte[] Hid, byte[] Endpoints,
    byte[] Interfaces, byte Reports);

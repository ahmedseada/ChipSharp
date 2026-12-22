using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.StLink;
using ChipSharp.Flasher.Usb;

namespace ChipSharp.Flasher.CmsisDap;

/// <summary>An endpoint of a USB interface, as its descriptor gives it (USB 2.0, 9.6.6).</summary>
/// <param name="Address">bEndpointAddress: its number in bits 3-0, bit 7 set for IN.</param>
/// <param name="Attributes">bmAttributes: the transfer type in bits 1-0 (2 bulk, 3 interrupt).</param>
/// <param name="MaxPacketSize">wMaxPacketSize's bits 10-0.</param>
internal sealed record UsbEndpointInfo(int Address, int Attributes, int MaxPacketSize)
{
    public bool IsIn => (Address & 0x80) != 0;

    public bool IsBulk => (Attributes & 3) == 2;

    public int Number => Address & 15;
}

/// <summary>An interface of a USB device's configuration, as its descriptor gives it (USB 2.0, 9.6.5), its alternate setting 0.</summary>
/// <param name="Number">bInterfaceNumber.</param>
/// <param name="Class">bInterfaceClass: 0xFF vendor-specific (a CMSIS-DAP v2 interface), 3 HID (a CMSIS-DAP v1 one).</param>
/// <param name="SubClass">bInterfaceSubClass.</param>
/// <param name="NameIndex">iInterface: the string descriptor that names it, 0 for none.</param>
/// <param name="Endpoints">Its endpoints, in the descriptor's order.</param>
internal sealed record UsbInterfaceInfo(int Number, int Class, int SubClass, int NameIndex, IReadOnlyList<UsbEndpointInfo> Endpoints)
{
    /// <summary>What its string descriptor says ("CMSIS-DAP v2 Interface"); null when it has none, or it was not read.</summary>
    public string? Name { get; init; }
}

/// <summary>
/// How the flasher "cmsis-dap" finds a probe's CMSIS-DAP v2 interface and opens it. A probe is a composite USB device (a
/// Raspberry Pi Debug Probe: the CMSIS-DAP v2 interface 0, a USB serial port on 1 and 2; a DAPLink: a drive, a serial
/// port, CMSIS-DAP v1 over HID and, in later firmware, v2), and which interface is CMSIS-DAP v2 is in its configuration
/// descriptor: ChipSharp opens the probe on an interface it can claim (on Linux the first no kernel driver has, a
/// vendor-specific one; on Windows the first with WinUSB), reads the descriptor and the interfaces' names with
/// GET_DESCRIPTOR (USB 2.0, 9.4.3), and opens it again on the CMSIS-DAP v2 interface when that is another.
/// <para>
/// The CMSIS-DAP v2 interface is the one CMSIS-DAP's documentation describes (arm-software.github.io/CMSIS-DAP, "CMSIS-DAP
/// Firmware": "Configuring USB peripheral", the product string, or a composite device's interface string, contains
/// "CMSIS-DAP"; "Communication via USB bulk endpoints", class 0xFF, subclass 0, protocol 0, the endpoints bulk OUT for
/// commands, bulk IN for responses and an optional bulk IN for SWO, in that order, WinUSB installed through Microsoft OS
/// descriptors). pyOCD (pyusb_v2_backend.py, Apache-2.0) and probe-rs (probe-rs/src/probe/cmsisdap/tools.rs, MIT or
/// Apache-2.0) match it the same way; a WCH-LinkE in its ARM mode, whose interface has no name, is taken by its USB id,
/// as probe-rs does. An interface of class HID whose name (or the product's) says CMSIS-DAP is CMSIS-DAP v1, which this
/// flasher does not speak (a DAPLink's, as OpenOCD's doc/usb_adapters/cmsis_dap/0d28_0204_nxp_daplink.txt dump shows it).
/// </para>
/// </summary>
internal static class CmsisDapUsb
{
    /// <summary>GET_DESCRIPTOR (USB 2.0, Table 9-4), and the descriptor types asked for (Table 9-5).</summary>
    internal const byte GetDescriptor = 6;

    internal const int ConfigurationType = 2, StringType = 3, InterfaceType = 4, EndpointType = 5;

    internal const int VendorClass = 0xFF, HidClass = 3;

    /// <summary>A WCH-LinkE in its RISC-V mode, and in its ARM (CMSIS-DAP) mode, whose CMSIS-DAP interface has no name.</summary>
    internal static readonly UsbId WchLinkRiscv = new(0x1a86, 0x8010), WchLinkDap = new(0x1a86, 0x8012);

    /// <summary>How to switch a WCH-LinkE to its ARM mode, for messages (wlink's mode-switch command, ch32-rs/wlink).</summary>
    internal const string ModeSwitch = "wlink mode-switch --dap, or WCH-LinkUtility's mode setting";

    /// <summary>
    /// The Raspberry Pi Debug Probe (and debugprobe on a Pico), and the oldest of its firmware (bcdDevice) whose CMSIS-DAP
    /// v2 is used: 2.2.0, as probe-rs's denylist has it (tools.rs, reject_probe_by_version).
    /// </summary>
    internal static readonly UsbId DebugProbe = new(0x2e8a, 0x000c);

    internal const int OldestDebugProbe = 0x0220;

    internal const int DeviceType = 1;

    /// <summary>How long a control transfer may take.</summary>
    private const int TimeoutMilliseconds = 1000;

    /// <summary>
    /// The probe to use, opened on its CMSIS-DAP v2 interface, and that interface's endpoints. Fails with a
    /// <see cref="ChipSharpException"/> that says why and what to do: no probe (and a WCH-LinkE in its RISC-V mode, or an
    /// ST-LINK, when one is there), several, one that cannot be opened (<see cref="UsbProgrammer.Open"/>), one with
    /// CMSIS-DAP v1 only, one with no CMSIS-DAP interface.
    /// </summary>
    public static (IUsbLink Link, DapEndpoints Endpoints) Open(IUsbHost host, string? port, UsbProgrammer programmer)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(programmer);
        port = string.IsNullOrWhiteSpace(port) ? null : port.Trim();

        List<UsbFound> all;
        try
        {
            all = [.. programmer.Ids.SelectMany(host.Find)];
        }
        catch (UsbException)
        {
            throw Refusal(host, port, programmer);
        }

        if (all.Count == 0)
        {
            throw Missing(host, programmer) ?? Refusal(host, port, programmer);
        }

        var named = port is null ? all : [.. all.Where(device => Answers(device, port))];
        var devices = named.Where(device => device.Interface is null).ToList();
        if (devices.Count != 1)
        {
            // none with that serial number, or several: the programmer's message says which there are
            throw Refusal(host, port, programmer);
        }

        var device = devices[0];
        var nodes = named.Where(node => node.Interface is not null && node.Id == device.Id && node.SerialNumber == device.SerialNumber)
            .OrderBy(node => node.Interface).ToList();

        // what messages call it: what it calls itself, or (a Windows composite device, which Windows calls "USB Composite
        // Device", or one that says nothing) the programmer's name
        var it = Name(nodes.Count > 0 ? device with { Product = null } : device, programmer.Name);
        int first;
        if (nodes.Count > 0)
        {
            // Windows: a composite device's interfaces, each with its driver; CMSIS-DAP v2's has WinUSB (its MS OS descriptors ask for it)
            var winUsb = nodes.FirstOrDefault(node => string.Equals(node.Driver, "WinUSB", StringComparison.OrdinalIgnoreCase)
                && node.Path.Length > 0);
            first = winUsb?.Interface ?? throw new ChipSharpException(NoWinUsb(it, nodes));
        }
        else
        {
            // Linux: the first interface no kernel driver has (CMSIS-DAP v2's has none); a whole device on Windows: 0
            first = Enumerable.Range(0, 32).First(number => !device.InterfaceDrivers.ContainsKey(number));
        }

        IUsbLink link;
        try
        {
            link = (programmer with { Interface = first }).Open(host, port);
        }
        catch (ChipSharpException e) when (nodes.Count == 0 && device.InterfaceDrivers.Count > 0
                                               && e.InnerException is UsbException { Failure: UsbFailure.Other })
        {
            // the interface after the last a driver has is not there: every interface has a kernel driver
            throw new ChipSharpException(NoFreeInterface(it, device.InterfaceDrivers), e);
        }

        IReadOnlyList<UsbInterfaceInfo> interfaces;
        int release;
        try
        {
            release = Release(link);
            interfaces = Interfaces(link);
        }
        catch (UsbException e)
        {
            link.Dispose();
            throw new ChipSharpException($"The {it} did not give its USB descriptors ({e.Message}): unplug it, plug it in " +
                $"again and flash again; if it goes on, flash with --flasher {programmer.Fallback}.", e);
        }

        if (device.Id == DebugProbe && release < OldestDebugProbe)
        {
            link.Dispose();
            throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                $"The {it} runs debugprobe {release >> 8:x}.{(release >> 4) & 15:x}.{release & 15:x}, older than 2.2.0, whose " +
                $"CMSIS-DAP v2 probe-rs refuses too: update it from Raspberry Pi's debugprobe releases " +
                $"(https://github.com/raspberrypi/debugprobe/releases: hold its BOOTSEL button as it is plugged in, and copy the " +
                $".uf2 for it onto the drive that appears), then flash again."));
        }

        if (V2(interfaces, device.Id) is not { } v2)
        {
            link.Dispose();
            throw new ChipSharpException(V1(interfaces, device.Product) is { } v1
                ? V1Only(it, string.Create(CultureInfo.InvariantCulture, $"its interface {v1.Number}"))
                : $"The {it} has the USB ids of a CMSIS-DAP probe, but none of its interfaces is a CMSIS-DAP one: flash " +
                  $"with --flasher {programmer.Fallback}.");
        }

        if (v2.Number != first)
        {
            link.Dispose();
            link = (programmer with { Interface = v2.Number }).Open(host, port);
        }

        return (link, new DapEndpoints(v2.Number, v2.Endpoints[0].Number, v2.Endpoints[1].Number,
            Math.Max(8, v2.Endpoints[0].MaxPacketSize), Math.Max(8, v2.Endpoints[1].MaxPacketSize)));
    }

    /// <summary>The device's release (bcdDevice, bytes 12 and 13 of its device descriptor: USB 2.0, 9.6.1), its firmware's version on most probes.</summary>
    internal static int Release(IUsbLink link)
    {
        Span<byte> descriptor = stackalloc byte[18];
        return link.ControlIn(UsbRequest.StandardIn(GetDescriptor, DeviceType << 8), descriptor, TimeoutMilliseconds) >= 14
            ? descriptor[12] | descriptor[13] << 8
            : throw new UsbException(UsbFailure.Other, "its device descriptor was cut short");
    }

    /// <summary>
    /// The interfaces of the device's configuration (GET_DESCRIPTOR of configuration 0: its first 9 bytes for its total
    /// length, then all of it), with the names of those that may be CMSIS-DAP ones (vendor-specific or HID) read from their
    /// string descriptors in the device's first language.
    /// </summary>
    internal static IReadOnlyList<UsbInterfaceInfo> Interfaces(IUsbLink link)
    {
        Span<byte> head = stackalloc byte[9];
        var request = UsbRequest.StandardIn(GetDescriptor, ConfigurationType << 8);
        if (link.ControlIn(request, head, TimeoutMilliseconds) < 4)
        {
            throw new UsbException(UsbFailure.Other, "its configuration descriptor was cut short");
        }

        var total = Math.Clamp(head[2] | head[3] << 8, 9, 4096);
        var configuration = new byte[total];
        var count = link.ControlIn(request, configuration, TimeoutMilliseconds);
        var interfaces = Parse(configuration.AsSpan(0, count));
        ushort? language = null;
        return [.. interfaces.Select(entry =>
        {
            if (entry.NameIndex == 0 || entry.Class is not (VendorClass or HidClass))
            {
                return entry;
            }

            language ??= Language(link);
            return entry with { Name = Text(link, entry.NameIndex, language.Value) };
        })];
    }

    /// <summary>The interfaces (alternate setting 0) of a configuration descriptor and all that follows it, with their endpoints.</summary>
    internal static IReadOnlyList<UsbInterfaceInfo> Parse(ReadOnlySpan<byte> configuration)
    {
        var interfaces = new List<UsbInterfaceInfo>();
        List<UsbEndpointInfo>? endpoints = null;
        for (var at = 0; at + 2 <= configuration.Length;)
        {
            int length = configuration[at];
            if (length < 2 || at + length > configuration.Length)
            {
                break;
            }

            var descriptor = configuration.Slice(at, length);
            if (descriptor[1] == InterfaceType && length >= 9)
            {
                endpoints = descriptor[3] == 0 ? [] : null;
                if (endpoints is not null)
                {
                    interfaces.Add(new UsbInterfaceInfo(descriptor[2], descriptor[5], descriptor[6], descriptor[8], endpoints));
                }
            }
            else if (descriptor[1] == EndpointType && length >= 7)
            {
                endpoints?.Add(new UsbEndpointInfo(descriptor[2], descriptor[3], (descriptor[4] | descriptor[5] << 8) & 0x7FF));
            }

            at += length;
        }

        return interfaces;
    }

    /// <summary>
    /// The CMSIS-DAP v2 interface among <paramref name="interfaces"/>: vendor-specific, subclass 0, its first endpoint
    /// bulk OUT and its second bulk IN, and named CMSIS-DAP (or, on a WCH-LinkE in its ARM mode, with no name); null for none.
    /// </summary>
    internal static UsbInterfaceInfo? V2(IReadOnlyList<UsbInterfaceInfo> interfaces, UsbId id) => interfaces.FirstOrDefault(entry =>
        entry.Class == VendorClass && entry.SubClass == 0 && entry.Endpoints.Count is 2 or 3
        && entry.Endpoints[0] is { IsBulk: true, IsIn: false } && entry.Endpoints[1] is { IsBulk: true, IsIn: true }
        && (SaysCmsisDap(entry.Name) || (string.IsNullOrEmpty(entry.Name) && id == WchLinkDap)));

    /// <summary>A CMSIS-DAP v1 interface: HID, named CMSIS-DAP (or with no name, on a product named so); null for none.</summary>
    internal static UsbInterfaceInfo? V1(IReadOnlyList<UsbInterfaceInfo> interfaces, string? product) => interfaces.FirstOrDefault(entry =>
        entry.Class == HidClass && (SaysCmsisDap(entry.Name) || (string.IsNullOrEmpty(entry.Name) && SaysCmsisDap(product))));

    private static bool SaysCmsisDap(string? name) => name is not null
        && (name.Contains("CMSIS-DAP", StringComparison.OrdinalIgnoreCase) || name.Contains("CMSIS_DAP", StringComparison.OrdinalIgnoreCase));

    /// <summary>The device's first language (string descriptor 0's first id); US English when it gives none.</summary>
    private static ushort Language(IUsbLink link)
    {
        Span<byte> buffer = stackalloc byte[255];
        try
        {
            var count = link.ControlIn(UsbRequest.StandardIn(GetDescriptor, StringType << 8), buffer, TimeoutMilliseconds);
            return count >= 4 ? (ushort)(buffer[2] | buffer[3] << 8) : (ushort)0x0409;
        }
        catch (UsbException e) when (e.Failure is UsbFailure.Stall or UsbFailure.Other)
        {
            return 0x0409;
        }
    }

    /// <summary>String descriptor <paramref name="index"/> (UTF-16LE after its 2-byte header); null when the device refuses it.</summary>
    private static string? Text(IUsbLink link, int index, ushort language)
    {
        Span<byte> buffer = stackalloc byte[255];
        int count;
        try
        {
            count = link.ControlIn(UsbRequest.StandardIn(GetDescriptor, (ushort)(StringType << 8 | index), language), buffer,
                TimeoutMilliseconds);
        }
        catch (UsbException e) when (e.Failure is UsbFailure.Stall or UsbFailure.Other)
        {
            return null;
        }

        var length = Math.Min(count, buffer[0]) & ~1;
        return length <= 2 ? null : Encoding.Unicode.GetString(buffer[2..length]);
    }

    /// <summary>True when <paramref name="port"/> (--port) names the device: its serial number, or its path.</summary>
    private static bool Answers(UsbFound device, string port) =>
        string.Equals(device.SerialNumber, port, StringComparison.OrdinalIgnoreCase) || string.Equals(device.Path, port, StringComparison.Ordinal);

    /// <summary>
    /// When no probe is plugged in, what is there instead: a WCH-LinkE in its RISC-V mode (how to switch it), or an ST-LINK
    /// (the flasher "stlink"); null for neither, when the programmer's own message says what to do.
    /// </summary>
    private static ChipSharpException? Missing(IUsbHost host, UsbProgrammer programmer)
    {
        try
        {
            if (host.Find(WchLinkRiscv) is [var riscv, ..])
            {
                return new ChipSharpException($"The {Name(riscv, "WCH-LinkE")} is a WCH-LinkE in its RISC-V mode, in which it is " +
                    $"no CMSIS-DAP probe: switch it to its ARM mode ({ModeSwitch}), then flash again.");
            }

            if (StLinkFlasher.Programmer.Find(host) is [var stLink, ..])
            {
                return new ChipSharpException($"No {programmer.Name} is plugged in, but an ST-LINK is ({Name(stLink, "ST-LINK")}): " +
                    $"flash through it with --flasher {StLinkFlasher.FlasherName}, or plug in a {programmer.Name} " +
                    $"({programmer.IdList}).");
            }
        }
        catch (UsbException)
        {
            // the programmer's own message says why this computer's USB cannot be listed
        }

        return null;
    }

    /// <summary>
    /// The failure <see cref="UsbProgrammer.Open"/> gives (none plugged in, several, none with that serial number, this
    /// computer's USB not listed); a device it opens after all is closed, and the open said to have failed.
    /// </summary>
    private static ChipSharpException Refusal(IUsbHost host, string? port, UsbProgrammer programmer)
    {
        try
        {
            using var link = programmer.Open(host, port);
            return new ChipSharpException($"The {link.Device} could not be opened as a {programmer.Name}: unplug it, plug it in " +
                $"again and flash again; if it goes on, flash with --flasher {programmer.Fallback}.");
        }
        catch (ChipSharpException e)
        {
            return e;
        }
    }

    /// <summary>The message for a probe with CMSIS-DAP v1 only (USB HID), which this flasher does not speak.</summary>
    internal static string V1Only(string device, string where) =>
        $"The {device} speaks CMSIS-DAP v1 only (through USB HID, on {where}), and ChipSharp's own CMSIS-DAP client speaks " +
        "CMSIS-DAP v2 (through USB bulk endpoints): flash with --flasher probe-rs, which speaks both, or update the probe's " +
        "firmware to one with CMSIS-DAP v2.";

    /// <summary>Linux: every interface of the device has a kernel driver, and CMSIS-DAP v2's would have none.</summary>
    private static string NoFreeInterface(string device, IReadOnlyDictionary<int, string> interfaceDrivers)
    {
        var drivers = string.Join(", ", interfaceDrivers.OrderBy(entry => entry.Key)
            .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Value} on interface {entry.Key}")));
        return interfaceDrivers.FirstOrDefault(entry => entry.Value == "usbhid") is { Value: not null } hid
            ? V1Only(device, string.Create(CultureInfo.InvariantCulture, $"its interface {hid.Key}, which Linux's usbhid driver has"))
            : $"The {device} has no interface ChipSharp can open: Linux's drivers have every one ({drivers}), and a CMSIS-DAP " +
              "v2 interface has none. Flash with --flasher probe-rs.";
    }

    /// <summary>Windows: none of the device's interfaces has WinUSB, which ChipSharp talks to a CMSIS-DAP v2 interface through.</summary>
    private static string NoWinUsb(string device, IReadOnlyList<UsbFound> nodes)
    {
        var drivers = string.Join(", ", nodes.Select(node => string.Create(CultureInfo.InvariantCulture,
            $"interface {node.Interface}: {node.Driver ?? "no driver"}")));
        return $"The {device} has no interface with WinUSB ({drivers}), through which ChipSharp talks to a probe's " +
            "CMSIS-DAP v2 interface. A probe with CMSIS-DAP v1 only (USB HID) is flashed with --flasher probe-rs; a CMSIS-DAP " +
            "v2 interface with another driver (Windows gives most probes WinUSB by itself) needs WinUSB, which Zadig installs " +
            "(https://zadig.akeo.ie: Options > List All Devices, the probe's CMSIS-DAP v2 interface, WinUSB, Install Driver).";
    }

    /// <summary>A device as messages name it: what it calls itself, or <paramref name="name"/> when it says nothing.</summary>
    private static string Name(UsbFound device, string name) =>
        device.Product is null ? device.ToString().Replace("a USB device (", $"{name} (", StringComparison.Ordinal) : device.ToString();
}

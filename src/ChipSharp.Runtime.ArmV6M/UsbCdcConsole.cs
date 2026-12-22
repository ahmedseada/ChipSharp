using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;

namespace ChipSharp.Runtime.ArmV6M;

/// <summary>
/// What the runtimes whose console is their chip's own USB port share (as they share <see cref="EmbeddedText"/>): the
/// USB device the console is, a CDC ACM serial port ("USB Serial Device" on Windows 10 and 11, usbser.sys, no driver to
/// install), as bytes (<see cref="Descriptors"/>), from the target's "usb" settings; and the target's choice of console
/// port (<see cref="ConsolePort"/>). The ATmega32U4's runtime writes the descriptors into its board header
/// (atmega32u4_usb.c); the RP2040's and the RP2350's into <see cref="DescriptorsFileName"/>, for chipsharp_usb_cdc.c, and
/// so do the STM32F411's and the STM32H743's, whose USB controller is Synopsys' DWC2 core
/// (<see cref="Dwc2ControllerFileName"/>).
/// </summary>
public static class UsbCdcConsole
{
    /// <summary>The target setting that says where the console is: <see cref="OnUart0"/> or <see cref="OnUsb"/>.</summary>
    public const string ConsolePortSetting = "consolePort";

    /// <summary>The console on UART0 (the RP2040's and RP2350's default: GPIO 0 TX, GPIO 1 RX, 115200 baud).</summary>
    public const string OnUart0 = "uart0";

    /// <summary>The console on the chip's own USB port, a CDC ACM serial port.</summary>
    public const string OnUsb = "usb";

    /// <summary>The C file with the descriptors, which <see cref="DescriptorsFile"/> writes for a target.</summary>
    public const string DescriptorsFileName = "chipsharp_usb_descriptors.c";

    /// <summary>The C file with the CDC ACM function, the same on every chip (src/ChipSharp.Runtime.Shared).</summary>
    public const string CdcFileName = "chipsharp_usb_cdc.c";

    /// <summary>The C file with the RP2040's and RP2350's USB controller (USBCTRL), shared by both (src/ChipSharp.Runtime.Shared).</summary>
    public const string Rp2ControllerFileName = "chipsharp_rp2_usb.c";

    /// <summary>
    /// The C file with the driver of Synopsys' DWC2 USB OTG core in device mode, the STM32F411's OTG_FS and the STM32H743's
    /// OTG2, shared by both (src/ChipSharp.Runtime.Shared).
    /// </summary>
    public const string Dwc2ControllerFileName = "chipsharp_dwc2_usb.c";

    /// <summary>pid.codes' test vendor id, 0x1209, and its Test PID, 0x0001: "reserved for use in private testing".</summary>
    public const int TestVendorId = 0x1209, TestProductId = 0x0001;

    /// <summary>
    /// Where <paramref name="target"/> puts the console: its <see cref="ConsolePortSetting"/>, <see cref="OnUart0"/>
    /// when it does not say; <paramref name="chip"/> and <paramref name="uart0"/> are for the message of a wrong one.
    /// </summary>
    /// <exception cref="ChipSharpException">The setting is neither "uart0" nor "usb".</exception>
    public static string ConsolePort(TargetDescription target, string chip, string uart0)
    {
        ArgumentNullException.ThrowIfNull(target);
        var port = target.Setting(ConsolePortSetting) ?? OnUart0;
        return port is OnUart0 or OnUsb
            ? port
            : throw new ChipSharpException($"Target '{target.Name}': '{ConsolePortSetting}' is \"{port}\"; the {chip}'s " +
                $"console is on \"{OnUart0}\" ({uart0}) or \"{OnUsb}\" (the chip's own USB port, a CDC serial port).");
    }

    /// <summary>
    /// The USB device the console is, as bytes (USB 2.0 chapter 9.6, CDC 1.1 chapter 5): Arduino's CDC function
    /// (ArduinoCore-avr's USBCore.cpp and CDC.cpp: USB_DeviceDescriptorIAD and _cdcInterface), with the target's ids and
    /// names ("usb.vid", "usb.pid", "usb.manufacturer", "usb.product"), no serial number string, and the configuration's
    /// attributes bus-powered without remote wake-up (0x80: the runtime has none; Arduino's says 0xA0), 500 mA.
    /// </summary>
    /// <exception cref="ChipSharpException">An id that is not 16 bits, or a name that is empty, not printable ASCII or too long.</exception>
    public static UsbDescriptorSet Descriptors(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var vendor = UsbId(target, "usb.vid");
        var product = UsbId(target, "usb.pid");
        byte[] device =
        [
            18, 1,                      // bLength, bDescriptorType DEVICE
            0x00, 0x02,                 // bcdUSB 2.00 (Arduino's USB_VERSION)
            0xef, 0x02, 0x01,           // class, subclass, protocol: an interface association (Arduino's, with CDC on)
            64,                         // bMaxPacketSize0
            (byte)vendor, (byte)(vendor >> 8), (byte)product, (byte)(product >> 8),
            0x00, 0x01,                 // bcdDevice 1.00
            1, 2, 0,                    // iManufacturer, iProduct, iSerialNumber (none)
            1,                          // bNumConfigurations
        ];
        byte[] functions =
        [
            8, 11, 0, 2, 0x02, 0x02, 0x00, 0,       // the interface association: interfaces 0-1, CDC ACM (D_IAD)
            9, 4, 0, 0, 1, 0x02, 0x02, 0x00, 0,     // interface 0: communications, ACM, 1 endpoint
            5, 0x24, 0x00, 0x10, 0x01,              // header functional descriptor: CDC 1.10
            5, 0x24, 0x01, 0x01, 0x01,              // call management: bmCapabilities 1, data interface 1 (Arduino's)
            4, 0x24, 0x02, 0x06,                    // ACM: line coding and serial state, send break
            5, 0x24, 0x06, 0x00, 0x01,              // union: interface 0 controls interface 1
            7, 5, 0x81, 0x03, 0x10, 0x00, 0x40,     // endpoint 1 IN, interrupt, 16 bytes, every 64 ms
            9, 4, 1, 0, 2, 0x0a, 0x00, 0x00, 0,     // interface 1: data, 2 endpoints
            7, 5, 0x02, 0x02, 0x40, 0x00, 0x00,     // endpoint 2 OUT, bulk, 64 bytes
            7, 5, 0x83, 0x02, 0x40, 0x00, 0x00,     // endpoint 3 IN, bulk, 64 bytes
        ];
        var total = 9 + functions.Length;
        byte[] configuration =
        [
            9, 2, (byte)total, (byte)(total >> 8),  // bLength, CONFIGURATION, wTotalLength
            2, 1, 0,                                // bNumInterfaces, bConfigurationValue, iConfiguration
            0x80, 250,                              // bmAttributes: bus-powered; bMaxPower: 500 mA (in 2 mA)
            .. functions,
        ];
        return new UsbDescriptorSet(vendor, product, device, configuration, [4, 3, 0x09, 0x04],
            UsbString(target, "usb.manufacturer"), UsbString(target, "usb.product"));
    }

    /// <summary>
    /// <see cref="DescriptorsFileName"/> for <paramref name="target"/>: its <see cref="Descriptors"/> as the C arrays
    /// chipsharp_usb_cdc.c answers GET_DESCRIPTOR with (const: in flash), include-free like every chipsharp_*.c file.
    /// </summary>
    public static GeneratedFile DescriptorsFile(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var usb = Descriptors(target);
        var text = new StringBuilder()
            .Append("// The USB descriptors of the console of target '").Append(target.Name)
            .Append("', from its \"usb\" settings: written by the runtime (UsbCdcConsole.DescriptorsFile), for chipsharp_usb_cdc.c.\n")
            .Append("// USB ").Append(usb.VendorId.ToString("x4", CultureInfo.InvariantCulture)).Append(':')
            .Append(usb.ProductId.ToString("x4", CultureInfo.InvariantCulture))
            .Append(usb.VendorId == TestVendorId && usb.ProductId == TestProductId
                ? ": pid.codes' Test PID, for testing only (pid.codes/1209/0001: \"MUST NOT be used on any device that will " +
                  "be redistributed, sold, or manufactured\")\n\n"
                : "\n\n");
        Array(text, "chipsharp_usb_device", usb.Device);
        Array(text, "chipsharp_usb_configuration", usb.Configuration);
        Array(text, "chipsharp_usb_languages", usb.Languages);
        Array(text, "chipsharp_usb_manufacturer", usb.Manufacturer);
        Array(text, "chipsharp_usb_product", usb.Product);
        return new GeneratedFile(DescriptorsFileName, text.ToString());
    }

    /// <summary>Appends <paramref name="bytes"/> to <paramref name="text"/> as the C array <paramref name="name"/>.</summary>
    internal static void Array(StringBuilder text, string name, byte[] bytes)
    {
        text.Append("const unsigned char ").Append(name).Append('[')
            .Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append("] = {");
        for (var i = 0; i < bytes.Length; i++)
        {
            text.Append(i % 16 == 0 ? "\n    " : " ").Append("0x").Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture))
                .Append(',');
        }

        text.Append("\n};\n");
    }

    private static int UsbId(TargetDescription target, string key)
    {
        var text = target.Setting(key);
        return text is { Length: > 2 } && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
            && id is >= 0 and <= 0xffff
            ? id
            : throw new ChipSharpException($"Target '{target.Name}': \"{key}\" must be a USB id of 16 bits in hex, e.g. " +
                $"\"0x1209\", not {(text is null ? "none" : $"'{text}'")}.");
    }

    /// <summary>A string descriptor: its length, STRING (3), the text as UTF-16, little-endian.</summary>
    private static byte[] UsbString(TargetDescription target, string key)
    {
        var text = target.Setting(key);
        if (text is not { Length: > 0 and <= 126 } || !text.All(c => c is >= ' ' and <= '~'))
        {
            throw new ChipSharpException($"Target '{target.Name}': \"{key}\" must be a name of 1 to 126 printable ASCII " +
                $"characters, not {(text is null ? "none" : $"'{text}'")}.");
        }

        return [(byte)(2 + 2 * text.Length), 3, .. text.SelectMany(c => new[] { (byte)c, (byte)0 })];
    }
}

/// <summary>The USB descriptors of the console's device (<see cref="UsbCdcConsole.Descriptors"/>).</summary>
/// <param name="VendorId">idVendor.</param>
/// <param name="ProductId">idProduct.</param>
/// <param name="Device">The device descriptor, 18 bytes.</param>
/// <param name="Configuration">The configuration descriptor with its interfaces and endpoints, 75 bytes.</param>
/// <param name="Languages">String descriptor 0: the languages, US English (0x0409).</param>
/// <param name="Manufacturer">String descriptor 1.</param>
/// <param name="Product">String descriptor 2.</param>
public sealed record UsbDescriptorSet(int VendorId, int ProductId, byte[] Device, byte[] Configuration, byte[] Languages,
    byte[] Manufacturer, byte[] Product);

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.Avr;

namespace ChipSharp.Runtime.Atmega32u4;

/// <summary>
/// The runtime of Microchip ATmega32U4 programs (target "atmega32u4" and its boards, e.g. "promicro", the Pro Micro, 5 V
/// and 16 MHz): the AVR runtime (<see cref="AvrRuntime"/>: reset handler, vector table, math helpers, float in software,
/// failures, the stops) plus what this chip needs, at 16 MHz. Not yet tried on a real board.
/// <list type="bullet">
/// <item><see cref="SourceFileName"/>: chip start-up (the watchdog off, Timer1, the clock, the USB port) and the runtime
/// functions programs call: pins by the Leonardo's numbers (0-23 and 30), delays, the clock, registers; where the console
/// and the failure messages go: the USB console.</item>
/// <item><see cref="UsbFileName"/>: the USB device controller as the console, a CDC serial port (Console.Write,
/// Console.Read), and the reset into the bootloader when the PC opens it at 1200 baud and closes it, as the Arduino
/// Leonardo's; its descriptors are <see cref="UsbDescriptors"/>, in the board header.</item>
/// <item><see cref="ConsoleFileName"/> and <see cref="FloatTextFileName"/>, shared with the other runtimes.</item>
/// <item><see cref="UartFileName"/>: USART1 as ChipSharp.Hardware.Uart's port 0 (TX D1, RX D0), free of the console, as
/// the ESP32-C5's UART0 is beside its USB console.</item>
/// <item><see cref="I2cFileName"/>, <see cref="SpiFileName"/>, <see cref="AdcFileName"/> and <see cref="PwmFileName"/>:
/// the TWI on D2 and D3, SPI on D15, D16 and D14, the analog inputs (ADC0-ADC13 by pin) and the PWM outputs (D3, D11 on
/// Timer0, D5 on Timer3, D9 on Timer1's compare A), with <see cref="FailuresFileName"/>, the messages of their
/// mistakes.</item>
/// <item><see cref="BoardHeaderFileName"/>, which the runtime writes for the target (<see cref="BoardHeader"/>): the
/// board's name, analog inputs and PWM pins for the messages, and the USB descriptors.</item>
/// <item><see cref="InterruptsFileName"/> and <see cref="EventsFileName"/>: the interrupts of the events of
/// <c>[Interrupt]</c> methods.</item>
/// </list>
/// Native only: no live loader (<c>ILiveLoaderRuntime</c>) and no interpreter's VM settings in the chip's file.
/// </summary>
public sealed class Atmega32u4Runtime : IArchRuntime
{
    /// <summary>The C file with the chip's start-up and runtime functions.</summary>
    public const string SourceFileName = "atmega32u4_runtime.c";

    /// <summary>The C file with the USB console and the 1200-baud reset into the bootloader.</summary>
    public const string UsbFileName = "atmega32u4_usb.c";

    /// <summary>The C file with Console.Write and Console.WriteLine, which write through <see cref="SourceFileName"/>.</summary>
    public const string ConsoleFileName = "chipsharp_console.c";

    /// <summary>The C file that writes floats and doubles as .NET does, for Console.Write and Console.WriteLine.</summary>
    public const string FloatTextFileName = "chipsharp_float_text.c";

    /// <summary>The C file with USART1 as a serial port (Uart's port 0).</summary>
    public const string UartFileName = "atmega32u4_uart.c";

    /// <summary>The C file with the I2C bus (the TWI) as ChipSharp.Hardware.I2c's bus 0.</summary>
    public const string I2cFileName = "atmega32u4_i2c.c";

    /// <summary>The C file with the SPI controller as ChipSharp.Hardware.Spi's bus 0.</summary>
    public const string SpiFileName = "atmega32u4_spi.c";

    /// <summary>The C file with the analog inputs (Adc).</summary>
    public const string AdcFileName = "atmega32u4_adc.c";

    /// <summary>The C file with the PWM outputs (Pwm).</summary>
    public const string PwmFileName = "atmega32u4_pwm.c";

    /// <summary>The C file with the messages the peripherals' functions stop a program with.</summary>
    public const string FailuresFileName = "atmega32u4_failures.c";

    /// <summary>The assembly file with the entries of the interrupts the runtime's events use.</summary>
    public const string InterruptsFileName = "atmega32u4_interrupts.S";

    /// <summary>The C file with the pin and timer events of <c>[Interrupt]</c> methods.</summary>
    public const string EventsFileName = "atmega32u4_events.c";

    /// <summary>The header the runtime writes for the target (<see cref="BoardHeader"/>).</summary>
    public const string BoardHeaderFileName = "atmega32u4_board.h";

    /// <summary>
    /// The pins with an analog input, by the Leonardo's numbers, and their ADC channel (MUX5:0; datasheet Table 24-4,
    /// pins_arduino.h's analog_pin_to_channel_PGM): D4 ADC8, D6 ADC10, D8 ADC11, D9 ADC12, D10 ADC13, D12 ADC9, A0-A5
    /// (18-23) ADC7, ADC6, ADC5, ADC4, ADC1, ADC0. <see cref="AdcFileName"/> has the same table.
    /// </summary>
    public static IReadOnlyDictionary<int, int> AnalogChannels { get; } = new Dictionary<int, int>
    {
        [4] = 0x20, [6] = 0x22, [8] = 0x23, [9] = 0x24, [10] = 0x25, [12] = 0x21,
        [18] = 0x07, [19] = 0x06, [20] = 0x05, [21] = 0x04, [22] = 0x01, [23] = 0x00,
    };

    /// <summary>The pins with a PWM output the runtime makes: D3, D11 (Timer0), D5 (Timer3), D9 (Timer1's compare A).</summary>
    public static IReadOnlyList<int> PwmPins { get; } = [3, 5, 9, 11];

    private readonly AvrRuntime _avr = new();

    public string Name => "atmega32u4";

    /// <summary>
    /// The AVR start-up and helpers, the chip's own start-up and runtime functions, the USB console, the console output,
    /// the serial port, the buses, analog inputs and PWM outputs (which the linker leaves out of a program that does not
    /// use them; the USB console is in every program, as the PC resets the chip through it).
    /// </summary>
    public RuntimeSources Startup(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new RuntimeSources(
        [
            .. _avr.Startup(target).Files,
            new GeneratedFile(BoardHeaderFileName, BoardHeader(target)),
            Source(SourceFileName),
            Source(UsbFileName),
            Source(ConsoleFileName),
            Source(FloatTextFileName),
            Source(UartFileName),
            Source(I2cFileName),
            Source(SpiFileName),
            Source(AdcFileName),
            Source(PwmFileName),
            Source(FailuresFileName),
        ]);
    }

    /// <summary>
    /// The AVR vector table (43 entries on this chip), the entries of the interrupts the events use
    /// (<see cref="InterruptsFileName"/>) and the events (<see cref="EventsFileName"/>); the clock's overflow and the
    /// USB port's interrupts are C handlers in <see cref="SourceFileName"/> and <see cref="UsbFileName"/>.
    /// </summary>
    public RuntimeSources InterruptEntry(TargetDescription target) =>
        new([.. _avr.InterruptEntry(target).Files, Source(InterruptsFileName), Source(EventsFileName)]);

    public RuntimeSources Atomics(TargetDescription target) => _avr.Atomics(target);

    /// <summary>
    /// <see cref="BoardHeaderFileName"/> for <paramref name="target"/>: the board's name ("boardName": "the Pro Micro"; a
    /// target without one is named by its own name), its analog inputs ("pinFunctions.adc", as a mask of pins and as the
    /// messages name them, by "pinNames") and PWM pins ("pinFunctions.pwm"), and the USB descriptors
    /// (<see cref="UsbDescriptors"/>), which only <see cref="UsbFileName"/> asks for.
    /// </summary>
    /// <exception cref="ChipSharpException">An analog input or PWM pin the chip does not have, or USB settings that are not valid.</exception>
    public static string BoardHeader(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var analog = PinList(target, "adc", AnalogChannels.Keys, "analog input");
        var pwm = PinList(target, "pwm", PwmPins, "PWM output");
        var board = target.Setting("boardName") is { Length: > 0 } boardName
            ? "the " + boardName
            : $"the target '{target.Name}'";
        var usb = UsbDescriptors(target);
        var text = new StringBuilder()
            .Append("// atmega32u4 board: written by the atmega32u4 runtime for target '").Append(target.Name)
            .Append("', from its \"boardName\", \"pinFunctions.adc\", \"pinFunctions.pwm\", \"pinNames\" and \"usb\".\n\n")
            .Append("#ifndef ATMEGA32U4_BOARD_H\n#define ATMEGA32U4_BOARD_H\n\n")
            .Append("// the board, as the messages name it: \"on the Pro Micro it is pin 1 (D1)\"\n")
            .Append("#define ATMEGA32U4_BOARD ").Append(CString(board)).Append('\n')
            .Append("// the board's analog inputs, a bit each by pin number, and how the messages name them\n")
            .Append("#define ATMEGA32U4_ANALOG_MASK ").Append(Mask(analog)).Append('\n')
            .Append("#define ATMEGA32U4_ANALOG_PINS ").Append(CString(Names(target, analog))).Append('\n')
            .Append("// the board's PWM pins, the same way\n")
            .Append("#define ATMEGA32U4_PWM_MASK ").Append(Mask(pwm)).Append('\n')
            .Append("#define ATMEGA32U4_PWM_PINS ").Append(CString(Names(target, pwm))).Append("\n\n")
            .Append("#endif\n\n")
            .Append("// The USB descriptors (Atmega32u4Runtime.UsbDescriptors): only atmega32u4_usb.c asks for them\n")
            .Append("#if defined(ATMEGA32U4_USB_DESCRIPTORS) && !defined(ATMEGA32U4_USB_DESCRIPTORS_H)\n")
            .Append("#define ATMEGA32U4_USB_DESCRIPTORS_H\n\n")
            .Append("// USB ").Append(usb.VendorId.ToString("x4", CultureInfo.InvariantCulture)).Append(':')
            .Append(usb.ProductId.ToString("x4", CultureInfo.InvariantCulture))
            .Append(usb.VendorId == TestVendorId && usb.ProductId == TestProductId
                ? ": pid.codes' Test PID, for testing only (pid.codes/1209/0001: \"MUST NOT be used on any device that " +
                  "will be redistributed, sold, or manufactured\")\n"
                : "\n");
        Array(text, "usb_device_descriptor", usb.Device);
        Array(text, "usb_configuration_descriptor", usb.Configuration);
        Array(text, "usb_string_languages", usb.Languages);
        Array(text, "usb_string_manufacturer", usb.Manufacturer);
        Array(text, "usb_string_product", usb.Product);
        return text.Append("\n#endif\n").ToString();
    }

    /// <summary>pid.codes' test vendor id, 0x1209, and its Test PID, 0x0001: "reserved for use in private testing".</summary>
    public const int TestVendorId = 0x1209, TestProductId = 0x0001;

    /// <summary>
    /// The USB device the console is, as bytes (USB 2.0 chapter 9.6, CDC 1.1 chapter 5): Arduino's CDC function
    /// (ArduinoCore-avr's USBCore.cpp and CDC.cpp: USB_DeviceDescriptorIAD and _cdcInterface), with the target's ids and
    /// names ("usb.vid", "usb.pid", "usb.manufacturer", "usb.product"), no serial number string, and the configuration's
    /// attributes bus-powered without remote wake-up (0x80: the runtime has none; Arduino's says 0xA0), 500 mA.
    /// </summary>
    /// <exception cref="ChipSharpException">An id that is not 16 bits, or a name that is empty, not printable ASCII or too long.</exception>
    public static UsbDescriptorSet UsbDescriptors(TargetDescription target)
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

    /// <summary>The target's pins for a peripheral ("pinFunctions.adc", ...), each one the runtime has.</summary>
    private static List<int> PinList(TargetDescription target, string key, IEnumerable<int> possible, string what)
    {
        var allowed = possible.ToHashSet();
        var pins = target.Settings["pinFunctions"]?[key] is JsonArray list
            && list.All(pin => pin is JsonValue value && value.TryGetValue(out int _))
            ? list.Select(pin => pin!.GetValue<int>()).ToList()
            : [];
        var wrong = pins.Where(pin => !allowed.Contains(pin)).ToList();
        return wrong.Count == 0
            ? [.. pins.Distinct().Order()]
            : throw new ChipSharpException($"Target '{target.Name}': the atmega32u4 runtime has no {what} on " +
                $"{string.Join(", ", wrong)} (\"pinFunctions.{key}\"): its {what}s are pins " +
                $"{string.Join(", ", allowed.Order())}.");
    }

    /// <summary>The pins as a C mask, a bit each: "0x003c0750ul".</summary>
    private static string Mask(IEnumerable<int> pins) =>
        "0x" + pins.Aggregate(0u, (mask, pin) => mask | 1u << pin).ToString("x8", CultureInfo.InvariantCulture) + "ul";

    /// <summary>
    /// The pins as the messages name them, by the target's "pinNames", a run of three or more as one, "and" before the
    /// last: "pins 4 (D4), 6 (D6), 8 to 10 (D8 to D10) and 18 to 21 (A0 to A3)"; "none" for none.
    /// </summary>
    public static string Names(TargetDescription target, IReadOnlyList<int> pins)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(pins);
        var names = target.Settings["pinNames"] as JsonArray;
        string Name(int pin) =>
            names is not null && pin < names.Count && names[pin] is JsonValue value && value.TryGetValue(out string? name)
                && name.Length > 0 ? name : $"D{pin}";
        string Number(int pin) => pin.ToString(CultureInfo.InvariantCulture);
        var parts = new List<string>();
        for (var i = 0; i < pins.Count;)
        {
            var end = i;
            while (end + 1 < pins.Count && pins[end + 1] == pins[end] + 1)
            {
                end++;
            }

            parts.AddRange(end - i >= 2
                ? [$"{Number(pins[i])} to {Number(pins[end])} ({Name(pins[i])} to {Name(pins[end])})"]
                : pins.Skip(i).Take(end - i + 1).Select(pin => $"{Number(pin)} ({Name(pin)})"));
            i = end + 1;
        }

        return parts.Count switch
        {
            0 => "none",
            1 when pins.Count == 1 => "pin " + parts[0],
            1 => "pins " + parts[0],
            _ => $"pins {string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }

    /// <summary>A C array in flash, in a section of its own: <c>static const __flash u8 name[n] = { ... };</c>.</summary>
    private static void Array(StringBuilder text, string name, byte[] bytes)
    {
        text.Append("static const __flash unsigned char ").Append(name).Append('[')
            .Append(bytes.Length.ToString(CultureInfo.InvariantCulture))
            .Append("] __attribute__((section(\".progmem.data.chipsharp_").Append(name).Append("\"))) = {");
        for (var i = 0; i < bytes.Length; i++)
        {
            text.Append(i % 16 == 0 ? "\n    " : " ").Append("0x").Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture))
                .Append(',');
        }

        text.Append("\n};\n");
    }

    /// <summary><paramref name="text"/> as a C string literal: its quotes and backslashes escaped.</summary>
    private static string CString(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>One of this runtime's files by name, e.g. <see cref="UsbFileName"/>.</summary>
    public static GeneratedFile Source(string fileName) =>
        new(fileName, EmbeddedText.Read(typeof(Atmega32u4Runtime), fileName));
}

/// <summary>The USB descriptors of the console's device (<see cref="Atmega32u4Runtime.UsbDescriptors"/>).</summary>
/// <param name="VendorId">idVendor.</param>
/// <param name="ProductId">idProduct.</param>
/// <param name="Device">The device descriptor, 18 bytes.</param>
/// <param name="Configuration">The configuration descriptor with its interfaces and endpoints, 75 bytes.</param>
/// <param name="Languages">String descriptor 0: the languages, US English (0x0409).</param>
/// <param name="Manufacturer">String descriptor 1.</param>
/// <param name="Product">String descriptor 2.</param>
public sealed record UsbDescriptorSet(int VendorId, int ProductId, byte[] Device, byte[] Configuration, byte[] Languages,
    byte[] Manufacturer, byte[] Product);

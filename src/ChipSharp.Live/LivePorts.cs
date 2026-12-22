using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Avrdude;
using ChipSharp.Flasher.Esptool;
using ChipSharp.Flasher.Shared;
using ChipSharp.Flasher.WchLink;

namespace ChipSharp.Live;

/// <summary>
/// Which of this computer's serial ports a board's console is on, as the board's flasher finds it: the Uno's (avrdude)
/// as <see cref="ArduinoPorts"/>, an ESP32-C5's (esptool) as <see cref="EspPorts"/>, by the board's ports
/// (<see cref="EspBoard.For(TargetDescription)"/>), a CH32V003's (wch-link, ChipSharp's own client of the WCH-LinkE; wlink,
/// minichlink) the WCH-LinkE's own (<see cref="WchLinks.ConsolePorts"/>); a board whose console is a UART on its pins (the Pico's UART0
/// on GPIO 0 and 1, the STM8S103's UART1 on PD5 and PD6) the one USB-to-UART adapter or debug probe plugged in.
/// </summary>
public static class LivePorts
{
    /// <summary>
    /// The USB ids of the adapters a console UART is wired to: the Raspberry Pi Debug Probe and Picoprobe (and a Pico's own
    /// USB serial port), WCH's CH340, CH341, CH343 and CH9102, Silicon Labs' CP210x, FTDI's FT232R, FT2232, FT232H and
    /// FT231X, Prolific's PL2303.
    /// </summary>
    private static readonly (int Vendor, int Product)[] Adapters =
    [
        (0x2e8a, 0x000c), (0x2e8a, 0x0004), (0x2e8a, 0x000a), (0x1a86, 0x7523), (0x1a86, 0x5523), (0x1a86, 0x55d3),
        (0x1a86, 0x55d4), (0x10c4, 0xea60), (0x0403, 0x6001), (0x0403, 0x6010), (0x0403, 0x6014), (0x0403, 0x6015),
        (0x067b, 0x2303),
    ];

    /// <summary>The port of <paramref name="target"/>'s console among <paramref name="ports"/>; else an error that says what to do.</summary>
    public static string Choose(TargetDescription target, IReadOnlyList<SerialPortInfo> ports)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ports);

        switch (target.Flasher)
        {
            case "avrdude" or "avr-serial":
                return ArduinoPorts.Choose(ports);
            case "esptool" or "esp-rom":
                return EspPorts.Choose(ports, EspBoard.For(target));
            case "wch-link" or "wlink" or "minichlink":
                var links = WchLinks.ConsolePorts(ports);
                if (links.Count == 1)
                {
                    return links[0].Name;
                }

                if (links.Count > 1)
                {
                    throw new ChipSharpException(string.Create(CultureInfo.InvariantCulture,
                        $"{links.Count} WCH-LinkEs' serial ports are there: {string.Join(", ", links)}. Say which is the " +
                        $"board's with --port, e.g. --port {links[0].Name}."));
                }

                break;
        }

        var adapters = ports.Where(port => port.VendorId is { } v && Adapters.Contains((v, port.ProductId ?? -1))).ToList();
        if (adapters.Count == 1)
        {
            return adapters[0].Name;
        }

        var wiring = Wiring(target);
        throw new ChipSharpException(adapters.Count > 1
            ? string.Create(CultureInfo.InvariantCulture,
                $"{adapters.Count} serial ports look like the board's console: {string.Join(", ", adapters)}. Say which " +
                $"with --port, e.g. --port {adapters[0].Name}.")
            : ports.Count == 0
                ? $"No serial port was found: {wiring}, plug it in, or give its port with --port (e.g. --port {SerialPorts.Example})."
                : $"None of the serial ports looks like the board's console ({string.Join(", ", ports)}): {wiring}, or give " +
                  $"its port with --port, e.g. --port {ports[^1].Name}.");
    }

    /// <summary>Where the board's console is, and what to plug in to reach it.</summary>
    public static string Wiring(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var chain = target.InheritanceChain;
        bool Is(string name) => chain.Contains(name, StringComparer.OrdinalIgnoreCase);
        return Is("rp2040")
            ? "the Pico's console is UART0, GPIO 0 (TX) and GPIO 1 (RX): wire a USB-to-UART adapter or a Raspberry Pi Debug " +
              "Probe's UART to them (its RX to GPIO 0, its TX to GPIO 1, GND to GND)"
            : Is("stm8s103f3")
                ? "the STM8S103's console is UART1, PD5 (TX) and PD6 (RX): wire a USB-to-UART adapter to them (its RX to " +
                  "PD5, its TX to PD6, GND to GND)"
                : Is("ch32v003")
                    ? $"the CH32V003's console is USART1, PD5 (TX) and PD6 (RX): wire the WCH-LinkE's RX to PD5 and its TX to PD6 ({WchLinks.Wiring})"
                    : "plug in the board's USB-to-UART adapter";
    }
}

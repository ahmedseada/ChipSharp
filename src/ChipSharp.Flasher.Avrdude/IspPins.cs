using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.Avrdude;

/// <summary>
/// The pins of a chip's ISP lines on its package, from its target's "isp" (the DIP-8 ATtiny85's, attiny85.json; the
/// DIP-28 ATmega328P's, atmega328p-bare.json): what a failed ISP flash tells to wire to the programmer, an Uno running
/// ArduinoISP (<see cref="Uno"/>) or a USBASP's 10-pin header (<see cref="Usbasp"/>).
/// </summary>
/// <param name="Reset">The chip's RESET, held low while the programmer writes.</param>
/// <param name="Mosi">MOSI, the programmer's data to the chip.</param>
/// <param name="Miso">MISO, the chip's data to the programmer.</param>
/// <param name="Sck">SCK, the programmer's clock.</param>
/// <param name="Vcc">The chip's supply pins (AVCC too on an ATmega).</param>
/// <param name="Gnd">The chip's ground pins.</param>
public sealed record IspPins(int Reset, int Mosi, int Miso, int Sck, IReadOnlyList<int> Vcc, IReadOnlyList<int> Gnd)
{
    /// <summary>The pins <paramref name="target"/>'s "isp" gives, or null when it gives none.</summary>
    /// <exception cref="ChipSharpException">"isp" is there, but not pin numbers.</exception>
    public static IspPins? Read(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings["isp"] is not JsonObject isp)
        {
            return null;
        }

        ChipSharpException Wrong() => new($"Target '{target.Name}': \"isp\" gives the ISP lines' pins on the chip's " +
            "package, e.g. { \"reset\": 1, \"mosi\": 5, \"miso\": 6, \"sck\": 7, \"vcc\": [8], \"gnd\": [4] } (the DIP-8 " +
            "ATtiny85's).");
        int Pin(JsonNode? node) => node is JsonValue value && value.TryGetValue(out int pin) && pin > 0 ? pin : throw Wrong();
        List<int> Pins(JsonNode? node) => node is JsonArray { Count: > 0 } list ? [.. list.Select(Pin)] : throw Wrong();
        return new IspPins(Pin(isp["reset"]), Pin(isp["mosi"]), Pin(isp["miso"]), Pin(isp["sck"]), Pins(isp["vcc"]),
            Pins(isp["gnd"]));
    }

    /// <summary>
    /// How to wire the chip to an Arduino Uno running ArduinoISP (the sketch's RESET on D10, SPI on D11, D12, D13): "the
    /// Uno's D10 to the chip's RESET, pin 1; D11 to MOSI, pin 5; D12 to MISO, pin 6; D13 to SCK, pin 7; 5 V to pin 8,
    /// GND to pin 4".
    /// </summary>
    public string Uno =>
        $"the Uno's D10 to the chip's RESET, pin {Number(Reset)}; D11 to MOSI, pin {Number(Mosi)}; D12 to MISO, pin " +
        $"{Number(Miso)}; D13 to SCK, pin {Number(Sck)}; 5 V to {Pins(Vcc)}, GND to {Pins(Gnd)}";

    /// <summary>
    /// How to wire the chip to a USBASP's 10-pin ISP header (Thomas Fischl's USBasp schematic, circuit/USBasp.sch of
    /// usbasp.2011-05-28: 1 MOSI, 2 the target's VCC, 5 RST, 7 SCK, 9 MISO, 8 and 10 GND): "the USBASP's pin 5 (RST) to
    /// the chip's RESET, pin 1; ...".
    /// </summary>
    public string Usbasp =>
        $"the USBASP's pin 5 (RST) to the chip's RESET, pin {Number(Reset)}; its pin 1 (MOSI) to MOSI, pin {Number(Mosi)}; " +
        $"pin 9 (MISO) to MISO, pin {Number(Miso)}; pin 7 (SCK) to SCK, pin {Number(Sck)}; pin 10 (GND) to {Pins(Gnd)}; " +
        $"pin 2 (VCC) to {Pins(Vcc)}";

    private static string Number(int pin) => pin.ToString(CultureInfo.InvariantCulture);

    /// <summary>"pin 8", "pins 7 and 20".</summary>
    private static string Pins(IReadOnlyList<int> pins) => pins.Count == 1
        ? "pin " + Number(pins[0])
        : $"pins {string.Join(", ", pins.Take(pins.Count - 1).Select(Number))} and {Number(pins[^1])}";
}

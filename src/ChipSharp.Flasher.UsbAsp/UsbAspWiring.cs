using System.Globalization;
using System.Text.Json.Nodes;
using ChipSharp.Abstractions;

namespace ChipSharp.Flasher.UsbAsp;

/// <summary>
/// How a USBASP is wired to the chip, for messages: its ISP lines to the chip's pins of the same names, the pins on the
/// chip's package from the target's "isp" (the DIP-8 ATtiny85's in attiny85.json, the DIP-28 ATmega328P's in
/// atmega328p-bare.json), and where each line is on the USBASP's plugs: the 10-pin one of Thomas Fischl's schematic
/// (usbasp.2011-05-28, circuit/USBasp.sch: 1 MOSI, 2 VCC, 5 RST, 7 SCK, 9 MISO, 10 GND) and the 6-pin one of Atmel's
/// application note AVR910 ("In-System Programming", Atmel-0943F, Figure 1-2: 1 MISO, 2 VCC, 3 SCK, 4 MOSI, 5 RESET,
/// 6 GND).
/// </summary>
internal static class UsbAspWiring
{
    /// <summary>Where each line is on the USBASP's plugs.</summary>
    public const string Plugs = "on the USBASP's 10-pin plug MOSI is pin 1, VCC 2, RST 5, SCK 7, MISO 9, GND 10; on a 6-pin " +
        "one MISO is 1, VCC 2, SCK 3, MOSI 4, RST 5, GND 6";

    /// <summary>
    /// The wiring to <paramref name="target"/>'s chip: "MOSI to the chip's MOSI, pin 5; MISO to MISO, pin 6; ... (on the
    /// USBASP's 10-pin plug ...)"; by the lines' names alone when the target gives no "isp".
    /// </summary>
    public static string Of(TargetDescription target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Settings["isp"] is not JsonObject isp
            || Pin(isp["reset"]) is not { } reset || Pin(isp["mosi"]) is not { } mosi || Pin(isp["miso"]) is not { } miso
            || Pin(isp["sck"]) is not { } sck || Pins(isp["vcc"]) is not { } vcc || Pins(isp["gnd"]) is not { } gnd)
        {
            return "its MOSI, MISO, SCK, RST and GND to the chip's MOSI, MISO, SCK, RESET and GND, and its VCC to the chip's " +
                $"VCC when the USBASP powers the chip ({Plugs})";
        }

        return $"MOSI to the chip's MOSI, pin {Number(mosi)}; MISO to MISO, pin {Number(miso)}; SCK to SCK, pin " +
            $"{Number(sck)}; RST to RESET, pin {Number(reset)}; GND to {Pins(gnd)}; VCC to {Pins(vcc)} when the USBASP powers " +
            $"the chip ({Plugs})";
    }

    private static int? Pin(JsonNode? node) => node is JsonValue value && value.TryGetValue(out int pin) && pin > 0 ? pin : null;

    private static List<int>? Pins(JsonNode? node)
    {
        if (node is not JsonArray { Count: > 0 } list)
        {
            return null;
        }

        var pins = list.Select(Pin).ToList();
        return pins.All(pin => pin is not null) ? [.. pins.Select(pin => pin!.Value)] : null;
    }

    private static string Number(int pin) => pin.ToString(CultureInfo.InvariantCulture);

    /// <summary>"pin 8", "pins 7 and 20".</summary>
    private static string Pins(IReadOnlyList<int> pins) => pins.Count == 1
        ? "pin " + Number(pins[0])
        : $"pins {string.Join(", ", pins.Take(pins.Count - 1).Select(Number))} and {Number(pins[^1])}";
}

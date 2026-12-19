using System.Globalization;

namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of bit streams (see <see cref="BitstreamRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.Bitstream on a target that cannot time a pin bit by bit (no <c>"bitstream": true</c>
    /// in its file): "the target 'bluepill' has none".
    /// </summary>
    public static Unsupported NoBitstream(string target) => Rule(
        $"ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target '{target}' has none (no " +
        "\"bitstream\": true in its file)",
        "Build the program for a chip that has one: the RP2040's and the RP2350's PIO (-t pico, -t rp2350-zero), the " +
        "ESP32s' RMT (-t esp32-devkitc, -t esp32s3-devkitc, -t esp32c3-supermini, -t esp32c5-devkitc, " +
        "-t esp32c6-supermini), or an AVR's loop counted in cycles (-t uno, -t nano, -t promicro, -t attiny85, " +
        "-t digispark). For WS2812 LEDs, ChipSharp.Components' Ws2812 drives them through an SPI bus's TX instead, on the " +
        "chips whose SPI clock can draw their bits (docs/components/displays.md).");

    /// <summary>
    /// A call of ChipSharp.Hardware.Bitstream on a target whose clock its chip's bit streams are not made for (its
    /// "clockHz" outside the chip's "bitstream.clockHz": an AVR's loop at 1 MHz).
    /// </summary>
    public static Unsupported BitstreamClock(string target, long clock, long lowest, long highest) => Rule(
        $"ChipSharp.Hardware.Bitstream on the target '{target}' is a loop counted in the chip's clock cycles, made for " +
        $"{Megahertz(lowest)} to {Megahertz(highest)}, and the target runs at {Megahertz(clock)} (its \"clockHz\")",
        $"Run the chip at {Megahertz(lowest)} to {Megahertz(highest)} (a board file whose \"clockHz\" is one of them, as " +
        "-t attiny85's 8 MHz and -t digispark's 16.5 MHz), or build the program for a chip with a peripheral that times " +
        "the pin (docs/hardware/bitstream.md lists them).");

    /// <summary>A clock as the messages give it: "8 MHz", "16.5 MHz".</summary>
    private static string Megahertz(long hertz) => (hertz / 1e6).ToString("0.###", CultureInfo.InvariantCulture) + " MHz";
}

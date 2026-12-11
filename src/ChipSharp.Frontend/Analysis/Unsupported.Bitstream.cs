namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of bit streams (see <see cref="BitstreamRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.Bitstream on a target without hardware that times a pin by its own clock (no
    /// <c>"bitstream": true</c> in its file): "the target 'uno' has none".
    /// </summary>
    public static Unsupported NoBitstream(string target) => Rule(
        $"ChipSharp.Hardware.Bitstream needs a pin the chip times itself, and the target '{target}' has none (no " +
        "\"bitstream\": true in its file)",
        "Build the program for a chip that has one: the RP2040's and the RP2350's PIO (-t pico, -t rp2350-zero), or the " +
        "ESP32s' RMT (-t esp32-devkitc, -t esp32s3-devkitc, -t esp32c3-supermini, -t esp32c5-devkitc, " +
        "-t esp32c6-supermini). For WS2812 LEDs, ChipSharp.Components' Ws2812 drives them through an SPI bus's TX " +
        "instead, on the chips whose SPI clock can draw their bits (docs/components/displays.md).");
}

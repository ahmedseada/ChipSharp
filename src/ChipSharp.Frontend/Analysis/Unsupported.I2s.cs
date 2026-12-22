namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of I2S audio (see <see cref="I2sRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.I2s on a target without an I2S bus ChipSharp drives (no <c>"i2s"</c> among its
    /// capabilities): "the target 'uno' has none".
    /// </summary>
    public static Unsupported NoI2s(string target) => Rule(
        $"ChipSharp.Hardware.I2s needs an I2S bus, and the target '{target}' has none (no \"i2s\" in its file)",
        "Build the program for a chip that has one: the ESP32 and the ESP32-S3 (-t esp32-devkitc, -t esp32s3-devkitc, " +
        "-t esp32s3-n16r8) or the RP2040 and the RP2350 (-t pico, -t rp2350-zero). The nRF52840's I2S, the STM32F411's " +
        "and STM32H743's SPI/I2S and the ESP32-C3's, C5's and C6's I2S come later (docs/hardware/i2s.md).");

    /// <summary>
    /// I2s.Open with both data pins constant -1: a bus that neither receives nor sends.
    /// </summary>
    public static readonly Unsupported I2sWithoutData = Rule(
        "I2s.Open has no data pin: dataIn and dataOut are both -1",
        "Give the pin the bus receives on (a microphone's SD), the pin it sends on (an amplifier's DIN), or both; -1 is " +
        "for the one it does not use.");
}

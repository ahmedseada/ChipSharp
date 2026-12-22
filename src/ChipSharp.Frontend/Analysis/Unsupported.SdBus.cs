using ChipSharp.Abstractions;

namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of an SD bus (see <see cref="SdBusRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A use of ChipSharp.Hardware.SdBus, or of an SdCardSdio over it, on a target without an SD bus (no
    /// <c>"sdBus": true</c> in its file): "the target 'pico' has none". <paramref name="why"/>, the file's
    /// <c>"sdBus.why"</c>, says what to do on a board whose chip has one that the board cannot use; null for the others.
    /// </summary>
    public static Unsupported NoSdBus(string target, string? why) => Rule(
        $"ChipSharp.Hardware.SdBus (SdCardSdio's bus) needs a chip with an SD host controller on a board that leaves its " +
        $"pins free, and the target '{target}' has none (no \"sdBus\": true in its file)",
        why ?? "Build the program for a board that has one (docs/hardware/sd-bus.md lists them), or use the same card on an " +
        "SPI bus, on any board: ChipSharp.Components' SdCard, with Fat and ExFat over it as they are.");

    /// <summary>A pin of I2s.Open that the SD bus has, in a program that uses both, on a chip whose SD bus has no other pins.</summary>
    public static Unsupported I2sBesideSdBus(TargetDescription target, int pin, string role) => Rule(
        $"{PinNames.Of(target, pin)} (one of I2s.Open's pins) is {role} on the target '{target.Name}', and this program uses " +
        "the SD bus",
        "The SD bus has no other pins on this chip: give I2s.Open another one, or put the card on an SPI bus with SdCard.");
}

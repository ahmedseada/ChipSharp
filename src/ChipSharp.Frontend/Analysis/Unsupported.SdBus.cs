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
}

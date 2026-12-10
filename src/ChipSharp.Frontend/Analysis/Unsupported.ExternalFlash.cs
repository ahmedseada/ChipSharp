namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of an external flash (see <see cref="ExternalFlashRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.ExternalFlash on a target without a flash chip its microcontroller maps into memory
    /// (no <c>"externalFlash": true</c> in its file): "the target 'pico' has none".
    /// </summary>
    public static Unsupported NoExternalFlash(string target) => Rule(
        $"ChipSharp.Hardware.ExternalFlash needs a flash chip the board's microcontroller maps into memory, and the target " +
        $"'{target}' has none (no \"externalFlash\": true in its file)",
        "Build the program for a board that has one (the WeAct MiniSTM32H743, weact-h743). On any board, the chip's own " +
        "flash keeps data through ChipSharp.Hardware.Storage, and a flash on an SPI bus through ChipSharp.Components' W25q.");
}

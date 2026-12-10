namespace ChipSharp.Frontend.Analysis;

/// <summary>What a target does not have of storage (see <see cref="StorageRules"/>), in C# words.</summary>
internal sealed partial record Unsupported
{
    /// <summary>
    /// A call of ChipSharp.Hardware.Storage on a target without memory the program can keep data in (no
    /// <c>"storage": true</c> in its file): "the target 'pfs154-bare' has none".
    /// </summary>
    public static Unsupported NoStorage(string target) => Rule(
        $"ChipSharp.Hardware.Storage needs memory the program can keep data in without power, and the target '{target}' " +
        "has none (no \"storage\": true in its file)",
        "Build the program for a chip that has it: one that writes its own flash (the RP2040, the RP2350, the ESP32s, the " +
        "STM32s, the nRF52840, the CH32V003) or has a data EEPROM (the AVRs, the STM8S103). On any board, an EEPROM, " +
        "flash or SD card on a bus keeps data too: ChipSharp.Components' At24c, W25q and SdCard.");
}

namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' sd-card.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class SdCard : ISpiDevice
{
    public SdCard(string file, SimulatedChip chip, Action<string> report)
    {
    }

    public static string? ImageError(string file) => File.Exists(file) ? null : "cannot be read";

    public string Name => "SdCard";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

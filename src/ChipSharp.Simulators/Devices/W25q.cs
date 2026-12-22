namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' w25q.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class W25q : ISpiDevice
{
    public static IReadOnlyDictionary<string, int> Devices { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["w25q16"] = 0x15,
        ["w25q32"] = 0x16,
        ["w25q64"] = 0x17,
        ["w25q128"] = 0x18,
    };

    public W25q(int capacity, string? file, SimulatedChip chip, Action<string> report)
    {
    }

    public string Name => "W25q";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

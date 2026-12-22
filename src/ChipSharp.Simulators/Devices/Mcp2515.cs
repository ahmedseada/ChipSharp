namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' mcp2515.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class Mcp2515 : ISpiDevice
{
    public Mcp2515(object options, SimulatedChip chip, Action<string> report)
    {
    }

    public static object? ParseOptions(string? text) => text;

    public string Name => "Mcp2515";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

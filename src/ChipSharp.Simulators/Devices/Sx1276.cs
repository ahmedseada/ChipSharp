namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' sx1276.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class Sx1276 : ISpiDevice
{
    public Sx1276(object other, SimulatedChip chip, Action<string> report)
    {
    }

    public static object? ParseOther(string? text) => text;

    public string Name => "Sx1276";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

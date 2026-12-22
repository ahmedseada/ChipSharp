namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' pcd8544.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class Pcd8544 : ISpiDevice
{
    public Pcd8544((GpioPort Port, int Bit) dc, (GpioPort Port, int Bit)? reset, string? file, SimulatedChip chip, Action<string> report)
    {
    }

    public string Name => "Pcd8544";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

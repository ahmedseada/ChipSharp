namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' gc9a01.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class Gc9a01 : ISpiDevice
{
    public Gc9a01((GpioPort Port, int Bit) dc, (GpioPort Port, int Bit)? reset, string? file, SimulatedChip chip, Action<string> report)
    {
    }

    public string Name => "Gc9a01";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

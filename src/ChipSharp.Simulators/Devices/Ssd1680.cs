namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' ssd1680.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class Ssd1680 : ISpiDevice
{
    public Ssd1680((int Columns, int Rows) size, (GpioPort Port, int Bit) dc, (GpioPort Port, int Bit) reset, (GpioPort Port, int Bit) busy, string? file, SimulatedChip chip, Action<string> report)
    {
    }

    public string Name => "Ssd1680";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

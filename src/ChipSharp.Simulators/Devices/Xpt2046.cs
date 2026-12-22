namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices' xpt2046.mjs in C#: being written (a device that takes every byte and answers nothing).</summary>
public sealed class Xpt2046 : ISpiDevice
{
    public Xpt2046(IReadOnlyList<(double At, object Value)> changes, (GpioPort Port, int Bit)? irq, SimulatedChip chip, Action<string> report)
    {
    }

    public static object? ParseTouch(string text) => text;

    public string Name => "Xpt2046";

    public byte? Transfer(byte value, int mode, int hertz) => null;
}

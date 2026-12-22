namespace ChipSharp.Simulators.Devices;

/// <summary>tools/rp2040-sim/devices/spi-memory.mjs in C#: being written.</summary>
public static class SpiMemories
{
    public static IReadOnlyList<string> Names { get; } =
    [
        "23k640", "23k256", "23lc512", "23lc1024", "aps6404", "fm25l04", "mb85rs16", "mb85rs64", "mb85rs256", "mb85rs512",
        "mb85rs1m", "mb85rs2m", "mb85rs4m", "25lc010", "25lc040", "25lc160", "25lc256", "25lc512", "25lc1024",
    ];

    public static ISpiDevice Make(string name, SimulatedChip chip, Action<string> report, string? file) => new Loopback();
}

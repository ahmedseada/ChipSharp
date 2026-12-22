// The fake chip of the Thumb-32 and the programs' differentials, js/fake-chip.mjs's: RAM at 0x20000000, elsewhere a word
// made from the address, the SIO's reads made the same way; every write (the SIO's too) and every warning hashed.
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2040;
using ChipSharp.Simulators.Rp2350;

namespace M33Diff;

internal sealed class HashChip : FakeChipBase, IM33Chip, IM33Sio, ILogger
{
    public const uint RAM = 0x20000000;
    private readonly List<CortexM33Core> _cores = [];

    public HashChip(uint ramSize)
    {
        RamSize = ramSize;
        Ram = new byte[ramSize];
        Clock = new SimulationClock();
        Ppb = new RPPPB2350(this, "PPB");
    }

    public uint RamSize { get; }

    public byte[] Ram { get; }

    // what a step did: its writes and warnings, hashed and counted
    public uint WHash { get; set; }

    public uint WCount { get; set; }

    public uint WarnHash { get; set; }

    public uint WarnCount { get; set; }

    public Action<int, uint, string>? Trace { get; set; }

    public static uint Mix(uint h, uint v) => unchecked((h ^ v) * 0x01000193u);

    public static uint Pseudo(uint a) => unchecked((a ^ 0x9e3779b9u) * 0x85ebca6bu);

    public void ResetCounts()
    {
        WHash = 0;
        WCount = 0;
        WarnHash = 0;
        WarnCount = 0;
    }

    private void LogW(uint kind, uint a, uint v)
    {
        WHash = Mix(Mix(Mix(WHash, kind), a), v);
        WCount++;
    }

    private bool InRam(uint a, uint n) => a >= RAM && (ulong)a + n <= RAM + RamSize;

    public override uint ReadUint32(uint a)
    {
        if ((a & 3) != 0) throw new InvalidOperationException("unaligned word read " + a.ToString("x", System.Globalization.CultureInfo.InvariantCulture));
        return InRam(a, 4) ? BitConverter.ToUInt32(Ram, (int)(a - RAM)) : Pseudo(a);
    }

    public override uint ReadUint16(uint a)
    {
        if (InRam(a & ~1u, 2)) return BitConverter.ToUInt16(Ram, (int)((a & ~1u) - RAM));
        return (Pseudo(a & ~3u) >> (int)((a & 2) * 8)) & 0xffff;
    }

    public override uint ReadUint8(uint a)
    {
        if (InRam(a, 1)) return Ram[a - RAM];
        return (Pseudo(a & ~3u) >> (int)((a & 3) * 8)) & 0xff;
    }

    public override void WriteUint32(uint a, uint v)
    {
        if ((a & 3) != 0) throw new InvalidOperationException("unaligned word write " + a.ToString("x", System.Globalization.CultureInfo.InvariantCulture));
        LogW(4, a, v);
        if (InRam(a, 4)) BitConverter.TryWriteBytes(Ram.AsSpan((int)(a - RAM)), v);
    }

    public override void WriteUint16(uint a, uint v)
    {
        LogW(2, a, v);
        if (InRam(a & ~1u, 2)) BitConverter.TryWriteBytes(Ram.AsSpan((int)((a & ~1u) - RAM)), (ushort)v);
    }

    public override void WriteUint8(uint a, uint v)
    {
        LogW(1, a, v);
        if (InRam(a, 1)) Ram[a - RAM] = (byte)v;
    }

    public RPPPB2350 Ppb { get; }

    public IM33Sio Sio => this;

    uint IM33Sio.ReadUint32(uint offset, int core) => Pseudo(unchecked(offset + (uint)core * 0x1000 + 0xd0000000));

    void IM33Sio.WriteUint32(uint offset, uint value, int core) => LogW(16 + (uint)core, offset, value);

    public override void OnTrace(int coreNumber, uint pc, string tag) => Trace?.Invoke(coreNumber, pc, tag);

    public override IReadOnlyList<CortexM33Core> Core => _cores;

    public List<CortexM33Core> Cores => _cores;

    public override IClock Clock { get; }

    public override double ClkSys => 150e6;

    public override ILogger Logger => this;

    public override TextWriter ConsoleWarn => TextWriter.Null;

    public void Debug(string componentName, string message)
    {
    }

    public void Warn(string componentName, string message)
    {
        WarnCount++;
        foreach (var ch in message) WarnHash = Mix(WarnHash, ch);
    }

    public void Error(string componentName, string message)
    {
    }

    public void Info(string componentName, string message)
    {
    }

    // the two cores, as the Node side's: core 0, which the differential runs, and core 1
    public CortexM33Core AddCores()
    {
        var core = new CortexM33Core(this, "core0", 0, CortexMProfile.Rp2350);
        var core1 = new CortexM33Core(this, "core1", 1, CortexMProfile.Rp2350);
        Cores.Add(core);
        Cores.Add(core1);
        core.SetOtherCore(core1);
        core1.SetOtherCore(core);
        return core;
    }
}

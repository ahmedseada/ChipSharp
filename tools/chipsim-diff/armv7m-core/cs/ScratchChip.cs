// The scratch chip the C# side runs a case on: renode/cortex-m3.repl's and cortex-m4f.repl's machine (flash at
// 0x08000000 and SRAM at 0x20000000, 128 KiB each, as plain memory; Renode's NVIC with SysTick at 0xE000E000, 4 priority
// bits; nothing else: an access elsewhere reads 0 and writes nothing, as Renode's system bus does with a warning). The
// core is the shared Cortex-M core with the ARMv7-M profile of the case's CPU; its time is 10 ns a step, Renode's 100
// MIPS, which the chip's clock source follows (ChipClockSource.Synchronize after each step, and when the NVIC asks the
// core to sync before it reads SysTick's counter).
using System.Buffers.Binary;
using ChipSharp.Simulators;
using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Renode.Core;
using ChipSharp.Simulators.Renode.Core.Extensions;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Renode.Time;
using ChipSharp.Simulators.Rp2040;

namespace ArmV7MDiff;

internal sealed class ScratchChip : SimulatedChip, ICortexMChip
{
    public const uint FlashBase = 0x08000000;
    public const uint SramBase = 0x20000000;
    public const uint MemorySize = 0x20000;
    public const uint NvicBase = 0xe000e000;

    private readonly byte[] flash = new byte[MemorySize];
    private readonly byte[] sram = new byte[MemorySize];
    private readonly ChipClockSource clock;
    private double nanoseconds;

    public ScratchChip(string cpu)
    {
        var profile = cpu switch
        {
            "cortex-m3" => CortexMProfile.CortexM3,
            "cortex-m4f" => CortexMProfile.CortexM4F,
            _ => throw new ArgumentException($"no CPU {cpu}"),
        };
        Machine = new Machine(this);
        clock = (ChipClockSource)Machine.ClockSource;
        Nvic = new NVIC(Machine, cpu == "cortex-m3" ? 72_000_000UL : 96_000_000UL, profile.PriorityMask);
        Core = new CortexM33Core(this, "core", 0, profile, Nvic);
        Machine.Bus.RegisterCPU(Core);
    }

    public Machine Machine { get; }

    public NVIC Nvic { get; }

    public CortexM33Core Core { get; }

    public override string Name => "armv7m-scratch";

    public override IReadOnlyList<GpioPort> Ports => [];

    public override int ImageBytes => 0;

    public override byte[] Ram => sram;

    public override int ProgramCounter => unchecked((int)Core.PC);

    public override double Nanoseconds => nanoseconds;

    public ILogger Logger { get; } = new SilentLogger();

    /// <summary>Advances the chip's time and runs what is due on its clock source (SysTick).</summary>
    public void Advance(double ns)
    {
        nanoseconds += ns;
        clock.Synchronize();
    }

    public void Load(uint address, byte[] bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            WriteUint8(address + (uint)i, bytes[i]);
        }
    }

    public void OnTrace(int coreNumber, uint pc, string tag)
    {
    }

    public uint ReadUint32(uint address)
    {
        if (Memory(address, 4) is { } m)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(m.Array.AsSpan(m.Offset));
        }

        return InNvic(address) ? Nvic.ReadDoubleWord(address - NvicBase) : 0;
    }

    public uint ReadUint16(uint address)
    {
        if (Memory(address, 2) is { } m)
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(m.Array.AsSpan(m.Offset));
        }

        return InNvic(address) ? Nvic.ReadWordUsingDoubleWord(address - NvicBase) : 0u;
    }

    public uint ReadUint8(uint address)
    {
        if (Memory(address, 1) is { } m)
        {
            return m.Array![m.Offset];
        }

        return InNvic(address) ? Nvic.ReadByteUsingDoubleWord(address - NvicBase) : 0u;
    }

    public void WriteUint32(uint address, uint value)
    {
        if (Memory(address, 4) is { } m)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(m.Array.AsSpan(m.Offset), value);
        }
        else if (InNvic(address))
        {
            Nvic.WriteDoubleWord(address - NvicBase, value);
        }
    }

    public void WriteUint16(uint address, uint value)
    {
        if (Memory(address, 2) is { } m)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(m.Array.AsSpan(m.Offset), (ushort)value);
        }
        else if (InNvic(address))
        {
            Nvic.WriteWordUsingDoubleWord(address - NvicBase, (ushort)value);
        }
    }

    public void WriteUint8(uint address, uint value)
    {
        if (Memory(address, 1) is { } m)
        {
            m.Array![m.Offset] = (byte)value;
        }
        else if (InNvic(address))
        {
            Nvic.WriteByteUsingDoubleWord(address - NvicBase, (byte)value);
        }
    }

    public CortexMCoreState CoreState(int coreIndex) =>
        throw new InvalidOperationException("an ARMv7-M core keeps its own state");

    public bool HasCoprocessor(uint coproc) => false;

    public int ExecuteCoprocessor(CortexM33Core core, uint hw0, uint hw1) => -1;

    public void SyncTime() => clock.Synchronize();

    protected override void Step(long limit) => throw new NotSupportedException("the runner steps the core itself");

    private static bool InNvic(uint address) => address - NvicBase < 0x1000;

    private ArraySegment<byte>? Memory(uint address, uint size)
    {
        if (address - FlashBase <= MemorySize - size)
        {
            return new ArraySegment<byte>(flash, (int)(address - FlashBase), (int)size);
        }

        if (address - SramBase <= MemorySize - size)
        {
            return new ArraySegment<byte>(sram, (int)(address - SramBase), (int)size);
        }

        return null;
    }

    private sealed class SilentLogger : ILogger
    {
        public void Debug(string componentName, string message)
        {
        }

        public void Info(string componentName, string message)
        {
        }

        public void Warn(string componentName, string message)
        {
        }

        public void Error(string componentName, string message)
        {
        }
    }
}

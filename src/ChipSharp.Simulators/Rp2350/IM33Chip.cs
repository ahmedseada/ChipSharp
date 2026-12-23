using ChipSharp.Simulators.CortexM;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// What rp2350js's Cortex-M33 core and its PPB ask of their chip (core.ts holds <c>chip: RP2350</c>, ppb_rp2350.ts
/// <c>rpchip</c>): the seam between the ported core and the chip ported later (P4), so that each can be written and
/// proven alone (docs/contributing/chipsim-rp2.md). These are the members src/cortex-m33/*.ts and
/// src/peripherals/ppb_rp2350.ts use of the chip, and no others: the memory (readUint8/16/32, writeUint8/16/32), the
/// PPB, the SIO's per-core registers (the coprocessors'), onTrace, the logger, the cores, the clock and clk_sys (the
/// PPB's SysTick); all but the PPB and the SIO are <see cref="IRPChip"/>'s, which every block asks for. The core itself
/// asks only for <see cref="ICortexMChip"/>'s, since it moved to CortexM/ to be shared with the ARMv7-M chips (W6g):
/// this interface gives it the PPB's state for each core and the RP2350's coprocessors (CP0, the GPIO coprocessor; CP4
/// and CP5, the DCP; CP7, the RCP: Coprocessor.cs), on this chip's PPB and SIO. As <see cref="Rp2.ICoreBus"/> has them,
/// addresses and values are the unsigned 32-bit numbers the JavaScript gives after its >>> 0; a read of 8 or 16 bits
/// returns them in the low bits. ChipSharp's own, not rp2350js's.
/// </summary>
public interface IM33Chip : IRPChip, ICortexMChip
{
    /// <summary>The PPB: each core's NVIC, SCB, SysTick, MPU, SAU and FPU state (chip.ppb).</summary>
    RPPPB2350 Ppb { get; }

    /// <summary>The SIO, as the coprocessors reach it (chip.sio.readUint32 and writeUint32, with the core's index).</summary>
    IM33Sio Sio { get; }

    /// <summary>The PPB's state for the core: chip.ppb.coreState[coreIndex], as core.ts's ppb() reads it.</summary>
    CortexMCoreState ICortexMChip.CoreState(int coreIndex) => Ppb.CoreState[coreIndex];

    /// <summary>CP0, CP4, CP5 and CP7, execute-thumb32.ts's list (<see cref="Coprocessor.Has"/>).</summary>
    bool ICortexMChip.HasCoprocessor(uint coproc) => Coprocessor.Has(coproc);

    /// <summary>coprocessor.ts's coprocessorExecute, on this chip's SIO and PPB.</summary>
    int ICortexMChip.ExecuteCoprocessor(CortexM33Core core, uint hw0, uint hw1) =>
        Coprocessor.CoprocessorExecute(this, core, hw0, hw1);
}

/// <summary>The SIO's per-core registers, as rp2350js's coprocessors reach them: an offset into the SIO and a core.</summary>
public interface IM33Sio
{
    uint ReadUint32(uint offset, int core);

    void WriteUint32(uint offset, uint value, int core);
}

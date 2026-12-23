using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// What the Cortex-M core (<see cref="CortexM33Core"/>, ported from rp2350js) asks of its chip, and no more: the memory
/// (readUint8/16/32, writeUint8/16/32), the logger, onTrace, each core's exception state in the PPB (the NVIC, the SCB,
/// the FPU's context: <see cref="CortexMCoreState"/>) and the coprocessors other than the FPU's. The RP2350's IM33Chip
/// extends it (Rp2350/IM33Chip.cs), and so would another chip that runs the core. As the RP2350's bus has them,
/// addresses and values are the unsigned 32-bit numbers the JavaScript gives after its >>> 0, and a read of 8 or 16
/// bits returns them in the low bits. ChipSharp's own, not rp2350js's: the seam that lets the core be shared
/// (docs/contributing/chipsim-arm.md).
/// </summary>
public interface ICortexMChip
{
    ILogger Logger { get; }

    /// <summary>
    /// A profiler trace tag the core found after a branch: the core's index, the branch's address and the tag.
    /// </summary>
    void OnTrace(int coreNumber, uint pc, string tag);

    uint ReadUint32(uint address);

    uint ReadUint16(uint address);

    uint ReadUint8(uint address);

    void WriteUint32(uint address, uint value);

    void WriteUint16(uint address, uint value);

    void WriteUint8(uint address, uint value);

    /// <summary>The exception state of core <paramref name="coreIndex"/>, which the chip's PPB keeps.</summary>
    CortexMCoreState CoreState(int coreIndex);

    /// <summary>
    /// Whether the chip has coprocessor <paramref name="coproc"/> (0 to 15), other than the FPU's 10 and 11, which the
    /// core decodes itself. The core sends that coprocessor's instructions to <see cref="ExecuteCoprocessor"/>; any
    /// other coprocessor's are not decoded.
    /// </summary>
    bool HasCoprocessor(uint coproc);

    /// <summary>
    /// Runs the coprocessor instruction <paramref name="hw0"/>, <paramref name="hw1"/> (MCR, MRC, MCRR, MRRC or CDP) on
    /// <paramref name="core"/>, for a coprocessor <see cref="HasCoprocessor"/> says the chip has: the cycles it took
    /// (the core counts a value below 0 as one). A fault it raises is left in the core's PendingFault.
    /// </summary>
    int ExecuteCoprocessor(CortexM33Core core, uint hw0, uint hw1);

    /// <summary>
    /// Brings the chip's peripherals up to the core's time (Renode's CPU's SyncTime): an ARMv7-M profile's NVIC asks
    /// it, through the core, before it reads SysTick's counter. The RP2350's time is always current: nothing to do.
    /// </summary>
    void SyncTime()
    {
    }
}

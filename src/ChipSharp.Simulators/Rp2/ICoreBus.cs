using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.Rp2;

/// <summary>
/// What a Cortex-M core asks of its chip, as rp2040js's CortexM0Core uses its RP2040 (cortex-m0-core.ts:
/// rp2040.readUint8/16/32, writeUint8/16/32, onBreak, logger): the seam between the ported core and the ported chip, so
/// that each can be written and proven alone (docs/contributing/chipsim-rp2.md). Addresses and values are the unsigned
/// 32-bit numbers the JavaScript gives after its >>> 0; a read of 8 or 16 bits returns them in the low bits.
/// </summary>
public interface ICoreBus
{
    uint ReadUint8(uint address);

    uint ReadUint16(uint address);

    uint ReadUint32(uint address);

    void WriteUint8(uint address, uint value);

    void WriteUint16(uint address, uint value);

    void WriteUint32(uint address, uint value);

    /// <summary>A BKPT (or UDF) the core ran, with its immediate: rp2040js's rp2040.onBreak.</summary>
    void OnBreak(uint code);

    ILogger Logger { get; }
}

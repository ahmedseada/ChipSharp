// Ported to C# from c1570/rp2350js src/cortex-m33/execute-thumb32.ts at b0d4cd4494bf80ee5497934113276da66e73f954, with
// tools/rp2350-sim/setup.mjs's fixes of SBC and SBCS (both encodings), PKHBT and PKHTB, and UMAAL, changed: C# names and
// types (the halfwords, the addresses, the register values and the results uints, the register numbers and fields
// ints; the arithmetic in uint, int and long, which keep the low 32 bits JavaScript's doubles keep after their >>> 0, |
// 0 and Math.imul; SDIV of -2147483648 by -1 in long, which gives 0x80000000 as the TypeScript does, where an int
// division would throw); executeThumb32 is Execute (a member may not be named as its class); the TypeScript's three
// unused helpers of executeThumb32 (addWithFlags, subWithFlags, writeRd) are left out; the load and store sizes of
// dispatchLoadStoreSingle an enum (a string in the TypeScript), wbAddr's -1 a flag; the special registers' values
// uints; a SYSm in the warnings of MRS and MSR in decimal, as JavaScript writes the number. Moved from
// src/ChipSharp.Simulators/Rp2350/ to CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g, to share the core with
// the ARMv7-M chips (docs/contributing/chipsim-arm.md): the coprocessors other than the FPU's (CP0, CP4, CP5 and CP7,
// whose instructions the TypeScript sends to coprocessor.ts, which stays with the RP2350) are the chip's, reached
// through ICortexMChip's HasCoprocessor and ExecuteCoprocessor, which the RP2350 answers with that same list and
// coprocessor.ts's coprocessorExecute. Nothing else: the same decoding order, flags, cycle counts and order of memory
// accesses.
//
// The MIT License (MIT)
//
// Copyright (c) 2021-2025 Uri Shaked
// Copyright (c) 2023-2026 github.com/c1570
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

using System.Globalization;

namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// The out-parameter of ThumbExpandImm and ThumbExpandImmC (execute-thumb32.ts's ImmCarry): the expanded value and
/// its carry-out. The core owns one (CortexM33Core's ImmCarryScratch) and refills it on each use.
/// </summary>
public sealed class ImmCarry
{
    public uint Value { get; set; }

    public bool CarryOut { get; set; }
}

/// <summary>
/// The out-parameter of mul64 and mul64Signed (execute-thumb32.ts's Mul64Result): a 64-bit product's high and low
/// words. The core owns one (CortexM33Core's Mul64Scratch) and refills it on each use.
/// </summary>
public sealed class Mul64Result
{
    public uint Hi { get; set; }

    public uint Lo { get; set; }
}

/// <summary>
/// rp2350js's Cortex-M33 Thumb-32 instruction executor.
///
/// Dispatch follows ARMv7-M §A5.1: the first halfword (hw0) bits [15:11]
/// identify the encoding group:
///
///   0b11101 (0xe8xx): load/store multiple, dual, exclusive, table branch,
///                     data-processing (shifted register), coprocessor.
///   0b11110 (0xf0xx-0xf7xx): data-processing (modified immediate),
///                            data-processing (plain immediate), branches,
///                            MSR/MRS, barriers.
///   0b11111 (0xf8xx-0xffxx): load/store single, data-processing (register),
///                            multiply, long multiply, divide, coprocessor.
///
/// Reference: ARMv8-M Architecture Reference Manual §A6.3 (Thumb-32 encodings)
/// </summary>
public static class ExecuteThumb32
{
    // dispatchLoadStoreSingle's size tag ('w' | 'h' | 'b' | 'sb' | 'sh' in the TypeScript)
    private enum AccessSize
    {
        W,
        H,
        B,
        SB,
        SH,
    }

    /// <summary>Coprocessor dispatch: CP10/CP11 → FPU, CP0/4/5/7 → RP2350 coprocs.</summary>
    private static int DispatchCoprocessor(CortexM33Core core, uint hw0, uint hw1)
    {
        var coproc = (hw1 >> 8) & 0xf;
        if (coproc == 10 || coproc == 11)
        {
            var result = ExecuteFpu.FpuExecute(core, hw0, hw1);
            // kept from rp2350js: NOCP in the CFSR is sticky, so after one NOCP any FPU encoding it does not decode
            // raises a UsageFault too
            if (result < 0 && (core.Ppb().Cfsr & (1u << 21)) != 0)
            {
                core.PendingFault = (int)Fault.UsageFault; // NOCP
            }

            return result;
        }

        if (core.Chip.HasCoprocessor(coproc))
        {
            var result = core.Chip.ExecuteCoprocessor(core, hw0, hw1);
            // Check for RCP panic/assertion → NMI.
            if (core.PendingFault == (int)Fault.Nmi && !core.Regs.InHandlerMode())
            {
                var f = core.PendingFault;
                core.PendingFault = CortexM33Core.NO_PENDING_FAULT;
                core.DeliverFault((Fault)f);
            }

            return result < 0 ? 1 : result;
        }

        return -1;
    }

    /// <summary>
    /// Returns true if the halfword signals the start of a 32-bit Thumb instruction.
    /// Per ARMv7-M §A5.1: bits [15:13]=0b111 and bits [12:11] != 0b00.
    /// </summary>
    public static bool IsThumb32(uint hw0) => (hw0 & 0xe000) == 0xe000 && (hw0 & 0x1800) != 0;

    /// <summary>
    /// ThumbExpandImm: expand a 12-bit modified-immediate to a 32-bit value per
    /// ARMv7-M §A6.3.2. <paramref name="out"/> is scratch, discarded — see <see cref="ThumbExpandImmC"/>.
    /// </summary>
    public static uint ThumbExpandImm(uint imm12, ImmCarry @out)
    {
        ArgumentNullException.ThrowIfNull(@out);
        ThumbExpandImmC(imm12, false, @out);
        return @out.Value;
    }

    /// <summary>
    /// ThumbExpandImm_C: like <see cref="ThumbExpandImm"/> but also returns the carry-out
    /// (ARMv7-M §A6.3.2) via <c>out.CarryOut</c>. For the byte-replication forms
    /// (imm12[11:10]=00) the carry is unchanged (<paramref name="carryIn"/>); for the rotated form
    /// the carry is bit[31] of the result.
    /// </summary>
    public static void ThumbExpandImmC(uint imm12, bool carryIn, ImmCarry @out)
    {
        ArgumentNullException.ThrowIfNull(@out);
        if ((imm12 & 0xc00) == 0)
        {
            var imm8 = imm12 & 0xff;
            uint val;
            switch ((imm12 >> 8) & 0x3)
            {
                case 0:
                    val = imm8;
                    break;
                case 1:
                    val = (imm8 << 16) | imm8;
                    break;
                case 2:
                    val = (imm8 << 24) | (imm8 << 8);
                    break;
                default:
                    val = (imm8 << 24) | (imm8 << 16) | (imm8 << 8) | imm8;
                    break;
            }

            @out.Value = val;
            @out.CarryOut = carryIn;
            return;
        }

        var unrotated = 0x80 | (imm12 & 0x7f);
        var ror = (int)((imm12 >> 7) & 0x1f);
        var rotated = (unrotated >> ror) | (unrotated << (32 - ror));
        @out.Value = rotated;
        @out.CarryOut = (rotated & 0x80000000) != 0;
    }

    /// <summary>Sign-extend the low `bits` bits of `value` to a signed 32-bit integer.</summary>
    private static int SignExtend(uint value, int bits)
    {
        var shift = 32 - bits;
        return (int)(value << shift) >> shift;
    }

    /// <summary>64-bit unsigned multiply helper; writes {hi32, lo32} into `out` (see Mul64Result).</summary>
    private static void Mul64(uint a, uint b, Mul64Result @out)
    {
        // Split each 32-bit value into two 16-bit halves to avoid JS Number precision.
        var aLo = a & 0xffff;
        var aHi = a >> 16;
        var bLo = b & 0xffff;
        var bHi = b >> 16;
        var ll = aLo * bLo;
        var lh = aLo * bHi;
        var hl = aHi * bLo;
        var hh = aHi * bHi;
        // Combine with carry.
        var mid = (ll >> 16) + (lh & 0xffff) + (hl & 0xffff);
        var lo = (ll & 0xffff) | (mid << 16);
        var hi = hh + (lh >> 16) + (hl >> 16) + (mid >> 16);
        @out.Hi = hi;
        @out.Lo = lo;
    }

    /// <summary>
    /// Signed 64-bit multiply of two 32-bit values; writes {hi32, lo32} into `out`. Computes
    /// the product of the magnitudes via <see cref="Mul64"/> and applies two's-complement negation
    /// when exactly one input is negative.
    /// </summary>
    private static void Mul64Signed(uint a, uint b, Mul64Result @out)
    {
        var sa = (int)a;
        var sb = (int)b;
        var negate = sa < 0 != sb < 0;
        Mul64(sa < 0 ? (uint)-(long)sa : (uint)sa, sb < 0 ? (uint)-(long)sb : (uint)sb, @out);
        if (!negate)
        {
            return;
        }

        var hi = @out.Hi;
        var lo = @out.Lo;
        // Two's-complement negation of the 64-bit (hi:lo) pair: ~hi:~lo + 1.
        var nlo = ~lo + 1;
        var nhi = ~hi + (lo == 0 ? 1u : 0);
        @out.Hi = nhi;
        @out.Lo = nlo;
    }

    /// <summary>
    /// Execute one Thumb-32 instruction (execute-thumb32.ts's executeThumb32).
    /// </summary>
    /// <returns>elapsed cycles, or -1 if unimplemented (caller logs + advances).</returns>
    public static int Execute(CortexM33Core core, uint opcodePC, uint hw0, uint hw1)
    {
        ArgumentNullException.ThrowIfNull(core);
        var regs = core.Regs;
        var deltaCycles = 1;
        var group = hw0 & 0xf800; // bits [15:11]

        // SG (Secure Gateway): hw0=0xe97f, hw1=0xe97f. Transitions to Secure state.
        if (hw0 == 0xe97f && hw1 == 0xe97f)
        {
            core.Secure = true;
            return 1;
        }

        // TT/TTT/TTA/TTAT (Test Target): returns security attribution for an address.
        // hw0 = 0xe840 | Rn; hw1 = 1111 Rt(4) variant(2) 000000, i.e.
        // hw1 & 0xf03f === 0xf000 (variant bits [7:6] select TT/TTT/TTA/TTAT).
        if ((hw0 & 0xfff0) == 0xe840 && (hw1 & 0xf03f) == 0xf000)
        {
            var rt = (int)((hw1 >> 8) & 0xf);
            // Stub: we don't model per-region SAU security, so approximate "is the
            // tested address Secure" as "are we currently executing Secure". Bit 22 is
            // the real TT result's "S" (Secure) attribute bit.
            // kept from rp2350js: TT gives only the S bit, from the current state, not the address's attributes
            regs.R[rt] = core.Secure ? 0x400000u : 0;
            return 1;
        }

        // ===== Group 0b11110 (0xf000-0xf7ff): DP immediate + branches + MSR/MRS =====
        if (group == 0xf000)
        {
            // Check misc-control patterns FIRST (they have hw1[15]=1 too, so the
            // branch check by hw1[15] alone is ambiguous).
            // MRS: hw0 = 0xf3ef (exact match).
            if (hw0 == 0xf3ef)
            {
                var rd = (int)((hw1 >> 8) & 0xf);
                var sysm = hw1 & 0xff;
                var value = ReadSpecialRegister(core, sysm);
                if (rd != 15)
                {
                    regs.R[rd] = unchecked((uint)value);
                }

                return 2;
            }

            // MSR: hw0[15:4] = 0xf380, hw1[15:8] = 0x88.
            if ((hw0 & 0xfff0) == 0xf380 && (hw1 & 0xff00) == 0x8800)
            {
                var rn = (int)(hw0 & 0xf);
                var sysm = hw1 & 0xff;
                WriteSpecialRegister(core, sysm, regs.R[rn]);
                return 2;
            }

            // DSB/DMB/ISB/CLREX/NOP.W: hw0 = 0xf3bf.
            if (hw0 == 0xf3bf)
            {
                var op2 = (hw1 >> 4) & 0xf;
                if (op2 <= 0x2)
                {
                    return 1; // NOP/YIELD/CLREX
                }

                if (op2 >= 0x4 && op2 <= 0x6)
                {
                    return 2; // DSB/DMB/ISB
                }

                return -1;
            }

            // Branches: hw1[15]=1. BL/B.W have specific hw1[15:14] patterns.
            if ((hw1 & 0x8000) != 0)
            {
                return DispatchLongBranch(core, opcodePC, hw0, hw1);
            }

            // Data-processing immediate. bit[9] distinguishes modified vs plain:
            //   bit[9]=0 → modified immediate (ThumbExpandImm)
            //   bit[9]=1 → plain immediate (MOVW/MOVT/ADDW/SUBW)
            if ((hw0 & 0x200) == 0)
            {
                return DispatchDpModifiedImm(core, hw0, hw1);
            }

            return DispatchDpPlainImm(core, hw0, hw1);
        }

        // ===== Group 0b11101 (0xe8xx-0xefff): LDM/STM, DP shifted reg, LD/ST dual =====
        if (group == 0xe800)
        {
            var sub = (hw0 >> 9) & 0x3; // hw0[10:9]
            if (sub == 0b00 && (hw0 & 0x40) == 0)
            {
                // Load/store multiple (LDM/STM). Distinguished from load/store dual by
                // hw0[6]=0. Fields: W=hw0[5], L(load)=hw0[4], op=P:U=hw0[8:7] (01=IA,
                // 10=DB). Rn=hw0[3:0], register list = hw1.
                var writeback = (hw0 & 0x20) != 0;
                var isLoad = (hw0 & 0x10) != 0;
                var op = (hw0 >> 7) & 0x3;
                var rn = (int)(hw0 & 0xf);
                var list = hw1 & 0xffff;
                uint count = 0;
                for (var i = 0; i < 16; i++)
                {
                    if ((list & (1u << i)) != 0)
                    {
                        count++;
                    }
                }

                uint addr;
                if (op == 0b01)
                {
                    addr = regs.R[rn]; // IA: start at Rn
                }
                else if (op == 0b10)
                {
                    addr = regs.R[rn] - 4 * count; // DB: start at Rn - 4*count
                }
                else
                {
                    return -1; // reserved P:U
                }

                // Writeback (only when W is set and, for loads, Rn is not in the list)
                // must happen *before* the load loop below, not after — if PC is in
                // the list, `core.bxWritePC(val)` may detect an EXC_RETURN pattern and
                // call exceptionReturn(), which reads the exception frame from the
                // *current* regs.sp. `addr` (the iteration cursor) is tracked separately
                // from `regs.r[rn]`, so reordering this is safe even when rn is not in the list.

                // kept from rp2350js: an STM with Rn in the list stores Rn's written-back value
                if (writeback && (!isLoad || (list & (1u << rn)) == 0))
                {
                    regs.R[rn] = op == 0b01 ? regs.R[rn] + 4 * count : regs.R[rn] - 4 * count;
                }

                for (var i = 0; i < 16; i++)
                {
                    if ((list & (1u << i)) != 0)
                    {
                        if (isLoad)
                        {
                            var val = core.Chip.ReadUint32(addr);
                            if (i == 15)
                            {
                                core.BxWritePC(val);
                            }
                            else
                            {
                                regs.R[i] = val;
                            }
                        }
                        else
                        {
                            core.Chip.WriteUint32(addr, regs.R[i]);
                        }

                        addr += 4;
                        deltaCycles++;
                    }
                }

                return deltaCycles;
            }

            var exclusiveOp1 = (hw0 >> 4) & 0xf;
            if (sub == 0b00 && (hw0 & 0x40) != 0 && (hw0 & 0x100) == 0 &&
                (exclusiveOp1 == 0x4 || exclusiveOp1 == 0x5 || exclusiveOp1 == 0xc || exclusiveOp1 == 0xd))
            {
                // Load/store exclusive, load-acquire/store-release (plain and
                // exclusive), and table branch (TBB/TBH) — these share hw0's "nibble2
                // clear (bit8=0)" shape with LDRD/STRD's post-indexed forms (which use
                // hw0[7:4] = 0xe/0xf instead), so they must be checked before falling
                // into the general LDRD/STRD decode below.
                //
                // We don't model the ARM exclusive-access monitor, so LDREX*/LDAEX*
                // are treated as plain loads and STREX*/STLEX* always succeed (status
                // 0) and perform the store — CLREX is a no-op.
                // kept from rp2350js: no exclusive monitor; a store-exclusive always succeeds
                var op1 = exclusiveOp1;
                var rn = (int)(hw0 & 0xf);
                var @base = regs.R[rn];
                if (op1 == 0x5)
                {
                    // LDREX Rt, [Rn] (plain word, imm8 fixed at 0).
                    // kept from rp2350js: LDREX and STREX ignore their imm8 offset
                    var rt = (int)((hw1 >> 12) & 0xf);
                    regs.R[rt] = core.Chip.ReadUint32(@base);
                    return 2;
                }

                if (op1 == 0x4)
                {
                    // STREX Rd, Rt, [Rn] (plain word, imm8 fixed at 0). hw1[15:12]=Rt,
                    // hw1[11:8]=Rd (Rt first, despite the Rd-first assembly syntax).
                    var rt = (int)((hw1 >> 12) & 0xf);
                    var rd = (int)((hw1 >> 8) & 0xf);
                    core.Chip.WriteUint32(@base, regs.R[rt]);
                    regs.R[rd] = 0; // success
                    return 2;
                }

                // op1 is 0xc (store family) or 0xd (load family / TBB-TBH).
                var rtOrRd = (int)((hw1 >> 12) & 0xf);
                if (op1 == 0xd && rtOrRd == 0xf)
                {
                    // TBB/TBH: hw1 = 1111 0000 000H Rm.
                    var isHalf = (hw1 & 0x10) != 0;
                    var rm = (int)(hw1 & 0xf);
                    var rmVal = regs.R[rm];
                    var tblAddr = isHalf ? @base + (rmVal << 1) : @base + rmVal;
                    var halfOffset = isHalf ? core.ReadUint16Unaligned(tblAddr) : core.Chip.ReadUint8(tblAddr);
                    if (core.IsArmV7)
                    {
                        // ARMv7-M profile: BranchWritePC, no Thumb bit to take (DDI 0403E, A7.7.185)
                        regs.Pc = opcodePC + 4 + halfOffset * 2;
                    }
                    else
                    {
                        core.BxWritePC(opcodePC + 4 + halfOffset * 2);
                    }
                    return 3;
                }

                var subOp = (hw1 >> 4) & 0xf;
                if (op1 == 0xd)
                {
                    // Load family: LDREXB/H (4/5), LDAB/H/word (8/9/a), LDAEXB/H/word (c/d/e).
                    var rt = rtOrRd;
                    switch (subOp)
                    {
                        case 0x4:
                        case 0xc:
                            regs.R[rt] = core.Chip.ReadUint8(@base);
                            break;
                        case 0x5:
                        case 0xd:
                            regs.R[rt] = core.Chip.ReadUint16(@base);
                            break;
                        default:
                            // kept from rp2350js: LDAB and LDAH (8, 9) load a word
                            regs.R[rt] = core.Chip.ReadUint32(@base);
                            break;
                    }

                    return 2;
                }

                // op1 === 0xc: store family. EX variants (op 4/5/c/d/e) carry Rt in
                // hw1[15:12] and a status Rd in hw1[3:0]; plain release stores (op
                // 8/9/a) have no Rd — Rt is hw1[15:12] and hw1[3:0] is fixed/unused.
                var isExStore = subOp == 0x4 || subOp == 0x5 || subOp == 0xc || subOp == 0xd || subOp == 0xe;
                var storeRt = rtOrRd;
                switch (subOp)
                {
                    case 0x4:
                    case 0x8:
                        core.Chip.WriteUint8(@base, regs.R[storeRt] & 0xff);
                        break;
                    case 0x5:
                    case 0x9:
                        core.Chip.WriteUint16(@base, regs.R[storeRt] & 0xffff);
                        break;
                    default:
                        // kept from rp2350js: STLEXB and STLEXH (c, d) store a word
                        core.Chip.WriteUint32(@base, regs.R[storeRt]);
                        break;
                }

                if (isExStore)
                {
                    regs.R[(int)(hw1 & 0xf)] = 0; // status: success
                }

                return 2;
            }

            if (sub == 0b00 && (hw0 & 0x40) != 0)
            {
                // Load/store dual (LDRD/STRD). P=hw0[8], U=hw0[7], W=hw0[5], L=hw0[4].
                // The immediate offset is imm8<<2 (scaled by 4); U selects add/subtract
                // (not the imm8 MSB). P/W select the indexing mode.
                var isStore = (hw0 & 0x10) == 0;
                var p = (hw0 & 0x100) != 0;
                var u = (hw0 & 0x80) != 0;
                var w = (hw0 & 0x20) != 0;
                var rn = (int)(hw0 & 0xf);
                var rt = (int)((hw1 >> 12) & 0xf);
                var rt2 = (int)((hw1 >> 8) & 0xf);
                var imm8 = hw1 & 0xff;
                var offset = imm8 << 2;
                var @base = rn == 15 ? (opcodePC + 4) & ~3u : regs.R[rn];
                var offsetAddr = u ? @base + offset : @base - offset;
                // P=1 → pre-indexed (access at offsetAddr); P=0 → post-indexed (access at base).
                var addr = p ? offsetAddr : @base;

                if (isStore)
                {
                    core.Chip.WriteUint32(addr, regs.R[rt]);
                    core.Chip.WriteUint32(addr + 4, regs.R[rt2]);
                }
                else
                {
                    regs.R[rt] = core.Chip.ReadUint32(addr);
                    regs.R[rt2] = core.Chip.ReadUint32(addr + 4);
                }

                // Writeback: W=1 writes offsetAddr back to Rn (pre-indexed-writeback or
                // post-indexed, which encodes P=0,W=1).
                if (w && rn != 15)
                {
                    regs.R[rn] = offsetAddr;
                }

                return 3;
            }

            if (sub == 0b01)
            {
                // Data-processing (shifted register).
                return DispatchDpShiftedReg(core, hw0, hw1);
            }

            if (sub == 0b10)
            {
                // Load/store dual / exclusive / table branch / coprocessor load-store.
                var coproc = (hw1 >> 8) & 0xf;
                if (coproc == 10 || coproc == 11 || core.Chip.HasCoprocessor(coproc))
                {
                    return DispatchCoprocessor(core, hw0, hw1);
                }

                return -1;
            }

            // sub === 0b11: coprocessor (FPU + RP2350 coprocs).
            return DispatchCoprocessor(core, hw0, hw1);
        }

        // ===== Group 0b11111 (0xf8xx-0xffff): LD/ST single, DP register, mult, div =====
        if (group == 0xf800)
        {
            // Dispatch on hw0[15:8] (top byte). Common prefixes:
            //   0xf8 → Load/store single (LDR.W, STR.W, etc.)
            //   0xf9 → Load/store single (literal / different forms)
            //   0xfa → Data-processing (register)
            //   0xfb → Multiply, multiply-accumulate, divide, long multiply
            var prefix = hw0 & 0xff00;
            if (prefix == 0xf800 || prefix == 0xf900)
            {
                return DispatchLoadStoreSingle(core, opcodePC, hw0, hw1);
            }

            if (prefix == 0xfa00)
            {
                return DispatchDpRegister(core, hw0, hw1);
            }

            if (prefix == 0xfb00)
            {
                return DispatchMultiply(core, hw0, hw1);
            }

            // 0xee/0xef/0xfe/0xff → coprocessor (FPU + RP2350 coprocs). The 0xfe/0xff
            // prefix is the unconditional (T2) coprocessor encoding; 0xee/0xef is T1.
            if (prefix == 0xee00 || prefix == 0xef00 || prefix == 0xfe00 || prefix == 0xff00)
            {
                return DispatchCoprocessor(core, hw0, hw1);
            }

            // 0xec/0xed/0xfc/0xfd → coprocessor load/store (and MCRR/MRRC).
            if (prefix == 0xec00 || prefix == 0xed00 || prefix == 0xfc00 || prefix == 0xfd00)
            {
                return DispatchCoprocessor(core, hw0, hw1);
            }

            return -1;
        }

        return -1;
    }

    // Write a DP-instruction result to Rd, routing through bxWritePC (masks bit0
    // and detects EXC_RETURN) when Rd=15 instead of a raw register write. Per
    // ARMv8-M ARM, DP instructions that write PC use ALUWritePC/BranchWritePC,
    // e.g. the jump-table idiom `ADD.W pc, pc, r0, lsl #2`.
    private static void WriteDpResult(CortexM33Core core, int rd, uint value)
    {
        if (rd == 15)
        {
            core.BxWritePC(value);
        }
        else
        {
            core.Regs.R[rd] = value;
        }
    }

    // ---- Data-processing (modified immediate) ----
    private static int DispatchDpModifiedImm(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        // op = hw0[8:5], S = hw0[4], Rn = hw0[3:0]. The 12-bit ThumbExpandImm input is
        // i:imm3:imm8 with i at hw0[10], imm3 at hw1[14:12], imm8 at hw1[7:0].
        var op = (hw0 >> 5) & 0xf;
        var sBit = (hw0 & 0x10) != 0;
        var rn = (int)(hw0 & 0xf);
        var rd = (int)((hw1 >> 8) & 0xf);
        var i = (hw0 >> 10) & 0x1;
        var imm3 = (hw1 >> 12) & 0x7;
        var imm8 = hw1 & 0xff;
        var imm12 = (i << 11) | (imm3 << 8) | imm8;
        ThumbExpandImmC(imm12, regs.C, core.ImmCarryScratch);
        var imm = core.ImmCarryScratch.Value;
        var teCarry = core.ImmCarryScratch.CarryOut;
        var rnVal = rn == 15 ? regs.Pc & ~3u : regs.R[rn]; // PC read aligns, ARMv8-M

        // Logical ops set N/Z from the result and C from the ThumbExpandImm carry-out
        // when S=1.
        void WriteLogical(uint result, bool isTest)
        {
            if (!isTest)
            {
                WriteDpResult(core, rd, result);
            }

            if (sBit)
            {
                regs.SetNZ(result);
                regs.C = teCarry;
            }
        }

        switch (op)
        {
            case 0b0000: // AND / TST (S=1, Rd=15)
                WriteLogical(rnVal & imm, sBit && rd == 15);
                return 1;
            case 0b0001: // BIC
                WriteLogical(rnVal & ~imm, false);
                return 1;
            case 0b0010: // ORR / MOV (Rn=15)
                WriteLogical(rn == 15 ? imm : rnVal | imm, false);
                return 1;
            case 0b0011: // ORN / MVN (Rn=15)
                WriteLogical(rn == 15 ? ~imm : rnVal | ~imm, false);
                return 1;
            case 0b0100: // EOR / TEQ (S=1, Rd=15)
                WriteLogical(rnVal ^ imm, sBit && rd == 15);
                return 1;
            case 0b1000:
            {
                // ADD / CMN (S=1, Rd=15 → flags only)
                var result = AddSubFlags(core, rnVal, imm, true, 0, sBit);
                if (!(sBit && rd == 15))
                {
                    WriteDpResult(core, rd, result);
                }

                return 1;
            }

            case 0b1010: // ADC
                WriteDpResult(core, rd, AddSubFlags(core, rnVal, imm, true, regs.C ? 1u : 0, sBit));
                return 1;
            case 0b1011: // SBC
                // setup.mjs's fix: AddWithCarry(Rn, NOT(imm), C), not Rn - (imm + NOT C) with the carry of its low 32 bits
                WriteDpResult(core, rd, AddSubFlags(core, rnVal, ~imm, true, regs.C ? 1u : 0, sBit));
                return 1;
            case 0b1101:
            {
                // SUB / CMP (S=1, Rd=15 → flags only)
                var result = AddSubFlags(core, rnVal, imm, false, 0, sBit);
                if (!(sBit && rd == 15))
                {
                    WriteDpResult(core, rd, result);
                }

                return 1;
            }

            case 0b1110: // RSB
                WriteDpResult(core, rd, AddSubFlags(core, imm, rnVal, false, 0, sBit));
                return 1;
            default:
                return -1;
        }
    }

    // ---- Data-processing (plain immediate): MOVW, MOVT, ADDW, SUBW ----
    private static int DispatchDpPlainImm(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        // bits[8:4] of hw0 (= bits[24:20] of full word) is the op field.
        var opField = (hw0 >> 4) & 0x1f;
        var i = (hw0 >> 10) & 0x1;
        var rn = (int)(hw0 & 0xf);
        var rd = (int)((hw1 >> 8) & 0xf);
        var imm3 = (hw1 >> 12) & 0x7;
        var imm8 = hw1 & 0xff;

        // MOVW: opField = 00100 (4) exactly. MOVT: opField = 01100 (12) exactly.
        // (These must be *exact* matches: SBFX (opField=20) and UBFX (opField=28)
        // also have low 3 bits == 0b100.)
        if (opField == 0b00100 || opField == 0b01100)
        {
            var isMovt = opField == 0b01100;
            var imm4 = (uint)rn;
            var imm16 = ((i << 11) | (imm4 << 12) | (imm3 << 8) | imm8) & 0xffff;
            if (isMovt)
            {
                regs.R[rd] = (regs.R[rd] & 0xffff) | (imm16 << 16);
            }
            else
            {
                regs.R[rd] = imm16;
            }

            return 1;
        }

        // ADDW: opField = 00000 (0)
        if (opField == 0b00000)
        {
            var imm12 = (i << 11) | (imm3 << 8) | imm8;
            var @base = rn == 15 ? regs.Pc & ~3u : regs.R[rn]; // Align(PC,4)
            regs.R[rd] = @base + imm12;
            return 1;
        }

        // SUBW: opField = 01010 (10)
        if (opField == 0b01010)
        {
            var imm12 = (i << 11) | (imm3 << 8) | imm8;
            var @base = rn == 15 ? regs.Pc & ~3u : regs.R[rn]; // Align(PC,4)
            regs.R[rd] = @base - imm12;
            return 1;
        }

        // SBFX (opField=20)/UBFX (opField=28): Rd = bitfield extract from Rn,
        // starting at lsb = (imm3<<2)|imm2, for `widthMinus1+1` bits. hw1 layout:
        // imm3(3, bits[14:12]) Rd(4, bits[11:8]) imm2(2, bits[7:6]) widthMinus1(5, bits[4:0]).
        if (opField == 0b10100 || opField == 0b11100)
        {
            var isUnsigned = opField == 0b11100;
            var imm2 = (hw1 >> 6) & 0x3;
            var widthMinus1 = (int)(hw1 & 0x1f);
            var lsb = (int)((imm3 << 2) | imm2);
            var width = widthMinus1 + 1;
            var value = regs.R[rn];
            var extracted = width >= 32 ? value : (value >> lsb) & ((1u << width) - 1);
            regs.R[rd] = isUnsigned
                ? extracted
                : width >= 32
                    ? extracted
                    : (uint)((int)(extracted << (32 - width)) >> (32 - width));
            return 1;
        }

        // BFI (Rn != 1111) / BFC (Rn == 1111): Rd[msb:lsb] = Rn[width-1:0] (BFI) or
        // 0 (BFC); other bits of Rd unchanged. hw1 layout: imm3(3, bits[14:12])
        // Rd(4, bits[11:8]) imm2(2, bits[7:6]) msb(5, bits[4:0]).
        if (opField == 0b10110)
        {
            var imm2 = (hw1 >> 6) & 0x3;
            var msb = (int)(hw1 & 0x1f);
            var lsb = (int)((imm3 << 2) | imm2);
            if (msb >= lsb)
            {
                var width = msb - lsb + 1;
                var mask = width >= 32 ? 0xffffffff : ((1u << width) - 1) << lsb;
                var insertVal = rn == 15 ? 0 : (regs.R[rn] << lsb) & mask;
                regs.R[rd] = (regs.R[rd] & ~mask) | insertVal;
            }

            return 1;
        }

        // SSAT / USAT: signed/unsigned saturate. Field layout:
        //   Rm = hw0[3:0], Rd = hw1[11:8], sat_imm = hw1[4:0] (sat width = sat_imm+1)
        //   shift = (hw1[14:12]<<2)|hw1[7:6]; hw0[5]=1 → ASR, 0 → LSL
        //   SSAT: opField=16(LSL)/18(ASR); USAT: opField=24(LSL)/26(ASR) [hw0[7] set]
        if (opField == 0b10000 || opField == 0b10010 || opField == 0b11000 || opField == 0b11010)
        {
            var isUnsigned = (opField & 0b01000) != 0;
            var isAsr = (opField & 0b00010) != 0;
            var rmReg = (int)(hw0 & 0xf);
            var rdSat = (int)((hw1 >> 8) & 0xf);
            var satImm = (int)(hw1 & 0x1f);
            var satWidth = satImm + 1;
            var imm2sat = (hw1 >> 6) & 0x3;
            var shiftAmt = (int)((imm3 << 2) | imm2sat);
            var val = (int)regs.R[rmReg];
            if (!core.Profile.Rp2350jsQuirks)
            {
                // ARMv7-M profile: SSAT16, USAT16 (the DSP extension's), and USAT to sat_imm bits (DDI 0403E, A7.7.140,
                // A7.7.193)
                return ArmV7MInstructions.Saturate(core, isUnsigned, isAsr, shiftAmt, satImm, rmReg, rdSat);
            }

            // kept from rp2350js: SSAT16 and USAT16 (ASR by 0) run as SSAT and USAT with no shift
            if (shiftAmt > 0)
            {
                val = isAsr ? val >> shiftAmt : val << shiftAmt;
            }

            if (isUnsigned)
            {
                // USAT: clamp to [0, 2^satWidth - 1]
                // kept from rp2350js: USAT saturates to sat_imm + 1 bits; the architecture's USAT saturates to sat_imm bits
                var max = satWidth >= 32 ? 0xffffffff : (1u << satWidth) - 1;
                if (val < 0)
                {
                    regs.R[rdSat] = 0;
                    regs.SetQ();
                }
                else if ((uint)val > max)
                {
                    regs.R[rdSat] = max;
                    regs.SetQ();
                }
                else
                {
                    regs.R[rdSat] = (uint)val;
                }
            }
            else
            {
                // SSAT: clamp to [-2^(satWidth-1), 2^(satWidth-1) - 1]
                var maxPos = satWidth >= 32 ? 0x7fffffff : (1 << (satWidth - 1)) - 1;
                var minNeg = satWidth >= 32 ? -0x80000000L : -(1 << (satWidth - 1));
                if (val > maxPos)
                {
                    regs.R[rdSat] = (uint)maxPos;
                    regs.SetQ();
                }
                else if (val < minNeg)
                {
                    regs.R[rdSat] = (uint)minNeg;
                    regs.SetQ();
                }
                else
                {
                    regs.R[rdSat] = (uint)val;
                }
            }

            return 1;
        }

        return -1;
    }

    // ---- Long branch dispatch (BL, B.W T3/T4) ----
    private static int DispatchLongBranch(CortexM33Core core, uint opcodePC, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var s = (hw0 >> 10) & 0x1;
        var pc4 = opcodePC + 4; // PC reads as instruction address + 4
        var j1 = (hw1 >> 13) & 0x1;
        var j2 = (hw1 >> 11) & 0x1;
        var imm11 = hw1 & 0x7ff;

        // Sub-dispatch per ARMv8-M: hw1[14]=1 → BL; else hw1[12]=1 → B.W T4
        // (unconditional); else hw1[12]=0 → B.W T3 (conditional), unless hw0[9:6] is
        // 0b111x (miscellaneous control, handled elsewhere).
        if (((hw1 >> 14) & 0x1) == 1)
        {
            // BL (T1). Extended-range I1/I2 = NOT(Jn XOR S).
            // kept from rp2350js: BLX (immediate, hw1[12] = 0) runs as BL; the M33 has no Arm state to go to
            var i1 = j1 ^ s ^ 1;
            var i2 = j2 ^ s ^ 1;
            var imm10 = hw0 & 0x3ff;
            var imm25 = (s << 24) | (i1 << 23) | (i2 << 22) | (imm10 << 12) | (imm11 << 1);
            var offset = SignExtend(imm25, 25);
            regs.Lr = pc4 | 1;
            regs.Pc = pc4 + (uint)offset;
            core.BlTaken(core, false);
            return 4;
        }

        if (((hw1 >> 12) & 0x1) == 1)
        {
            // B.W T4 (unconditional). Same extended-range I1/I2 as BL.
            var i1 = j1 ^ s ^ 1;
            var i2 = j2 ^ s ^ 1;
            var imm10 = hw0 & 0x3ff;
            var imm25 = (s << 24) | (i1 << 23) | (i2 << 22) | (imm10 << 12) | (imm11 << 1);
            var offset = SignExtend(imm25, 25);
            regs.Pc = pc4 + (uint)offset;
            return 3;
        }

        // hw1[14]=0, hw1[12]=0.
        var cond = (hw0 >> 6) & 0xf; // T3 condition lives in hw0[9:6]
        if ((cond & 0xe) == 0xe)
        {
            return -1; // 0b111x → miscellaneous control (not handled here)
        }

        // B.W T3 (conditional). J1/J2 used directly (no XOR); 21-bit offset.
        var imm6 = hw0 & 0x3f;
        var imm21 = (s << 20) | (j2 << 19) | (j1 << 18) | (imm6 << 12) | (imm11 << 1);
        var condOffset = SignExtend(imm21, 21);
        if (Conditions.ConditionPassed(regs, cond))
        {
            regs.Pc = pc4 + (uint)condOffset;
        }

        return 1;
    }

    // ---- DP shifted register ----
    private static int DispatchDpShiftedReg(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        // Encoding: hw0[15:9]=0b1110101, op=hw0[8:5], S=hw0[4], Rn=hw0[3:0].
        // hw1 = imm3 Rd imm2 type Rm.
        var op = (hw0 >> 5) & 0xf;
        var setFlags = (hw0 & 0x10) != 0;
        var rn = (int)(hw0 & 0xf);
        var rd = (int)((hw1 >> 8) & 0xf);
        var rm = (int)(hw1 & 0xf);
        var imm3 = (hw1 >> 12) & 0x7;
        var imm2 = (hw1 >> 6) & 0x3;
        var shiftType = (hw1 >> 4) & 0x3;
        var shiftAmt = (int)((imm3 << 2) | imm2);
        var rnVal = rn == 15 ? regs.Pc & ~3u : regs.R[rn]; // PC read aligns, ARMv8-M
        var rmVal = regs.R[rm];

        // Apply the immediate-specified barrel shift to Rm, tracking the shifter
        // carry-out (ARMv8-M Shift_C / DecodeImmShift). An encoded amount of 0 means
        // LSR/ASR #32 and ROR → RRX.
        uint shifted;
        var shiftCarry = regs.C;
        switch (shiftType)
        {
            case 0: // LSL
                if (shiftAmt == 0)
                {
                    shifted = rmVal;
                }
                else
                {
                    shifted = rmVal << shiftAmt;
                    shiftCarry = ((rmVal >> (32 - shiftAmt)) & 1) != 0;
                }

                break;
            case 1: // LSR (#32 when amount 0)
                if (shiftAmt == 0)
                {
                    shifted = 0;
                    shiftCarry = rmVal >> 31 != 0;
                }
                else
                {
                    shifted = rmVal >> shiftAmt;
                    shiftCarry = ((rmVal >> (shiftAmt - 1)) & 1) != 0;
                }

                break;
            case 2: // ASR (#32 when amount 0)
                if (shiftAmt == 0)
                {
                    shifted = (uint)((int)rmVal >> 31);
                    shiftCarry = rmVal >> 31 != 0;
                }
                else
                {
                    shifted = (uint)((int)rmVal >> shiftAmt);
                    shiftCarry = (((int)rmVal >> (shiftAmt - 1)) & 1) != 0;
                }

                break;
            default: // ROR, or RRX when amount 0
                if (shiftAmt == 0)
                {
                    shifted = (regs.C ? 0x80000000u : 0) | (rmVal >> 1);
                    shiftCarry = (rmVal & 1) != 0;
                }
                else
                {
                    var r = shiftAmt & 31;
                    shifted = r == 0 ? rmVal : (rmVal >> r) | (rmVal << (32 - r));
                    shiftCarry = shifted >> 31 != 0;
                }

                break;
        }

        // Logical ops set N/Z from result and C from the shifter carry when S=1.
        void WriteLogical(uint result, bool isTest)
        {
            if (!isTest)
            {
                WriteDpResult(core, rd, result);
            }

            if (setFlags)
            {
                regs.SetNZ(result);
                regs.C = shiftCarry;
            }
        }

        switch (op)
        {
            case 0b0000: // AND / TST (S=1, Rd=15)
                WriteLogical(rnVal & shifted, setFlags && rd == 15);
                return 1;
            case 0b0001: // BIC
                WriteLogical(rnVal & ~shifted, false);
                return 1;
            case 0b0010: // ORR / MOV
                WriteLogical(rn == 15 ? shifted : rnVal | shifted, false);
                return 1;
            case 0b0011: // ORN / MVN
                WriteLogical(rn == 15 ? ~shifted : rnVal | ~shifted, false);
                return 1;
            case 0b0100: // EOR / TEQ (S=1, Rd=15)
                WriteLogical(rnVal ^ shifted, setFlags && rd == 15);
                return 1;
            case 0b1000:
            {
                // ADD / CMN (S=1, Rd=15 → flags only)
                var result = AddSubFlags(core, rnVal, shifted, true, 0, setFlags);
                if (!(setFlags && rd == 15))
                {
                    WriteDpResult(core, rd, result);
                }

                return 1;
            }

            case 0b0110: // PKHBT (tb 0: the bottom half of Rn, the top of the shifted Rm), PKHTB (tb 1)
                // setup.mjs's fix: PKHBT and PKHTB added (the TypeScript has no case for op 0110)
                WriteDpResult(core, rd,
                    (hw1 & 0x20) != 0
                        ? (rnVal & 0xffff0000) | (shifted & 0xffff)
                        : (shifted & 0xffff0000) | (rnVal & 0xffff));
                return 1;
            case 0b1010: // ADC
                WriteDpResult(core, rd, AddSubFlags(core, rnVal, shifted, true, regs.C ? 1u : 0, setFlags));
                return 1;
            case 0b1011: // SBC
                // setup.mjs's fix: AddWithCarry(Rn, NOT(shifted), C), not Rn - (shifted + NOT C) with the carry of its
                // low 32 bits
                WriteDpResult(core, rd, AddSubFlags(core, rnVal, ~shifted, true, regs.C ? 1u : 0, setFlags));
                return 1;
            case 0b1101:
            {
                // SUB / CMP (S=1, Rd=15 → flags only)
                var result = AddSubFlags(core, rnVal, shifted, false, 0, setFlags);
                if (!(setFlags && rd == 15))
                {
                    WriteDpResult(core, rd, result);
                }

                return 1;
            }

            case 0b1110: // RSB
                WriteDpResult(core, rd, AddSubFlags(core, shifted, rnVal, false, 0, setFlags));
                return 1;
            default:
                return -1;
        }
    }

    // `setFlags` defaults to true for CMN/CMP (which always update flags per their
    // encoding forcing S=1); ADD/ADC/SBC/SUB/RSB pass the instruction's actual S
    // bit explicitly.
    private static uint AddSubFlags(CortexM33Core core, uint a, uint b, bool isAdd, uint carryIn = 0,
        bool setFlags = true)
    {
        var regs = core.Regs;
        if (isAdd)
        {
            // Carry/overflow via 32-bit bit tricks; `carryIn` kept separate from `b`.
            var step1 = a + b;
            var carryOut1 = a > 0xffffffff - b;
            var sum = step1 + carryIn;
            var carryOut2 = carryIn != 0 && step1 == 0xffffffff;
            if (setFlags)
            {
                regs.N = (sum & 0x80000000) != 0;
                regs.Z = sum == 0;
                regs.C = carryOut1 || carryOut2;
                regs.V = (~(a ^ b) & (a ^ sum) & 0x80000000) != 0;
            }

            return sum;
        }

        var r = a - b;
        if (setFlags)
        {
            regs.N = (r & 0x80000000) != 0;
            regs.Z = r == 0;
            regs.C = a >= b;
            regs.V = ((a ^ b) & (a ^ r) & 0x80000000) != 0;
        }

        return r;
    }

    // ---- Load/store single (LDR.W/STR.W/LDRH/STRH/LDRB/STRB/LDRSB/LDRSH) ----
    // Encoding (ARMv8-M §A6.3.3):
    //   hw0[7] = 1 → T3 (imm12):    hw0 = 11111 00 0 S size1 L Rn | Rt imm12
    //   hw0[7] = 0 → T4/register:   hw0 = 11111 00 0 S size0 L Rn | Rt 1 0 P U W imm8
    //                               hw1[11]=1 → register offset (hw1 = Rt 1 shift imm2 Rm)
    //   hw0[6:5] = size: 00=byte, 01=half, 10=word
    //   hw0[4]   = L:    1=load, 0=store
    //   hw0[8]   = S:    sign-extend (for byte/halfword loads → LDRSB/LDRSH)
    private static int DispatchLoadStoreSingle(CortexM33Core core, uint opcodePC, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var rn = (int)(hw0 & 0xf);
        var rt = (int)((hw1 >> 12) & 0xf);
        var isT3 = (hw0 & 0x80) != 0; // hw0[7]
        var sizeBits = (hw0 >> 5) & 0x3; // 00=byte, 01=half, 10=word
        var isLoad = (hw0 & 0x10) != 0; // hw0[4]
        var sBit = (hw0 >> 8) & 1; // sign-extend

        // Resolve size + sign into a single tag.
        var size = sizeBits == 0
            ? sBit != 0 && isLoad ? AccessSize.SB : AccessSize.B
            : sizeBits == 1
                ? sBit != 0 && isLoad ? AccessSize.SH : AccessSize.H
                : AccessSize.W;

        // Compute address.
        uint addr;
        uint wbAddr = 0;
        var writeback = false; // the TypeScript's wbAddr of -1: no writeback
        if (isT3)
        {
            var imm12 = hw1 & 0xfff;
            // LDR (literal), positive-offset form: when Rn=PC, the base is Align(PC,4).
            var @base = rn == 15 ? (opcodePC + 4) & ~3u : regs.R[rn];
            addr = @base + imm12;
        }
        else if (rn == 15)
        {
            // LDR (literal), negative-offset sub-form: when Rn=PC (1111), bit 7 of
            // hw0 is reinterpreted as the literal encoding's U bit instead — isT3=false
            // here means U=0 (subtract), and hw1's low 12 bits are a plain imm12.
            var imm12 = hw1 & 0xfff;
            var @base = (opcodePC + 4) & ~3u;
            addr = @base - imm12;
        }
        else
        {
            var @base = regs.R[rn];
            // Bit 11 of hw1 is a *fixed* 1 in the immediate (T4, PUW+imm8) encoding;
            // the register-offset form (T2) instead has hw1[11:6] == 0b000000. So
            // bit 11 clear (not set) is what selects the register-offset form.
            if ((hw1 & 0x800) == 0)
            {
                // Register-offset form: hw1 = Rt 000000 imm2 Rm.
                var rm = (int)(hw1 & 0xf);
                var imm2 = (int)((hw1 >> 4) & 0x3);
                var rmVal = regs.R[rm];
                var offset = rmVal << imm2;
                addr = @base + offset;
            }
            else
            {
                // Immediate T4 with P/U/W.
                var p = (hw1 >> 10) & 1;
                var u = (hw1 >> 9) & 1;
                var w = (hw1 >> 8) & 1;
                var offset = u != 0 ? hw1 & 0xff : (uint)-(int)(hw1 & 0xff);
                if (p == 0)
                {
                    // Post-indexed: access at base, writeback to base+offset.
                    addr = @base;
                    wbAddr = @base + offset;
                    writeback = true;
                }
                else
                {
                    // Pre-indexed: access at base+offset, writeback only if W=1.
                    addr = @base + offset;
                    if (w != 0)
                    {
                        wbAddr = addr;
                        writeback = true;
                    }
                }
            }
        }

        // Perform the access.
        if (isLoad && rt == 15 && !core.Profile.Rp2350jsQuirks)
        {
            // ARMv7-M profile: LDR to the PC is LoadWritePC (interworking, an exception return); LDRB, LDRSB, LDRH and
            // LDRSH to Rt 15 are memory hints (PLD, PLI), no access (DDI 0403E, A5.3.7 to A5.3.9)
            if (size == AccessSize.W)
            {
                var value = core.ReadUint32Unaligned(addr);
                if (writeback)
                {
                    regs.R[rn] = wbAddr;
                }

                core.BxWritePC(value);
            }

            return 2;
        }

        // kept from rp2350js: a load to Rt 15 (PLD and PLI are LDRB and LDRSB to Rt 15) writes the PC as it is,
        // without interworking
        if (isLoad)
        {
            switch (size)
            {
                case AccessSize.W:
                    regs.R[rt] = core.ReadUint32Unaligned(addr);
                    break;
                case AccessSize.H:
                    regs.R[rt] = core.ReadUint16Unaligned(addr);
                    break;
                case AccessSize.B:
                    regs.R[rt] = core.Chip.ReadUint8(addr);
                    break;
                case AccessSize.SB:
                    regs.R[rt] = (uint)((int)(core.Chip.ReadUint8(addr) << 24) >> 24);
                    break;
                case AccessSize.SH:
                    regs.R[rt] = (uint)((int)(core.ReadUint16Unaligned(addr) << 16) >> 16);
                    break;
            }
        }
        else
        {
            switch (size)
            {
                case AccessSize.W:
                    core.WriteUint32Unaligned(addr, regs.R[rt]);
                    break;
                case AccessSize.H:
                    core.WriteUint16Unaligned(addr, regs.R[rt] & 0xffff);
                    break;
                case AccessSize.B:
                    core.Chip.WriteUint8(addr, regs.R[rt] & 0xff);
                    break;
            }
        }

        if (writeback && rn != 15)
        {
            regs.R[rn] = wbAddr;
        }

        return 2;
    }

    // ---- Data processing (register) ----
    private static int DispatchDpRegister(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var rn = (int)(hw0 & 0xf);
        var rd = (int)((hw1 >> 8) & 0xf);
        var rm = (int)(hw1 & 0xf);

        // Register-controlled shift (LSL/LSR/ASR/ROR Rd, Rn, Rm): hw0[7]=0 and
        // hw1[7:4]=0000. stype = hw0[6:5], S = hw0[4]; the amount is Rm[7:0].
        if ((hw0 & 0x80) == 0 && (hw1 & 0xf0) == 0)
        {
            var stype = (hw0 >> 5) & 0x3;
            var setFlags = (hw0 & 0x10) != 0;
            var shift = (int)(regs.R[rm] & 0xff);
            var value = regs.R[rn];
            var result = value;
            var carry = regs.C;
            switch (stype)
            {
                case 0b00: // LSL
                    if (shift == 0)
                    {
                        result = value;
                    }
                    else if (shift < 32)
                    {
                        result = value << shift;
                        carry = ((value >> (32 - shift)) & 1) != 0;
                    }
                    else if (shift == 32)
                    {
                        result = 0;
                        carry = (value & 1) != 0;
                    }
                    else
                    {
                        result = 0;
                        carry = false;
                    }

                    break;
                case 0b01: // LSR
                    if (shift == 0)
                    {
                        result = value;
                    }
                    else if (shift < 32)
                    {
                        result = value >> shift;
                        carry = ((value >> (shift - 1)) & 1) != 0;
                    }
                    else if (shift == 32)
                    {
                        result = 0;
                        carry = value >> 31 != 0;
                    }
                    else
                    {
                        result = 0;
                        carry = false;
                    }

                    break;
                case 0b10: // ASR
                    if (shift == 0)
                    {
                        result = value;
                    }
                    else if (shift < 32)
                    {
                        result = (uint)((int)value >> shift);
                        carry = (((int)value >> (shift - 1)) & 1) != 0;
                    }
                    else
                    {
                        result = (uint)((int)value >> 31);
                        carry = (value & 0x80000000) != 0;
                    }

                    break;
                default:
                {
                    // ROR
                    if (shift == 0)
                    {
                        result = value;
                    }
                    else
                    {
                        var eff = shift & 31;
                        if (eff == 0)
                        {
                            result = value;
                            carry = value >> 31 != 0;
                        }
                        else
                        {
                            result = (value >> eff) | (value << (32 - eff));
                            carry = result >> 31 != 0;
                        }
                    }

                    break;
                }
            }

            regs.R[rd] = result;
            if (setFlags)
            {
                regs.SetNZ(result);
                regs.C = carry;
            }

            return 1;
        }

        // REV.W/REV16.W/RBIT/REVSH.W: hw0 = 0xfa90|Rm, hw1 = Rd(4) sel(4) Rm2(4),
        // sel selects the sub-op (0x8=REV, 0x9=REV16, 0xa=RBIT, 0xb=REVSH).
        // CLZ: hw0 = 0xfab0|Rm, hw1 = Rd(4) 0x8 Rm2(4).
        if ((hw0 & 0xfff0) == 0xfa90)
        {
            var input = regs.R[rm];
            var sel = hw1 & 0xf0;
            uint result;
            switch (sel)
            {
                case 0x80: // REV
                    result = ((input & 0xff) << 24) | (((input >> 8) & 0xff) << 16) | (((input >> 16) & 0xff) << 8) |
                             ((input >> 24) & 0xff);
                    break;
                case 0x90: // REV16
                    result = (((input >> 16) & 0xff) << 24) | (((input >> 24) & 0xff) << 16) | ((input & 0xff) << 8) |
                             ((input >> 8) & 0xff);
                    break;
                case 0xa0: // RBIT
                {
                    var v = input;
                    uint r = 0;
                    for (var i = 0; i < 32; i++)
                    {
                        r = (r << 1) | (v & 1);
                        v >>= 1;
                    }

                    result = r;
                    break;
                }

                default: // 0xb0: REVSH
                    result = (uint)((int)((((input & 0xff) << 8) | ((input >> 8) & 0xff)) << 16) >> 16);
                    break;
            }

            regs.R[rd] = result;
            return 1;
        }

        if ((hw0 & 0xfff0) == 0xfab0)
        {
            // CLZ
            var input = regs.R[rm];
            uint count = 0;
            var v = input;
            if (v == 0)
            {
                count = 32;
            }
            else
            {
                while ((v & 0x80000000) == 0)
                {
                    count++;
                    v <<= 1;
                }
            }

            regs.R[rd] = count;
            return 1;
        }

        // SXTH.W/UXTH.W/SXTB.W/UXTB.W (Rn=0xf, plain) and their DSP-extension
        // accumulating counterparts SXTAH/UXTAH/SXTAB/UXTAB (Rn=a real register,
        // added to the extended result) share one encoding family: hw0 = 0xfa0n|
        // 1n|4n|5n, hw1 = Rd(4) 10(2) rotate(2) Rm(4) — rotate selects ROR #0/8/16/24
        // applied to Rm before the sign/zero extend. SXTAB16/UXTAB16 (subop 0x2/0x3)
        // aren't implemented.
        if ((hw0 & 0xff00) == 0xfa00)
        {
            var subop = (hw0 >> 4) & 0xf;
            if (subop == 0x0 || subop == 0x1 || subop == 0x4 || subop == 0x5)
            {
                var rotate = (int)(((hw1 >> 4) & 0x3) * 8);
                var rmVal = regs.R[rm];
                var rotated = rotate == 0 ? rmVal : (rmVal >> rotate) | (rmVal << (32 - rotate));
                uint extended;
                switch (subop)
                {
                    case 0x0: // SXTH / SXTAH
                        extended = (uint)((int)(rotated << 16) >> 16);
                        break;
                    case 0x1: // UXTH / UXTAH
                        extended = rotated & 0xffff;
                        break;
                    case 0x4: // SXTB / SXTAB
                        extended = (uint)((int)(rotated << 24) >> 24);
                        break;
                    default: // 0x5: UXTB / UXTAB
                        extended = rotated & 0xff;
                        break;
                }

                regs.R[rd] = rn == 0xf ? extended : regs.R[rn] + extended;
                return 1;
            }
        }

        return -1;
    }

    // ---- Multiply / divide ----
    private static int DispatchMultiply(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        // op = hw0[7:4]. op2 = hw1[7:4].
        //   0000 → MUL/MLA (op2[1:0]=00) / MLS (op2[1:0]=01)
        //   1000 → SMULL, 1010 → UMULL, 1100 → SMLAL, 1110 → UMLAL  (op2=0000)
        //   1001 → SDIV,  1011 → UDIV                            (op2=1111)
        var op = (hw0 >> 4) & 0xf;
        var op2 = (hw1 >> 4) & 0xf;
        var rn = (int)(hw0 & 0xf);
        var ra = (int)((hw1 >> 12) & 0xf); // also RdLo for long multiply
        var rd = (int)((hw1 >> 8) & 0xf); // also RdHi for long multiply
        var rm = (int)(hw1 & 0xf);

        if (op == 0b0001)
        {
            // SMULxy/SMLAxy (DSP extension): 16x16 signed multiply of a half-word
            // from Rn and a half-word from Rm, optionally accumulated into Ra.
            // op2[1:0] = (N<<1)|M selects which half of Rn (N, bit5) and Rm (M,
            // bit4) participates. Ra=0b1111 selects the non-accumulating SMULxy form;
            // otherwise SMLAxy adds Ra and sets Q on signed 32-bit overflow.
            var nBit = (op2 >> 1) & 1;
            var mBit = op2 & 1;
            var nHalf = nBit != 0 ? (int)regs.R[rn] >> 16 : (int)(regs.R[rn] << 16) >> 16;
            var mHalf = mBit != 0 ? (int)regs.R[rm] >> 16 : (int)(regs.R[rm] << 16) >> 16;
            var product = nHalf * mHalf;
            if (ra == 0xf)
            {
                regs.R[rd] = (uint)product;
            }
            else
            {
                long acc = (int)regs.R[ra];
                var sum = acc + product;
                regs.R[rd] = (uint)sum;
                if (sum > 0x7fffffff || sum < -0x80000000L)
                {
                    regs.SetQ();
                }
            }

            return 1;
        }

        if (op == 0b0101)
        {
            // SMMLA/SMMLAR/SMMUL/SMMULR (DSP extension): signed modular multiply —
            // the high 32 bits of a 32x32→64 signed product, optionally rounded (R
            // bit at hw1[4]) and accumulated into Ra. Ra = 0b1111 selects the
            // non-accumulating SMMUL form.
            var round = (hw1 >> 4) & 1;
            Mul64Signed(regs.R[rn], regs.R[rm], core.Mul64Scratch);
            var hi = core.Mul64Scratch.Hi;
            var lo = core.Mul64Scratch.Lo;
            // Add 2^31 before taking the high word when rounding: this increments the
            // high word exactly when the low word is >= 0x80000000.
            var prodHi = (int)hi; // signed high word of the 64-bit product
            if (round != 0 && lo >= 0x80000000)
            {
                prodHi = unchecked(prodHi + 1);
            }

            var acc = ra == 0xf ? 0 : (int)regs.R[ra];
            regs.R[rd] = unchecked((uint)(prodHi + acc));
            return 1;
        }

        if (op == 0b0000)
        {
            // op1 = 000: MUL/MLA vs MLS, discriminated by op2[1:0] (hw1[5:4]).
            if ((op2 & 0x3) == 0b01)
            {
                // MLS: Rd = Ra - Rn*Rm
                regs.R[rd] = regs.R[ra] - regs.R[rn] * regs.R[rm];
                return 2;
            }

            if (ra == 0xf)
            {
                // MUL.W
                regs.R[rd] = regs.R[rn] * regs.R[rm];
                return 2;
            }

            // MLA: Rd = Rn*Rm + Ra
            regs.R[rd] = regs.R[rn] * regs.R[rm] + regs.R[ra];
            return 2;
        }

        if (op == 0b1011)
        {
            // UDIV — ARMv8-M without DIV_0_TRP returns 0 on divide-by-zero.
            var divisor = regs.R[rm];
            var dividend = regs.R[rn];
            if (divisor == 0 && core.DivideByZeroFault())
            {
                return 1;
            }

            regs.R[rd] = divisor == 0 ? 0 : dividend / divisor;
            return 12;
        }

        if (op == 0b1001)
        {
            // SDIV
            var divisor = (int)regs.R[rm];
            var dividend = (int)regs.R[rn];
            if (divisor == 0 && core.DivideByZeroFault())
            {
                return 1;
            }

            if (divisor == 0)
            {
                regs.R[rd] = 0;
            }
            else
            {
                // in long: -2147483648 / -1 is 2147483648, whose ToInt32 is -2147483648
                regs.R[rd] = unchecked((uint)((long)dividend / divisor));
            }

            return 12;
        }

        // 64-bit-result long multiply. RdLo = hw1[15:12], RdHi = hw1[11:8].
        var rdLo = ra;
        var rdHi = rd;
        if (op == 0b1000)
        {
            // SMULL: signed Rn * Rm → RdHi:RdLo
            Mul64Signed(regs.R[rn], regs.R[rm], core.Mul64Scratch);
            var hi = core.Mul64Scratch.Hi;
            var lo = core.Mul64Scratch.Lo;
            regs.R[rdLo] = lo;
            regs.R[rdHi] = hi;
            return 2;
        }

        if (op == 0b1010)
        {
            // UMULL: unsigned Rn * Rm → RdHi:RdLo
            Mul64(regs.R[rn], regs.R[rm], core.Mul64Scratch);
            var hi = core.Mul64Scratch.Hi;
            var lo = core.Mul64Scratch.Lo;
            regs.R[rdLo] = lo;
            regs.R[rdHi] = hi;
            return 2;
        }

        if (op == 0b1100)
        {
            // SMLAL: signed Rn*Rm + RdHi:RdLo → RdHi:RdLo
            var accLo = regs.R[rdLo];
            var accHi = regs.R[rdHi];
            Mul64Signed(regs.R[rn], regs.R[rm], core.Mul64Scratch);
            // Never combine the words into a JS Number: 64-bit values lose low bits.
            var lo = core.Mul64Scratch.Lo + accLo;
            var carry = lo < accLo ? 1u : 0;
            regs.R[rdLo] = lo;
            regs.R[rdHi] = core.Mul64Scratch.Hi + accHi + carry;
            return 2;
        }

        if (op == 0b1110 && ((hw1 >> 4) & 0xf) == 0b0110)
        {
            // setup.mjs's fix: UMAAL (op2 0110) gets its own case; the TypeScript ran it as UMLAL
            // UMAAL: Rn*Rm + RdLo + RdHi, each word added on its own, never as a JS Number of 64 bits
            Mul64(regs.R[rn], regs.R[rm], core.Mul64Scratch);
            var addLo = regs.R[rdLo];
            var addHi = regs.R[rdHi];
            var lo1 = core.Mul64Scratch.Lo + addLo;
            var hi1 = core.Mul64Scratch.Hi + (lo1 < addLo ? 1u : 0);
            var lo2 = lo1 + addHi;
            regs.R[rdLo] = lo2;
            regs.R[rdHi] = hi1 + (lo2 < addHi ? 1u : 0);
            return 2;
        }

        if (op == 0b1110)
        {
            // UMLAL: unsigned Rn*Rm + RdHi:RdLo → RdHi:RdLo
            var accLo = regs.R[rdLo];
            var accHi = regs.R[rdHi];
            Mul64(regs.R[rn], regs.R[rm], core.Mul64Scratch);
            var lo = core.Mul64Scratch.Lo + accLo;
            var carry = lo < accLo ? 1u : 0;
            regs.R[rdLo] = lo;
            regs.R[rdHi] = core.Mul64Scratch.Hi + accHi + carry;
            return 2;
        }

        return -1;
    }

    // ---- Special register access ----
    // The value read is the JavaScript number the TypeScript returns; MRS writes its ToUint32 to Rd.
    private static long ReadSpecialRegister(CortexM33Core core, uint sysm)
    {
        if (!core.Profile.Rp2350jsQuirks)
        {
            // ARMv7-M profile: the architecture's special registers (DDI 0403E, B5.2.2)
            return ArmV7MInstructions.ReadSpecialRegister(core, sysm);
        }

        var regs = core.Regs;
        switch (sysm)
        {
            case 0: // APSR
                // kept from rp2350js: MRS APSR leaves out the GE bits (19:16)
                return regs.Xpsr & 0xf8000000;
            case 1: // IAPSR
                // kept from rp2350js: MRS IAPSR gives xPSR bits 26:24 (IT and T), not the flags and the IPSR
                return regs.Xpsr & 0x07000000;
            case 3: // XPSR
                // kept from rp2350js: MRS XPSR gives bits 31:24 (the T bit reads 1), without GE and the IPSR
                return regs.Xpsr & 0xff000000;
            case 5: // IPSR
                return regs.Ipsr;
            case 8: // MSP
                return regs.Msp;
            case 9: // PSP
                return regs.Psp;
            // SP limit registers: SYSm 0x0A / 0x0B (not 0x84/0x85).
            case 0x0a: // MSPLIM
                return regs.Msplim;
            case 0x0b: // PSPLIM
                return regs.Psplim;
            case 16: // PRIMASK
                return regs.Primask & 1;
            case 17: // BASEPRI
                return regs.Basepri & 0xff;
            case 18: // BASEPRI_MAX
                return regs.Basepri & 0xff;
            case 19: // FAULTMASK
                return regs.Faultmask & 1;
            case 20: // CONTROL
                return regs.Control & 0x7;
            // --- Non-Secure banked registers (SYSm bit 7 = NS) ---
            case 0x88: // MSP_NS
                return regs.MspNs;
            case 0x89: // PSP_NS
                return regs.PspNs;
            case 0x8a: // MSPLIM_NS
                return regs.MsplimNs;
            case 0x8b: // PSPLIM_NS
                return regs.PsplimNs;
            case 0x90: // PRIMASK_NS
                return regs.PrimaskNs & 1;
            case 0x91: // BASEPRI_NS
                return regs.BasepriNs & 0xff;
            case 0x93: // FAULTMASK_NS
                return regs.FaultmaskNs & 1;
            case 0x94: // CONTROL_NS
                return regs.ControlNs & 0x7;
            default:
                // kept from rp2350js: MRS of SYSm 2, 6, 7 (EAPSR, EPSR, IEPSR) reads 0 with a warning
                core.Logger.Warn(core.CoreLabel,
                    "MRS with unimplemented SYSm: " + sysm.ToString(CultureInfo.InvariantCulture));
                return 0;
        }
    }

    // The registers take the int32 that JavaScript's `value & mask` gives.
    private static void WriteSpecialRegister(CortexM33Core core, uint sysm, uint value)
    {
        if (!core.Profile.Rp2350jsQuirks)
        {
            // ARMv7-M profile: the architecture's special registers (DDI 0403E, B5.2.3)
            ArmV7MInstructions.WriteSpecialRegister(core, sysm, value, 2);
            return;
        }

        var regs = core.Regs;
        switch (sysm)
        {
            case 0: // APSR
                // kept from rp2350js: MSR APSR writes bits 31:27, not the GE bits
                regs.Xpsr = (regs.Xpsr & ~0xf8000000u) | (value & 0xf8000000);
                break;
            case 1: // IAPSR
                // kept from rp2350js: MSR IAPSR writes xPSR bits 26:24 (IT and T), not the flags
                regs.Xpsr = (regs.Xpsr & ~0x07000000u) | (value & 0x07000000);
                break;
            case 5: // IPSR (read-only in Handler; ignored)
                break;
            case 8:
                regs.Msp = (int)(value & ~3u);
                // `regs.sp` (r[13]) is a plain register alias, not a live view of
                // msp/psp — writing the banked value alone leaves the *active* SP
                // stale if MSP happens to be the one currently in use.
                regs.SyncSpFromBanked();
                break;
            case 9:
                regs.Psp = (int)(value & ~3u);
                regs.SyncSpFromBanked();
                break;
            case 16:
                regs.Primask = (int)(value & 1);
                core.InterruptsUpdated = true;
                break;
            case 17:
                regs.Basepri = (int)(value & 0xff);
                core.InterruptsUpdated = true;
                break;
            case 18: // BASEPRI_MAX
                if ((value & 0xff) < regs.Basepri || regs.Basepri == 0)
                {
                    regs.Basepri = (int)(value & 0xff);
                    core.InterruptsUpdated = true;
                }

                break;
            case 19:
                regs.Faultmask = (int)(value & 1);
                core.InterruptsUpdated = true;
                break;
            case 20:
                // CONTROL — nPRIV/SPSEL only. MSR cannot change FPCA (bit 2), which is
                // owned exclusively by FP execution and exception entry/exit.
                // Changing SPSEL changes which banked register (msp/psp) is "active" —
                // save r[13] to the old one and reload it from the new one.
                regs.SyncSpToBanked();
                regs.Control = (int)(value & 0x3) | (regs.Control & 0x4);
                regs.SyncSpFromBanked();
                break;
            case 0x0a:
                // MSPLIM — 8-byte aligned (SYSm 0x0A, not 0x84).
                regs.Msplim = (int)(value & ~0x7u);
                break;
            case 0x0b:
                // PSPLIM — 8-byte aligned (SYSm 0x0B, not 0x85).
                regs.Psplim = (int)(value & ~0x7u);
                break;
            case 0x88:
                regs.MspNs = (int)(value & ~3u);
                break;
            case 0x89:
                regs.PspNs = (int)(value & ~3u);
                break;
            case 0x8a:
                // MSPLIM_NS (SYSm 0x8A).
                regs.MsplimNs = (int)(value & ~0x7u);
                break;
            case 0x8b:
                // PSPLIM_NS (SYSm 0x8B).
                regs.PsplimNs = (int)(value & ~0x7u);
                break;
            case 0x90:
                // PRIMASK_NS (SYSm 0x90, not 0x94).
                regs.PrimaskNs = (int)(value & 1);
                break;
            case 0x91:
                // BASEPRI_NS (SYSm 0x91, not 0x95).
                regs.BasepriNs = (int)(value & 0xff);
                break;
            case 0x93:
                // FAULTMASK_NS (SYSm 0x93, not 0x96).
                regs.FaultmaskNs = (int)(value & 1);
                break;
            case 0x94:
                // CONTROL_NS (SYSm 0x94, not 0x98) — same FPCA-preservation rule.
                regs.ControlNs = (int)(value & 0x3) | (regs.ControlNs & 0x4);
                break;
            default:
                // kept from rp2350js: MSR of SYSm 2, 3 (EAPSR, XPSR) writes nothing, with a warning
                core.Logger.Warn(core.CoreLabel,
                    "MSR with unimplemented SYSm: " + sysm.ToString(CultureInfo.InvariantCulture));
                break;
        }
    }
}

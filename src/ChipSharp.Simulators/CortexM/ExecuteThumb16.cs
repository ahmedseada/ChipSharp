// Ported to C# from c1570/rp2350js src/cortex-m33/execute-thumb16.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins, whose six fixes are all in other files), changed: the module is the
// static class ExecuteThumb16, executeThumb16 its Execute (C# does not allow a method named as its class), the other
// exports PascalCase (CheckTraceMagicM33, AdvanceItState, BxWritePC); C# types (opcodes and addresses uints: an address
// the TypeScript computes past 0xffffffff, or below 0, as LDM, STM, PUSH and POP can, goes to the chip as its low 32
// bits, as the chip's own >>> 0 takes it; subFlags's subtrahend a long, as SBCS's Rm + 1 can be 0x100000000). Moved
// from src/ChipSharp.Simulators/Rp2350/ to CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g, unchanged, to
// share the core with the ARMv7-M chips (docs/contributing/chipsim-arm.md). Nothing else: the same decoding order,
// flags, cycle counts and order of memory accesses.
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

using System.Text;

namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// Cortex-M33 Thumb-16 instruction executor.
///
/// Reference: ARMv8-M Architecture Reference Manual §A6.2 (Thumb-16 encodings).
/// </summary>
public static class ExecuteThumb16
{
    private const int spRegister = 13;
    private const int pcRegister = 15;

    private static int SignExtend8(uint value) => unchecked((int)(value << 24)) >> 24;

    private static int SignExtend16(uint value) => unchecked((int)(value << 16)) >> 16;

    /// <summary>Read an unsigned 8-bit byte.</summary>
    private static uint ReadU8(CortexM33Core core, uint address) => core.Chip.ReadUint8(address);

    /// <summary>
    /// Read a 32-bit word assuming word alignment. LDM/POP require natural
    /// alignment on the M33 and fault otherwise — this is the strict path used
    /// by those multi-register forms (the chip's ReadUint32 throws on
    /// misalignment). Single-register LDR/LDRH use `core.ReadUint32Unaligned`/
    /// `core.ReadUint16Unaligned` instead, which the M33 permits to be unaligned.
    /// </summary>
    private static uint ReadU32(CortexM33Core core, uint address) => core.Chip.ReadUint32(address);

    /// <summary>IT block state advance: rotate the mask field right by 1 and clear if done.</summary>
    public static void AdvanceItState(CortexM33Core core)
    {
        ArgumentNullException.ThrowIfNull(core);
        // ITAdvance (ARMv8-M A7.3.2): ITSTATE[7:4] is the effective condition for the
        // current instruction and ITSTATE[3:0] is the mask. On each step, if the low
        // three mask bits are zero the block ends; otherwise shift ITSTATE[4:0] left
        // by one, which moves the next then/else bit into cond[0] (bit 4).
        var it = core.Regs.ItState;
        if ((it & 0x7) == 0)
        {
            core.Regs.ItState = 0;
        }
        else
        {
            core.Regs.ItState = (it & 0xe0) | ((it << 1) & 0x1f);
        }
    }

    /// <summary>Cycle cost helper for I/O (mirrors cortex-m0-core.ts cyclesIO).</summary>
    private static int CyclesIO(uint addr, bool write = false)
    {
        // SIO region: single-cycle on RP2350.
        if (addr >= 0xd0000000 && addr < 0xe0000000)
        {
            return 0;
        }

        // APB peripherals: read 3, write 4.
        if (addr >= 0x40000000 && addr < 0x50000000)
        {
            return write ? 4 : 3;
        }

        return 1;
    }

    /// <summary>Subtract with flags update (used by CMP, SUBS, RSBS, SBCS).</summary>
    // `setFlags` defaults to true for CMP/CMN (which always update flags); the
    // handful of ADDS/SUBS/ADCS/NEGS/SBCS call sites that are conditionally
    // flag-setting per ARMv8-M ("setflags = !InITBlock()" — several 16-bit
    // encodings silently drop their 'S' when executed inside an IT block) pass
    // `!inItBlock` explicitly.
    private static uint SubFlags(CortexM33Core core, uint minuend, long subtrahend, bool setFlags = true)
    {
        var result = unchecked((uint)(minuend - subtrahend));
        if (setFlags)
        {
            var regs = core.Regs;
            regs.N = (result & 0x80000000) != 0;
            regs.Z = result == 0;
            regs.C = minuend >= subtrahend;
            regs.V = unchecked(((int)minuend ^ (int)subtrahend) & ((int)minuend ^ (int)result)) < 0;
        }

        return result;
    }

    /// <summary>Add with flags update (used by ADDS, ADCS, CMN). See `SubFlags` re: setFlags.</summary>
    // Carry/overflow use 32-bit bit tricks, not an exact-sum comparison. `carryIn` is a
    // separate parameter rather than pre-folded into `b`.
    private static uint AddFlags(CortexM33Core core, uint a, uint b, uint carryIn = 0, bool setFlags = true)
    {
        var au = a;
        var bu = b;
        var step1 = unchecked(au + bu);
        var carryOut1 = au > 0xffffffff - bu;
        var result = unchecked((int)(step1 + carryIn));
        var carryOut2 = carryIn != 0 && step1 == 0xffffffff;
        if (setFlags)
        {
            var regs = core.Regs;
            regs.N = (result & 0x80000000) != 0;
            regs.Z = (result & 0xffffffff) == 0;
            regs.C = carryOut1 || carryOut2;
            // Signed overflow: operands share a sign but the result's differs (standard
            // full-adder formula). Exact for carryIn=0; ADCS's rare
            // carry-across-0xffffffff edge case is only approximated.
            regs.V = unchecked(~((int)a ^ (int)b) & ((int)a ^ result)) < 0;
        }

        return unchecked((uint)result);
    }

    /// <summary>
    /// Profiler trace magic: a 0xabcd/0xffff marker right after the (2-byte) branch
    /// instruction signals that a NUL-terminated trace-tag string follows at
    /// opcodePC + 6; onTrace consumes it.
    /// </summary>
    public static void CheckTraceMagicM33(CortexM33Core core, uint opcodePC)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (core.Chip.ReadUint16(opcodePC + 2) == 0xabcd &&
            core.Chip.ReadUint16(opcodePC + 4) == 0xffff)
        {
            var profTag = new StringBuilder();
            for (var i = opcodePC + 6; ; i++)
            {
                var ch = core.Chip.ReadUint8(i);
                if (ch == 0)
                {
                    break;
                }

                profTag.Append((char)ch);
            }

            core.Chip.OnTrace(core.CoreIndex, opcodePC, profTag.ToString());
        }
    }

    /// <summary>
    /// Execute one Thumb-16 instruction at `opcodePC`. Returns elapsed cycles, or -1 for an encoding it does not
    /// decode. The caller has already advanced PC past the 16-bit opcode (PC = opcodePC + 2).
    /// </summary>
    public static int Execute(CortexM33Core core, uint opcodePC, uint opcode)
    {
        ArgumentNullException.ThrowIfNull(core);
        var regs = core.Regs;
        var r = regs.R;
        var deltaCycles = 1;
        // Several 16-bit Thumb encodings (ADCS/ADDS/ANDS/ASRS/BICS/EORS/LSLS/LSRS/
        // MOVS/MULS/MVNS/NEGS/ORRS/RORS/SBCS/SUBS — everything except CMN/CMP/TST,
        // which always set flags) suppress flag-setting when executed inside an IT
        // block — ARMv8-M pseudocode `setflags = !InITBlock()`. This is distinct
        // from IT-conditional *execution*, which the caller handles separately.
        var inItBlock = regs.ItState != 0;

        // ADCS
        if (opcode >> 6 == 0b0100000101)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            r[Rdn] = AddFlags(core, r[Rm], r[Rdn], regs.C ? 1u : 0, !inItBlock);
        }
        // ADD (register = SP plus immediate)
        else if (opcode >> 11 == 0b10101)
        {
            var imm8 = opcode & 0xff;
            var Rd = (opcode >> 8) & 0x7;
            r[Rd] = regs.Sp + (imm8 << 2);
        }
        // ADD (SP plus immediate)
        else if (opcode >> 7 == 0b101100000)
        {
            var imm32 = (opcode & 0x7f) << 2;
            regs.Sp += imm32;
        }
        // ADDS (Encoding T1)
        else if (opcode >> 9 == 0b0001110)
        {
            var imm3 = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = AddFlags(core, r[Rn], imm3, 0, !inItBlock);
        }
        // ADDS (Encoding T2)
        else if (opcode >> 11 == 0b00110)
        {
            var imm8 = opcode & 0xff;
            var Rdn = (opcode >> 8) & 0x7;
            r[Rdn] = AddFlags(core, r[Rdn], imm8, 0, !inItBlock);
        }
        // ADDS (register)
        else if (opcode >> 9 == 0b0001100)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = AddFlags(core, r[Rn], r[Rm], 0, !inItBlock);
        }
        // ADD (register — high) / MOV (high) / CMP (high) / BX / BLX
        else if (opcode >> 8 == 0b01000100)
        {
            // ADD (register): 01000100 Rm(3) DN(1) Rdn(3)
            var Rm = (opcode >> 3) & 0xf;
            var Rdn = ((opcode & 0x80) >> 4) | (opcode & 0x7);
            var leftValue = Rdn == pcRegister ? (regs.Pc + 2) & ~3u : r[Rdn]; // Align(PC,4)
            var rightValue = r[Rm];
            var result = leftValue + rightValue;
            if (Rdn != spRegister && Rdn != pcRegister)
            {
                r[Rdn] = result;
            }
            else if (Rdn == pcRegister)
            {
                regs.Pc = result & ~0x1u;
                deltaCycles++;
            }
            else if (Rdn == spRegister)
            {
                // ARM ADD SP,SP,Rm does NOT align to 4 bytes (only d==15 masks, with ~1).
                r[Rdn] = result;
            }
        }
        // ADR
        else if (opcode >> 11 == 0b10100)
        {
            var imm8 = opcode & 0xff;
            var Rd = (opcode >> 8) & 0x7;
            r[Rd] = (opcodePC & 0xfffffffc) + 4 + (imm8 << 2);
        }
        // ANDS (Encoding T2)
        else if (opcode >> 6 == 0b0100000000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = r[Rdn] & r[Rm];
            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
            }
        }
        // ASRS (immediate)
        else if (opcode >> 11 == 0b00010)
        {
            var imm5 = (int)((opcode >> 6) & 0x1f);
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = r[Rm];
            var shiftN = imm5 != 0 ? imm5 : 32;
            var result = shiftN < 32 ? unchecked((int)input) >> shiftN : unchecked((int)(input & 0x80000000)) >> 31;
            r[Rd] = unchecked((uint)result);
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = (input & (1u << (shiftN - 1))) != 0;
            }
        }
        // ASRS (register)
        else if (opcode >> 6 == 0b0100000100)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var input = r[Rdn];
            var shiftAmount = (int)(r[Rm] & 0xff);
            var signedInput = unchecked((int)input);
            uint result;
            bool carry;
            if (shiftAmount == 0)
            {
                result = input;
                carry = regs.C;
            }
            else if (shiftAmount < 32)
            {
                result = unchecked((uint)(signedInput >> shiftAmount));
                carry = ((signedInput >> (shiftAmount - 1)) & 0x1) != 0;
            }
            else
            {
                result = unchecked((uint)(signedInput >> 31));
                carry = signedInput < 0;
            }

            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = carry;
            }
        }
        // B (with cond)
        else if (opcode >> 12 == 0b1101 && ((opcode >> 9) & 0x7) != 0b111)
        {
            var imm8 = (int)((opcode & 0xff) << 1);
            var cond = (opcode >> 8) & 0xf;
            if ((imm8 & (1 << 8)) != 0)
            {
                imm8 = (imm8 & 0x1ff) - 0x200;
            }

            if (Conditions.ConditionPassed(regs, cond))
            {
                regs.Pc = unchecked((uint)(regs.Pc + imm8 + 2));
                deltaCycles++;
            }
        }
        // B (unconditional T2)
        else if (opcode >> 11 == 0b11100)
        {
            // test for profiler trace magic
            CheckTraceMagicM33(core, opcodePC);
            var imm11 = (int)((opcode & 0x7ff) << 1);
            if ((imm11 & (1 << 11)) != 0)
            {
                imm11 = (imm11 & 0x7ff) - 0x800;
            }

            regs.Pc = unchecked((uint)(regs.Pc + imm11 + 2));
            deltaCycles++;
            if (core.IsArmV7 && regs.Pc == opcodePC)
            {
                core.ParkArmV7();
            }
        }
        // BICS
        else if (opcode >> 6 == 0b0100001110)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = r[Rdn] &= ~r[Rm];
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
            }
        }
        // BKPT
        else if (opcode >> 8 == 0b10111110)
        {
            var imm8 = opcode & 0xff;
            if (!core.Profile.Rp2350jsQuirks)
            {
                // ARMv7-M profile: kept from Renode, the DebugMonitor exception, whatever DEMCR.MON_EN holds (the
                // silicon, its debugger off: a HardFault, DEBUGEVT; DDI 0403E, C1.6.1)
                return core.BreakpointArmV7();
            }

            core.BreakRewind = 2;
            // kept from rp2350js: BKPT calls onBreak and goes on; the silicon halts in debug, or takes a HardFault
            core.OnBreak?.Invoke(imm8);
        }
        // BL — Thumb-32 wide (0b11110 + 0b11x01x); handled in execute-thumb32.ts,
        // but the M0+ decoder used a single-half check that we must not match here.
        // BLX (register)
        else if (opcode >> 7 == 0b010001111 && (opcode & 0x7) == 0)
        {
            var Rm = (opcode >> 3) & 0xf;
            if (!core.Profile.Rp2350jsQuirks)
            {
                // ARMv7-M profile: Rm read first, bit 0 the Thumb bit (BLXWritePC; DDI 0403E, A7.7.19)
                var target = r[Rm];
                regs.Lr = regs.Pc | 0x1;
                core.BlxWritePCArmV7(target);
            }
            else
            {
                // kept from rp2350js: LR is written before Rm is read, so BLX LR goes to the next instruction; the
                // silicon goes to LR's old value
                regs.Lr = regs.Pc | 0x1;
                regs.Pc = r[Rm] & ~1u;
            }

            deltaCycles++;
            core.BlTaken(core, true);
        }
        // BX
        else if (opcode >> 7 == 0b010001110 && (opcode & 0x7) == 0)
        {
            var Rm = (opcode >> 3) & 0xf;
            BxWritePC(core, r[Rm]);
            deltaCycles++;
        }
        // CBZ / CBNZ (M33-only Thumb-16; UNDEFINED on M0+)
        // Encoding T1: 1011 x0i1 iiiii Rnnnn  where bit 11 distinguishes CBZ (0)/CBNZ (1).
        // Offset = sign-extended (i:imm5 << 1) added to PC (already at opcodePC + 2).
        else if ((opcode & 0xf500) == 0xb100)
        {
            var Rn = opcode & 0x7;
            var imm5 = (opcode >> 3) & 0x1f;
            var i = (opcode >> 9) & 0x1;
            var nonzero = (opcode & 0x0800) != 0;
            var imm = (i << 6) | (imm5 << 1);
            var take = nonzero ? r[Rn] != 0 : r[Rn] == 0;
            if (take)
            {
                // (the +2 reflects that PC at this point is opcodePC+2 per ARM ARM.)
                regs.Pc = regs.Pc + imm + 2;
                deltaCycles++;
            }
        }
        // CMN (register)
        else if (opcode >> 6 == 0b0100001011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rn = opcode & 0x7;
            AddFlags(core, r[Rn], r[Rm]);
        }
        // CMP immediate
        else if (opcode >> 11 == 0b00101)
        {
            var Rn = (opcode >> 8) & 0x7;
            var imm8 = opcode & 0xff;
            SubFlags(core, r[Rn], imm8);
        }
        // CMP (register, low)
        else if (opcode >> 6 == 0b0100001010)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rn = opcode & 0x7;
            SubFlags(core, r[Rn], r[Rm]);
        }
        // CMP (register, T2 — high registers)
        else if (opcode >> 8 == 0b01000101)
        {
            var Rm = (opcode >> 3) & 0xf;
            var Rn = ((opcode >> 4) & 0x8) | (opcode & 0x7);
            SubFlags(core, r[Rn], r[Rm]);
        }
        // CPS — M33 supports both i (PRIMASK) and f (FAULTMASK).
        // Encoding: 1011 0110 011 i/f 0 0 0
        else if ((opcode & 0xffe8) == 0xb660)
        {
            // Encoding T1: 1011 0110 011 im 0 A I F — im=bit 4 (0=CPSIE, 1=CPSID),
            // I(PRIMASK)=bit 1, F(FAULTMASK)=bit 0. Bit 2 (A) is not used on M-profile.
            var enable = (opcode & 0x10) == 0; // im (bit 4): 0=IE, 1=ID
            var affectFault = (opcode & 0x1) != 0; // F (bit 0)
            var affectPrimask = (opcode & 0x2) != 0; // I (bit 1)
            // CPSIE clears the mask (interrupts enabled); CPSID sets it (masked).
            // kept from rp2350js: CONTROL.nPRIV is not checked; on the silicon unprivileged code's CPS changes nothing
            if (!core.Profile.Rp2350jsQuirks && !core.IsPrivilegedArmV7())
            {
                // ARMv7-M profile: unprivileged, CPS does nothing (DDI 0403E, B5.2.1)
                affectPrimask = false;
                affectFault = false;
            }

            if (affectPrimask)
            {
                regs.Primask = enable ? 0 : 1;
                core.InterruptsUpdated = true;
            }

            if (affectFault)
            {
                regs.Faultmask = enable ? 0 : 1;
                core.InterruptsUpdated = true;
            }
        }
        // EORS
        else if (opcode >> 6 == 0b0100000001)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = r[Rm] ^ r[Rdn];
            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
            }
        }
        // IT — load IT state. The instruction itself does no execute work; the
        // caller's dispatch loop applies the cond per subsequent instruction.
        // Encoding: 1011 1111 firstcond[3:0] mask[3:0]
        else if (opcode >> 8 == 0xbf)
        {
            if ((opcode & 0xf) != 0)
            {
                // Real IT instruction.
                regs.ItState = opcode & 0xff;
            }
            else
            {
                // NOP (bf00), YIELD (bf10), WFE (bf20), WFI (bf30), SEV (bf40).
                HandleHint(core, opcode);
            }
        }
        // LDMIA
        else if (opcode >> 11 == 0b11001)
        {
            var Rn = (opcode >> 8) & 0x7;
            var regList = opcode & 0xff;
            var address = r[Rn];

            for (var i = 0; i < 8; i++)
            {
                if ((regList & (1u << i)) != 0)
                {
                    r[i] = ReadU32(core, address);
                    address += 4;
                    deltaCycles++;
                }
            }

            if ((regList & (1u << (int)Rn)) == 0)
            {
                r[Rn] = address;
            }
        }
        // LDR (immediate)
        else if (opcode >> 11 == 0b01101)
        {
            var imm5 = ((opcode >> 6) & 0x1f) << 2;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rn] + imm5;
            deltaCycles += CyclesIO(addr);
            r[Rt] = core.ReadUint32Unaligned(addr);
        }
        // LDR (sp + immediate)
        else if (opcode >> 11 == 0b10011)
        {
            var Rt = (opcode >> 8) & 0x7;
            var imm8 = opcode & 0xff;
            var addr = regs.Sp + (imm8 << 2);
            deltaCycles += CyclesIO(addr);
            r[Rt] = core.ReadUint32Unaligned(addr);
        }
        // LDR (literal)
        else if (opcode >> 11 == 0b01001)
        {
            var imm8 = (opcode & 0xff) << 2;
            var Rt = (opcode >> 8) & 7;
            var nextPC = regs.Pc + 2;
            var addr = (nextPC & 0xfffffffc) + imm8;
            deltaCycles += CyclesIO(addr);
            r[Rt] = core.ReadUint32Unaligned(addr);
        }
        // LDR (register)
        else if (opcode >> 9 == 0b0101100)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(addr);
            r[Rt] = core.ReadUint32Unaligned(addr);
        }
        // LDRB (immediate)
        else if (opcode >> 11 == 0b01111)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rn] + imm5;
            deltaCycles += CyclesIO(addr);
            r[Rt] = ReadU8(core, addr);
        }
        // LDRB (register)
        else if (opcode >> 9 == 0b0101110)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(addr);
            r[Rt] = ReadU8(core, addr);
        }
        // LDRH (immediate)
        else if (opcode >> 11 == 0b10001)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rn] + (imm5 << 1);
            deltaCycles += CyclesIO(addr);
            r[Rt] = core.ReadUint16Unaligned(addr);
        }
        // LDRH (register)
        else if (opcode >> 9 == 0b0101101)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(addr);
            r[Rt] = core.ReadUint16Unaligned(addr);
        }
        // LDRSB
        else if (opcode >> 9 == 0b0101011)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(addr);
            r[Rt] = unchecked((uint)SignExtend8(ReadU8(core, addr)));
        }
        // LDRSH
        else if (opcode >> 9 == 0b0101111)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var addr = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(addr);
            r[Rt] = unchecked((uint)SignExtend16(core.ReadUint16Unaligned(addr)));
        }
        // LSLS (immediate)
        else if (opcode >> 11 == 0b00000)
        {
            var imm5 = (int)((opcode >> 6) & 0x1f);
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = r[Rm];
            var result = input << imm5;
            r[Rd] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = imm5 != 0 ? (input & (1u << (32 - imm5))) != 0 : regs.C;
            }
        }
        // LSLS (register)
        else if (opcode >> 6 == 0b0100000010)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var input = r[Rdn];
            var shiftCount = (int)(r[Rm] & 0xff);
            uint result;
            bool carry;
            if (shiftCount == 0)
            {
                result = input;
                carry = regs.C;
            }
            else if (shiftCount < 32)
            {
                result = input << shiftCount;
                carry = ((input >> (32 - shiftCount)) & 0x1) != 0;
            }
            else if (shiftCount == 32)
            {
                result = 0;
                carry = (input & 0x1) != 0;
            }
            else
            {
                result = 0;
                carry = false;
            }

            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = carry;
            }
        }
        // LSRS (immediate)
        else if (opcode >> 11 == 0b00001)
        {
            var imm5 = (int)((opcode >> 6) & 0x1f);
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = r[Rm];
            var result = imm5 != 0 ? input >> imm5 : 0;
            r[Rd] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = ((input >> (imm5 != 0 ? imm5 - 1 : 31)) & 0x1) != 0;
            }
        }
        // LSRS (register)
        else if (opcode >> 6 == 0b0100000011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var shiftAmount = (int)(r[Rm] & 0xff);
            var input = r[Rdn];
            uint result;
            bool carry;
            if (shiftAmount == 0)
            {
                result = input;
                carry = regs.C;
            }
            else if (shiftAmount < 32)
            {
                result = input >> shiftAmount;
                carry = ((input >> (shiftAmount - 1)) & 0x1) != 0;
            }
            else if (shiftAmount == 32)
            {
                result = 0;
                carry = input >> 31 != 0;
            }
            else
            {
                result = 0;
                carry = false;
            }

            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = carry;
            }
        }
        // MOV (high register, T1)
        else if (opcode >> 8 == 0b01000110)
        {
            var Rm = (opcode >> 3) & 0xf;
            var Rd = ((opcode >> 4) & 0x8) | (opcode & 0x7);
            var value = Rm == pcRegister ? (regs.Pc + 2) & ~3u : r[Rm]; // Align(PC,4)
            if (Rd == pcRegister)
            {
                // MOV PC must handle EXC_RETURN (same as BX/POP) per ARMv8-M §B1.5.2.
                BxWritePC(core, value);
                deltaCycles++;
            }
            else if (Rd == spRegister)
            {
                r[Rd] = value & ~3u;
            }
            else
            {
                r[Rd] = value;
            }
        }
        // MOVS
        else if (opcode >> 11 == 0b00100)
        {
            var value = opcode & 0xff;
            var Rd = (opcode >> 8) & 7;
            r[Rd] = value;
            if (!inItBlock)
            {
                regs.N = (value & 0x80000000) != 0;
                regs.Z = value == 0;
            }
        }
        // MULS
        else if (opcode >> 6 == 0b0100001101)
        {
            var Rn = (opcode >> 3) & 0x7;
            var Rdm = opcode & 0x7;
            var result = unchecked((int)r[Rn] * (int)r[Rdm]);
            r[Rdm] = unchecked((uint)result);
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = (result & 0xffffffff) == 0;
            }
        }
        // MVNS
        else if (opcode >> 6 == 0b0100001111)
        {
            var Rm = (opcode >> 3) & 7;
            var Rd = opcode & 7;
            var result = ~r[Rm];
            r[Rd] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
            }
        }
        // ORRS (Encoding T2)
        else if (opcode >> 6 == 0b0100001100)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var result = r[Rdn] | r[Rm];
            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = (result & 0xffffffff) == 0;
            }
        }
        // POP
        else if (opcode >> 9 == 0b1011110)
        {
            var P = (opcode >> 8) & 1;
            var address = regs.Sp;

            for (var i = 0; i <= 7; i++)
            {
                if ((opcode & (1u << i)) != 0)
                {
                    r[i] = ReadU32(core, address);
                    address += 4;
                    deltaCycles++;
                }
            }

            if (P != 0)
            {
                var newSp = address + 4;
                var poppedPc = ReadU32(core, address);
                // sp must be updated to its final (fully popped) value *before*
                // bxWritePC — if the popped value is an EXC_RETURN pattern,
                // exceptionReturn() syncs regs.msp/psp from the *current* regs.sp
                // (registers.ts syncSpToBanked), and it must see the post-pop value,
                // not the stale one from partway through unstacking.
                regs.Sp = newSp;
                BxWritePC(core, poppedPc);
                deltaCycles += 2;
            }
            else
            {
                regs.Sp = address;
            }
        }
        // PUSH
        else if (opcode >> 9 == 0b1011010)
        {
            var bitCount = 0u;
            for (var i = 0; i <= 8; i++)
            {
                if ((opcode & (1u << i)) != 0)
                {
                    bitCount++;
                }
            }

            var address = regs.Sp - 4 * bitCount;

            for (var i = 0; i <= 7; i++)
            {
                if ((opcode & (1u << i)) != 0)
                {
                    core.Chip.WriteUint32(address, r[i]);
                    deltaCycles++;
                    address += 4;
                }
            }

            if ((opcode & (1u << 8)) != 0)
            {
                core.Chip.WriteUint32(address, regs.Lr);
            }

            regs.Sp -= 4 * bitCount;
        }
        // REV
        else if (opcode >> 6 == 0b1011101000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = r[Rm];
            r[Rd] =
                ((input & 0xff) << 24) |
                (((input >> 8) & 0xff) << 16) |
                (((input >> 16) & 0xff) << 8) |
                ((input >> 24) & 0xff);
        }
        // REV16
        else if (opcode >> 6 == 0b1011101001)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = r[Rm];
            r[Rd] =
                (((input >> 16) & 0xff) << 24) |
                (((input >> 24) & 0xff) << 16) |
                ((input & 0xff) << 8) |
                ((input >> 8) & 0xff);
        }
        // REVSH
        else if (opcode >> 6 == 0b1011101011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            var input = r[Rm];
            r[Rd] = unchecked((uint)SignExtend16(((input & 0xff) << 8) | ((input >> 8) & 0xff)));
        }
        // ROR
        else if (opcode >> 6 == 0b0100000111)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            var input = r[Rdn];
            var shift = (int)(r[Rm] & 0xff);
            uint result;
            bool carry;
            if (shift == 0)
            {
                result = input;
                carry = regs.C;
            }
            else
            {
                var eff = shift & 31;
                if (eff == 0)
                {
                    result = input;
                    carry = input >> 31 != 0;
                }
                else
                {
                    result = (input >> eff) | (input << (32 - eff));
                    carry = result >> 31 != 0;
                }
            }

            r[Rdn] = result;
            if (!inItBlock)
            {
                regs.N = (result & 0x80000000) != 0;
                regs.Z = result == 0;
                regs.C = carry;
            }
        }
        // NEGS / RSBS
        else if (opcode >> 6 == 0b0100001001)
        {
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = SubFlags(core, 0, r[Rn], !inItBlock);
        }
        // NOP (explicit encoding; bf00 handled by IT arm above)
        else if (opcode == 0x46c0)
        {
            // 46c0 is NOP alias (MOV r8,r8) on some tools.
        }
        // SBCS (Encoding T1)
        else if (opcode >> 6 == 0b0100000110)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rdn = opcode & 0x7;
            r[Rdn] = SubFlags(core, r[Rdn], r[Rm] + (1L - (regs.C ? 1 : 0)), !inItBlock);
        }
        // SEV — falls through IT arm above (bf40)
        // STMIA
        else if (opcode >> 11 == 0b11000)
        {
            var Rn = (opcode >> 8) & 0x7;
            var regList = opcode & 0xff;
            var address = r[Rn];

            for (var i = 0; i < 8; i++)
            {
                if ((regList & (1u << i)) != 0)
                {
                    core.Chip.WriteUint32(address, r[i]);
                    address += 4;
                    deltaCycles++;
                }
            }

            // kept from rp2350js, and from Renode by the ARMv7-M profiles (its CPU does the same): with Rn in the list the
            // base is not written back; the silicon writes it back
            if ((regList & (1u << (int)Rn)) == 0)
            {
                r[Rn] = address;
            }
        }
        // STR (immediate)
        else if (opcode >> 11 == 0b01100)
        {
            var imm5 = ((opcode >> 6) & 0x1f) << 2;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = r[Rn] + imm5;
            deltaCycles += CyclesIO(address, true);
            core.WriteUint32Unaligned(address, r[Rt]);
        }
        // STR (sp + immediate)
        else if (opcode >> 11 == 0b10010)
        {
            var Rt = (opcode >> 8) & 0x7;
            var imm8 = opcode & 0xff;
            var address = regs.Sp + (imm8 << 2);
            deltaCycles += CyclesIO(address, true);
            core.WriteUint32Unaligned(address, r[Rt]);
        }
        // STR (register)
        else if (opcode >> 9 == 0b0101000)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(address, true);
            core.WriteUint32Unaligned(address, r[Rt]);
        }
        // STRB (immediate)
        else if (opcode >> 11 == 0b01110)
        {
            var imm5 = (opcode >> 6) & 0x1f;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = r[Rn] + imm5;
            deltaCycles += CyclesIO(address, true);
            core.Chip.WriteUint8(address, r[Rt]);
        }
        // STRB (register)
        else if (opcode >> 9 == 0b0101010)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(address, true);
            core.Chip.WriteUint8(address, r[Rt]);
        }
        // STRH (immediate)
        else if (opcode >> 11 == 0b10000)
        {
            var imm5 = ((opcode >> 6) & 0x1f) << 1;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = r[Rn] + imm5;
            deltaCycles += CyclesIO(address, true);
            core.WriteUint16Unaligned(address, r[Rt]);
        }
        // STRH (register)
        else if (opcode >> 9 == 0b0101001)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rt = opcode & 0x7;
            var address = r[Rm] + r[Rn];
            deltaCycles += CyclesIO(address, true);
            core.WriteUint16Unaligned(address, r[Rt]);
        }
        // SUB (SP minus immediate)
        else if (opcode >> 7 == 0b101100001)
        {
            var imm32 = (opcode & 0x7f) << 2;
            regs.Sp -= imm32;
        }
        // SUBS (Encoding T1)
        else if (opcode >> 9 == 0b0001111)
        {
            var imm3 = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = SubFlags(core, r[Rn], imm3, !inItBlock);
        }
        // SUBS (Encoding T2)
        else if (opcode >> 11 == 0b00111)
        {
            var imm8 = opcode & 0xff;
            var Rdn = (opcode >> 8) & 0x7;
            r[Rdn] = SubFlags(core, r[Rdn], imm8, !inItBlock);
        }
        // SUBS (register)
        else if (opcode >> 9 == 0b0001101)
        {
            var Rm = (opcode >> 6) & 0x7;
            var Rn = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = SubFlags(core, r[Rn], r[Rm], !inItBlock);
        }
        // SVC
        else if (opcode >> 8 == 0b11011111)
        {
            core.PendingSVCall = true;
            core.InterruptsUpdated = true;
        }
        // SXTB
        else if (opcode >> 6 == 0b1011001001)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = unchecked((uint)SignExtend8(r[Rm]));
        }
        // SXTH
        else if (opcode >> 6 == 0b1011001000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = unchecked((uint)SignExtend16(r[Rm]));
        }
        // TST
        else if (opcode >> 6 == 0b0100001000)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rn = opcode & 0x7;
            var result = r[Rn] & r[Rm];
            regs.N = (result & 0x80000000) != 0;
            regs.Z = result == 0;
        }
        // UDF
        else if (opcode >> 8 == 0b11011110)
        {
            var imm8 = opcode & 0xff;
            if (!core.Profile.Rp2350jsQuirks)
            {
                // ARMv7-M profile: UDF is UNDEFINED, a UsageFault, UNDEFINSTR (DDI 0403E, A7.7.191)
                return -1;
            }

            core.BreakRewind = 2;
            // kept from rp2350js: UDF calls onBreak and goes on; the silicon takes a UsageFault (UNDEFINSTR)
            core.OnBreak?.Invoke(imm8);
        }
        // UXTB
        else if (opcode >> 6 == 0b1011001011)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = r[Rm] & 0xff;
        }
        // UXTH
        else if (opcode >> 6 == 0b1011001010)
        {
            var Rm = (opcode >> 3) & 0x7;
            var Rd = opcode & 0x7;
            r[Rd] = r[Rm] & 0xffff;
        }
        // Anything else: deferred to Thumb-32 or unimplemented.
        else
        {
            return -1; // sentinel: caller should try Thumb-32.
        }

        return deltaCycles;
    }

    /// <summary>
    /// BX/POP-PC write to PC: detect EXC_RETURN magic and trigger exception return
    /// when in Handler mode. Per ARMv8-M §B1.5.2, EXC_RETURN has bits [31:24]=0xff.
    /// </summary>
    public static void BxWritePC(CortexM33Core core, uint address)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (core.IsArmV7)
        {
            core.BxWritePC(address);
            return;
        }

        if (core.Regs.InHandlerMode() && address >> 24 == 0xff)
        {
            core.ExceptionReturn(address & 0x0fffffff);
        }
        else
        {
            core.Regs.Pc = address & ~1u;
        }
    }

    /// <summary>Handle NOP / YIELD / WFE / WFI / SEV hint encodings.</summary>
    private static void HandleHint(CortexM33Core core, uint opcode)
    {
        switch (opcode & 0xff)
        {
            case 0x00: // NOP
                return;
            case 0x10: // YIELD
                return;
            case 0x20: // WFE
                if (core.IsArmV7)
                {
                    core.WaitForEventArmV7();
                    return;
                }

                if (core.EventRegistered)
                {
                    core.EventRegistered = false;
                }
                else
                {
                    core.Waiting = true;
                }

                return;
            case 0x30: // WFI
                if (core.IsArmV7)
                {
                    core.WaitForInterruptArmV7();
                    return;
                }

                core.Waiting = true;
                return;
            case 0x40: // SEV
                core.FireSEV();
                return;
            default:
                return;
        }
    }
}

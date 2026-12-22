// Ported to C# from c1570/rp2350js src/cortex-m33/execute-fpu.ts at b0d4cd4494bf80ee5497934113276da66e73f954, with
// tools/rp2350-sim/setup.mjs's fix of VMOV between two core registers and a double register (coprocessor 11), changed:
// C# names and types (the halfwords and FPSCR uints, the register numbers ints); the module's Float32Array scratch is
// gone: floatToBits and bitsToFloat are FpuHelpers' Float32ArrayStore and Float32ArrayLoad, JavaScript's store and load
// of a Float32Array element; a move of a register's bits (VMOV, VLDR, VSTR, VLDM, VSTM, VPUSH, VPOP, VSEL, and the bits
// VCVT reads and writes) goes through a JavaScript number as in the TypeScript, so that a signalling NaN comes back
// quiet, as V8 gives it (but where TurboFan inlines floatToBits or bitsToFloat at that place in fpuExecute and moves
// the bits unchanged, which is not reproduced: docs/contributing/chipsim-rp2.md lists it as a known difference); an S
// register past S31, which the TypeScript's Float32Array ignores (a write) or reads as undefined (NaN, which
// floatToBits stores as 0x7fc00000), gives the same here; Math.fround, Math.abs, Math.trunc and Math.pow are
// FpuHelpers.JsFround, Math.Abs, Math.Truncate and Math.ScaleB (exact for a power of two). Moved from
// src/ChipSharp.Simulators/Rp2350/ to CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g, unchanged, to share the
// core with the ARMv7-M chips (docs/contributing/chipsim-arm.md). Nothing else: the same decoding order, flags and
// cycle counts.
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

using ChipSharp.Simulators.Rp2;

namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// rp2350js's Cortex-M33 FPU (CP10/CP11, VFPv5-SP) instruction executor.
///   Sd = (Vd &lt;&lt; 1) | D  where Vd=hw1[15:12], D=hw0[6]
///   Sn = (Vn &lt;&lt; 1) | N  where Vn=hw0[3:0],   N=hw1[7]
///   Sm = (Vm &lt;&lt; 1) | M  where Vm=hw1[3:0],    M=hw1[5]
/// </summary>
public static class ExecuteFpu
{
    // floatToBits(undefined): an S register past S31 reads as undefined, which a Float32Array stores as JavaScript's NaN
    private const uint UndefinedBits = 0x7fc00000;

    private static int GetSd(uint hw0, uint hw1) => (int)((((hw1 >> 12) & 0xf) << 1) | ((hw0 >> 6) & 1));

    private static int GetSn(uint hw0, uint hw1) => (int)(((hw0 & 0xf) << 1) | ((hw1 >> 7) & 1));

    private static int GetSm(uint hw0, uint hw1) => (int)(((hw1 & 0xf) << 1) | ((hw1 >> 5) & 1));

    /// <summary>The bits of an f32 (a number), as a Float32Array stores it (execute-fpu.ts's floatToBits).</summary>
    public static uint FloatToBits(double f) => FpuHelpers.Float32ArrayStore(f);

    /// <summary>The f32 (a number) of these bits, as a Float32Array reads it (execute-fpu.ts's bitsToFloat).</summary>
    public static double BitsToFloat(uint bits) => FpuHelpers.Float32ArrayLoad(bits);

    // regs.s[i] read as a number
    private static double ReadS(M33Registers regs, int i) => FpuHelpers.Float32ArrayLoad(LoadBits(regs, i));

    // regs.s[i] = a number
    private static void WriteS(M33Registers regs, int i, double value) =>
        StoreBits(regs, i, FpuHelpers.Float32ArrayStore(value));

    // floatToBits(regs.s[i]), a move: the element read as a number and stored again (see the header)
    // kept from rp2350js: a move sets the quiet bit of a signalling NaN; the silicon moves the bits as they are
    private static uint LoadBits(M33Registers regs, int i) =>
        i < regs.S.Length ? Through(BitConverter.SingleToUInt32Bits(regs.S[i])) : UndefinedBits;

    // regs.s[i] = bitsToFloat(bits), a move: the bits read as a number and stored again (see the header)
    private static void StoreBits(M33Registers regs, int i, uint bits)
    {
        if (i < regs.S.Length)
        {
            regs.S[i] = BitConverter.UInt32BitsToSingle(Through(bits));
        }
    }

    // A float's bits read from a Float32Array as a number and stored in one again: a signalling NaN comes back quiet,
    // all else as it was
    private static uint Through(uint bits) => FpuHelpers.Float32ArrayStore(FpuHelpers.Float32ArrayLoad(bits));

    public static int FpuExecute(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var fpscr = regs.Fpscr;
        var coproc = (hw1 >> 8) & 0xf;
        if (coproc != 10 && coproc != 11)
        {
            return -1;
        }

        // CPACR check.
        if ((core.Ppb().Cpacr & (0x3u << 20)) != 0x3u << 20)
        {
            core.Ppb().Cfsr |= 1u << 21; // NOCP
            return -1; // caller dispatches UsageFault via pendingFault
        }

        // Three-register data processing: hw0[7:4] = opc1 (VADD/VSUB opc1=0x3 with
        // hw1[6] distinguishing add/sub, VMUL opc1=0x2, VDIV opc1=0x8). Bit1 of
        // this nibble is hw0 bit6, the D bit from Sd's encoding (see getSd), not
        // part of the opcode — mask it out.
        var opc1 = (hw0 >> 4) & 0xb;

        // Three-register arithmetic: only for data-processing prefix (hw0[15:8]=0xee).
        if ((hw0 & 0xff00) == 0xee00 && (opc1 == 0x3 || opc1 == 0x2 || opc1 == 0x8))
        {
            var sd = GetSd(hw0, hw1);
            var sn = GetSn(hw0, hw1);
            var sm = GetSm(hw0, hw1);
            var a = ReadS(regs, sn);
            var b = ReadS(regs, sm);
            double result;
            if (opc1 == 0x3)
            {
                // VADD (hw1[6]=0) or VSUB (hw1[6]=1).
                var sub = (hw1 & 0x40) != 0;
                if (sub)
                {
                    FpuHelpers.F32sub(fpscr, a, b, core.FpResultScratch);
                }
                else
                {
                    FpuHelpers.F32add(fpscr, a, b, core.FpResultScratch);
                }

                result = core.FpResultScratch.Value;
                fpscr = core.FpResultScratch.Fpscr;
            }
            else if (opc1 == 0x2)
            {
                // VMUL (hw1[6]=0) or VNMUL (hw1[6]=1). The negate is a pure sign flip
                // applied after the multiply (no exception-flag change), per FPNeg §A2.2.6.
                var negate = (hw1 & 0x40) != 0;
                FpuHelpers.F32mul(fpscr, a, b, core.FpResultScratch);
                result = core.FpResultScratch.Value;
                fpscr = core.FpResultScratch.Fpscr;
                if (negate)
                {
                    result = -result;
                }
            }
            else
            {
                // VDIV.
                FpuHelpers.F32div(fpscr, a, b, core.FpResultScratch);
                result = core.FpResultScratch.Value;
                fpscr = core.FpResultScratch.Fpscr;
            }

            WriteS(regs, sd, FpuHelpers.JsFround(result));
            regs.Fpscr = fpscr;
            return 1;
        }

        // Fused multiply-add family: VFMA/VFMS (opc1=0xa) and VFNMA/VFNMS
        // (opc1=0x9), same D-bit-masked `opc1` as the three-register group above.
        // hw1[6] negates the product in both families; opc1=0x9 additionally
        // negates the addend:
        //   Sd = Sd + Sn*Sm       (VFMA,  opc1=0xa, hw1[6]=0)
        //   Sd = Sd + (-Sn)*Sm    (VFMS,  opc1=0xa, hw1[6]=1)
        //   Sd = -Sd + (-Sn)*Sm   (VFNMA, opc1=0x9, hw1[6]=1)
        //   Sd = -Sd + Sn*Sm      (VFNMS, opc1=0x9, hw1[6]=0)
        // opc1=0xa also matches VMSR (hw0=0xeee1's D-masked nibble is also 0xa),
        // so this additionally requires hw1[4]=0, the data-processing/
        // register-transfer discriminator.
        if ((hw0 & 0xff00) == 0xee00 && (opc1 == 0xa || opc1 == 0x9) && (hw1 & 0x10) == 0)
        {
            var sd = GetSd(hw0, hw1);
            var sn = GetSn(hw0, hw1);
            var sm = GetSm(hw0, hw1);
            var negateAddend = opc1 == 0x9; // VFNMA/VFNMS
            var negateProduct = (hw1 & 0x40) != 0; // VFMS/VFNMA (hw1[6]=1 in both families)
            FpuHelpers.F32fma(fpscr, ReadS(regs, sd), ReadS(regs, sn), ReadS(regs, sm), negateAddend, negateProduct,
                core.FpResultScratch);
            WriteS(regs, sd, core.FpResultScratch.Value);
            regs.Fpscr = core.FpResultScratch.Fpscr;
            return 1;
        }

        // hw0[7:4] = 0xb: VMOV imm (hw1[6]=0) or unary/misc (hw1[6]=1), only for
        // the data-processing prefix (hw0[15:8]=0xee). The group check masks OUT
        // bit6 (the D bit from Sd's encoding, see getSd) rather than comparing the
        // whole nibble. The broadened bit7/5/4 mask is also satisfied by VMRS/VMOV-Rt<->Sn
        // (register-transfer, e.g. VMRS hw0=0xeef1), so this additionally requires
        // hw1[4]=0, the data-processing/register-transfer discriminator.
        if ((hw0 & 0xff00) == 0xee00 && (hw0 & 0xb0) == 0xb0 && (hw1 & 0x10) == 0)
        {
            var op2Lo = (hw1 >> 6) & 1;
            var sd = GetSd(hw0, hw1);
            var sm = GetSm(hw0, hw1);

            if (op2Lo == 0)
            {
                // VMOV.F32 Sd, #imm. imm8 = (hw0[3:0] << 4) | hw1[3:0].
                var imm8 = ((hw0 & 0xf) << 4) | (hw1 & 0xf);
                var sign = (imm8 >> 7) & 1;
                var b = (imm8 >> 6) & 1;
                var notB = b ^ 1;
                var repB = b != 0 ? 0x1fu : 0;
                var payload = imm8 & 0x3f;
                var bits = (sign << 31) | (notB << 30) | (repB << 25) | (payload << 19);
                StoreBits(regs, sd, bits);
                return 1;
            }

            // Unary/misc: opcode = (hw0[3:0], hw1[7]).
            var opc3 = hw0 & 0xf;
            var nBit = (hw1 >> 7) & 1;
            double result;
            if (opc3 == 0 && nBit == 1)
            {
                // kept from rp2350js: VABS sets the quiet bit of a signalling NaN (the number it reads is quiet)
                result = FpuHelpers.JsFround(Math.Abs(ReadS(regs, sm)));
                WriteS(regs, sd, result);
            }
            else if (opc3 == 1 && nBit == 1)
            {
                FpuHelpers.F32sqrt(fpscr, ReadS(regs, sm), core.FpResultScratch);
                result = core.FpResultScratch.Value;
                fpscr = core.FpResultScratch.Fpscr;
                WriteS(regs, sd, result);
            }
            else if (opc3 == 1 && nBit == 0)
            {
                // kept from rp2350js: VNEG sets the quiet bit of a signalling NaN (the number it reads is quiet)
                result = FpuHelpers.JsFround(-ReadS(regs, sm));
                WriteS(regs, sd, result);
            }
            else if (opc3 == 4 || opc3 == 5)
            {
                // VCMP.F32 Sd, Sm (opc3=4) or VCMP.F32 Sd, #0.0 (opc3=5, Sm field
                // unused/must be 0). hw1[7] additionally distinguishes VCMP from the
                // signaling-NaN VCMPE form in both cases; not modeled (f32cmp treats
                // every NaN as invalid regardless of E).
                var operand2 = opc3 == 5 ? 0 : ReadS(regs, sm);
                fpscr = FpuHelpers.F32cmp(fpscr, ReadS(regs, sd), operand2);
            }
            else if (opc3 == 0 && nBit == 0)
            {
                // a move (see the header)
                StoreBits(regs, sd, LoadBits(regs, sm));
            }
            else if (opc3 == 0x8)
            {
                // VCVT.F32.{U32,S32} Sd, Sm — int-to-float. `regs.s[sm]` holds the
                // source as a bit-reinterpreted integer, not a real float value, so
                // reinterpret its bits as an integer before converting.
                // hw1[7]: 1 = signed (S32), 0 = unsigned (U32).
                var signed = (hw1 >> 7) & 1;
                var bits = LoadBits(regs, sm);
                WriteS(regs, sd, FpuHelpers.JsFround(signed != 0 ? (int)bits : (double)bits));
            }
            else if (opc3 == 0xa)
            {
                // VCVT.F32.{S32,U32} Sd, Sm, #fbits — fixed-point-to-float (the
                // "integer" form opc3=0x8 does no scaling). hw1[7]=1 signed, 0 unsigned.
                // fbits = 32 - esc, esc = 2*hw1[3:0] + hw1[5]. The source operand is
                // bit-reinterpreted from Sm; for this encoding Sm shares fields with
                // the scale so we use Sd as Sm (matches all firmware instances).
                // kept from rp2350js: hw1[7] is the size (sx: 16 or 32 bits), not the signedness (U, hw0[0]): the source
                // is always 32 bits, signed when sx is 1, and the unsigned form (opc3 0xb) is not decoded
                var signed = (hw1 >> 7) & 1;
                var esc = (int)(2 * (hw1 & 0xf) + ((hw1 >> 5) & 1));
                var fbits = 32 - esc;
                var bits = LoadBits(regs, sd);
                double intVal = signed != 0 ? (int)bits : bits;
                var scale = Math.ScaleB(1.0, fbits);
                WriteS(regs, sd, FpuHelpers.JsFround(intVal / scale));
                regs.Fpscr = fpscr;
                return 1;
            }
            else if (opc3 == 0xc || opc3 == 0xd)
            {
                // VCVT.{U32,S32}.F32 Sd, Sm — float-to-int, round-toward-zero form
                // (hw1[7]=1; the FPSCR-rounding-mode "VCVTR" form is hw1[7]=0 and isn't
                // implemented). opc3 bit0: 0=unsigned dest (U32, 0xc), 1=signed dest (S32, 0xd).
                // Per ARM FPToFixed: NaN converts to 0 (+IOC); out-of-range saturates
                // to the destination type's min/max (+IOC).
                // kept from rp2350js: VCVTR (hw1[7]=0) rounds toward zero too, and an inexact result sets no IXC
                var signed = opc3 == 0xd;
                var src = ReadS(regs, sm);
                double intVal;
                if (double.IsNaN(src))
                {
                    intVal = 0;
                    fpscr |= FpuHelpers.FPSCR_IOC;
                }
                else
                {
                    var truncated = Math.Truncate(src);
                    double min = signed ? -0x80000000L : 0;
                    double max = signed ? 0x7fffffff : 0xffffffff;
                    if (truncated < min)
                    {
                        intVal = min;
                        fpscr |= FpuHelpers.FPSCR_IOC;
                    }
                    else if (truncated > max)
                    {
                        intVal = max;
                        fpscr |= FpuHelpers.FPSCR_IOC;
                    }
                    else
                    {
                        intVal = truncated;
                    }
                }

                // Sd stores the integer result bit-reinterpreted as a float (a move: see the header).
                StoreBits(regs, sd, Js.ToUint32(intVal));
            }
            else
            {
                return -1;
            }

            regs.Fpscr = fpscr;
            return 1;
        }

        // MCRR/MRRC VMOV (two ARM regs ↔ two FP regs). hw0[7:4]=0100 (MCRR, ARM→FP)
        // or 0101 (MRRC, FP→ARM). opc1=hw1[7:4]=1, CRm=hw1[3:0] encodes the starting
        // S register. Rt2=hw0[3:0], Rt=hw1[15:12], coproc=hw1[11:8]=10.
        // setup.mjs's fix: coprocessor 11 too (VMOV Rt, Rt2, Dm and VMOV Dm, Rt, Rt2), Dm being S(2m) and S(2m+1)
        if (((hw0 & 0xfff0) == 0xec40 || (hw0 & 0xfff0) == 0xec50) && (coproc == 10 || coproc == 11))
        {
            var isLoad = (hw0 >> 4) & 1; // 0=MCRR(ARM→FP), 1=MRRC(FP→ARM)
            var rt = (int)((hw1 >> 12) & 0xf);
            var rt2 = (int)(hw0 & 0xf);
            var crm = (int)(hw1 & 0xf);
            // setup.mjs's fix: for coprocessor 11, Dm is M:CRm (M = hw1[5]), its first S register 2m
            var sn = coproc == 11 ? ((((int)(hw1 >> 5) & 1) << 4) | crm) * 2 : ((crm & 1) << 4) | ((crm >> 1) << 1);
            var sm = sn + 1;
            if (isLoad != 0)
            {
                // MRRC: FP → ARM
                regs.R[rt] = LoadBits(regs, sn);
                regs.R[rt2] = LoadBits(regs, sm);
            }
            else
            {
                // MCRR: ARM → FP
                StoreBits(regs, sn, regs.R[rt]);
                StoreBits(regs, sm, regs.R[rt2]);
            }

            return 1;
        }

        // Register-transfer group: hw0[11:8]=0xE with hw1[4]=1 (the MCR/MRC form).
        // opc_hi = hw0[7:5]: 0b111 → VMRS/VMSR (FPSCR), else VMOV Sn<->Rt.
        // The L bit hw0[4] selects direction (0 = ARM→coproc, 1 = coproc→ARM).
        if ((hw0 & 0x0f00) == 0x0e00 && (hw1 & 0x10) != 0)
        {
            var opcHi = (hw0 >> 5) & 0x7;
            var l = (hw0 >> 4) & 1;
            var rt = (int)((hw1 >> 12) & 0xf);
            if (opcHi == 0b111)
            {
                // VMRS (L=1) / VMSR (L=0).
                if (l == 1)
                {
                    if (rt == 15)
                    {
                        // VMRS APSR_nzcv, FPSCR — copy FPSCR NZCV into APSR.
                        regs.Xpsr = (regs.Xpsr & ~0xf0000000u) | (fpscr & 0xf0000000u);
                    }
                    else
                    {
                        regs.R[rt] = fpscr;
                    }
                }
                else
                {
                    regs.Fpscr = regs.R[rt];
                }

                return 2;
            }

            // VMOV Sn, Rt (L=0) / VMOV Rt, Sn (L=1). Sn is independent of Rt.
            var sn = GetSn(hw0, hw1);
            if (l == 0)
            {
                StoreBits(regs, sn, regs.R[rt]);
            }
            else
            {
                regs.R[rt] = LoadBits(regs, sn);
            }

            return 1;
        }

        // VLDR/VSTR (single or double register). Encoding: hw0 = 1110_1101_P_U_D_W_L_Rn
        // with P=1, W=0 (bits[15:8]=0xED, bit5=0). U=hw0[7] selects add/subtract,
        // D=hw0[6] is part of Sd/Dd, L=hw0[4] is load/store. (VPUSH has W=1 so is
        // excluded here.) coproc (hw1[11:8]) 0xA = single (one word), 0xB = double
        // (two words; M-profile D16 fixes D=0 so getSd() already equals 2*Dd).
        if ((hw0 & 0xff00) == 0xed00 && (hw0 & 0x20) == 0)
        {
            var isLoad = (hw0 & 0x10) != 0; // L bit
            var u = (hw0 & 0x80) != 0; // U bit (add/subtract), NOT a low Rn bit
            var sd = GetSd(hw0, hw1);
            var rn = (int)(hw0 & 0xf);
            var imm8 = hw1 & 0xff;
            var offset = imm8 << 2;
            // PC-relative uses Align(PC,4); regs.pc already reads as opcodePC+4.
            var @base = rn == 15 ? regs.Pc & ~0x3u : regs.R[rn];
            var addr = u ? @base + offset : @base - offset;
            if (isLoad)
            {
                StoreBits(regs, sd, core.Chip.ReadUint32(addr));
                if (coproc == 11)
                {
                    StoreBits(regs, sd + 1, core.Chip.ReadUint32(addr + 4));
                }
            }
            else
            {
                core.Chip.WriteUint32(addr, LoadBits(regs, sd));
                if (coproc == 11)
                {
                    core.Chip.WriteUint32(addr + 4, LoadBits(regs, sd + 1));
                }
            }

            return 2;
        }

        // VLDM/VSTM (load/store multiple single-precision registers). General form
        // that covers VPUSH/VPOP and arbitrary base registers. The 0xec/0xed prefix
        // plus coproc=10 identifies this class, EXCLUDING MCRR/MRRC (VMOV
        // two-register) which shares the prefix but has hw0[7:5]=0b010/0b11.
        // Fields: U=hw0[7], D=hw0[6], W=hw0[5], L=hw0[4], Rn=hw0[3:0];
        // hw1: Vd[15:12], coproc[11:8], imm8[7:0].
        if (((hw0 & 0xff00) == 0xec00 || (hw0 & 0xff00) == 0xed00) && coproc == 10 && ((hw0 >> 5) & 0x7) >= 0b100)
        {
            var u = (hw0 >> 7) & 1;
            var w = (hw0 >> 5) & 1;
            var isLoad = (hw0 >> 4) & 1;
            var rn = (int)(hw0 & 0xf);
            var sd = GetSd(hw0, hw1);
            var count = hw1 & 0xff;
            var addr = u != 0 ? regs.R[rn] : regs.R[rn] - count * 4;
            for (var i = 0; i < count; i++)
            {
                if (isLoad != 0)
                {
                    StoreBits(regs, sd + i, core.Chip.ReadUint32(addr));
                }
                else
                {
                    core.Chip.WriteUint32(addr, LoadBits(regs, sd + i));
                }

                addr += 4;
            }

            if (w != 0)
            {
                regs.R[rn] = u != 0 ? regs.R[rn] + count * 4 : regs.R[rn] - count * 4;
            }

            return 2;
        }

        // VPUSH/VPOP: hw0 is always 0xed2d (VPUSH) or 0xecbd (VPOP).
        if (hw0 == 0xed2d)
        {
            var sd = GetSd(hw0, hw1);
            var imm8 = hw1 & 0xff;
            var addr = regs.Sp - imm8 * 4;
            for (var i = 0; i < imm8; i++)
            {
                core.Chip.WriteUint32(addr, LoadBits(regs, sd + i));
                addr += 4;
            }

            regs.Sp -= imm8 * 4;
            return 2;
        }

        if (hw0 == 0xecbd)
        {
            var sd = GetSd(hw0, hw1);
            var imm8 = hw1 & 0xff;
            var addr = regs.Sp;
            for (var i = 0; i < imm8; i++)
            {
                StoreBits(regs, sd + i, core.Chip.ReadUint32(addr));
                addr += 4;
            }

            regs.Sp += imm8 * 4;
            return 2;
        }

        // VSEL{cc}.F32 Sd, Sn, Sm — ARMv8-M-specific conditional select: Sd = Sn if
        // cc holds, else Sm. Distinct top-level prefix (hw0[15:8]=0xfe), so it can't
        // collide with any D-bit/opc1 ambiguity above. Only 4 conditions are
        // encodable (hw0[5:4]): EQ, VS, GE, GT — evaluated against the *APSR*
        // condition flags, not FPSCR's comparison flags.
        if ((hw0 & 0xff00) == 0xfe00)
        {
            var cc = (hw0 >> 4) & 0x3;
            var sd = GetSd(hw0, hw1);
            var sn = GetSn(hw0, hw1);
            var sm = GetSm(hw0, hw1);
            bool condHolds;
            switch (cc)
            {
                case 0: // EQ
                    condHolds = regs.Z;
                    break;
                case 1: // VS
                    condHolds = regs.V;
                    break;
                case 2: // GE
                    condHolds = regs.N == regs.V;
                    break;
                default: // GT
                    condHolds = !regs.Z && regs.N == regs.V;
                    break;
            }

            // a move (see the header)
            StoreBits(regs, sd, condHolds ? LoadBits(regs, sn) : LoadBits(regs, sm));
            return 1;
        }

        return -1;
    }
}

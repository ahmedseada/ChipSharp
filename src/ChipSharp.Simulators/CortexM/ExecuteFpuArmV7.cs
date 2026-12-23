// ChipSharp's own (not a port): the FPU instructions of the Cortex-M4F profile (FPv4-SP, the ARMv7-M Architecture
// Reference Manual, Arm DDI 0403E, A6 and A7.7), on the raw bits of S0 to S31 (D0 to D15 their pairs), with Vfp32's
// arithmetic. rp2350js's FPU (ExecuteFpu.cs, the RP2350's) works on JavaScript numbers and keeps its quirks; this one
// is the ARMv7-M profiles'. CPACR's check and ExecuteFPCheck come before it (ArmV7MInstructions.Coprocessor). Where
// Renode 1.17.1's CPU gives otherwise, its result is kept and marked "Kept from Renode".
namespace ChipSharp.Simulators.CortexM;

internal static class ExecuteFpuArmV7
{
    /// <summary>One instruction in the coprocessor space of CP10 or CP11 (A5.3.18): -1 for an UNDEFINED encoding.</summary>
    public static int Execute(CortexM33Core core, uint hw0, uint hw1)
    {
        if ((hw0 & 0xef00) == 0xee00)
        {
            if ((hw0 & 0x1000) != 0)
            {
                return -1; // the T2 space (hw0 0xfe00): FPv5's VSEL, VMAXNM, VRINT, VCVTA, not FPv4-SP's
            }

            return (hw1 & 0x10) == 0 ? DataProcessing(core, hw0, hw1) : Transfer(core, hw0, hw1);
        }

        if ((hw0 & 0xee00) == 0xec00 && (hw0 & 0x1000) == 0)
        {
            return (hw0 & 0x1e0) == 0x040 ? Transfer64(core, hw0, hw1) : LoadStore(core, hw0, hw1);
        }

        return -1;
    }

    private static uint S(M33Registers regs, int i) => BitConverter.SingleToUInt32Bits(regs.S[i]);

    private static void S(M33Registers regs, int i, uint bits) => regs.S[i] = BitConverter.UInt32BitsToSingle(bits);

    // the floating-point data processing instructions (A6.4)
    private static int DataProcessing(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        if ((hw1 & 0x100) != 0)
        {
            return -1; // double precision: FPv4-SP has none
        }

        var d = (int)(((hw1 >> 12) & 0xf) << 1 | (hw0 >> 6) & 1);
        var n = (int)((hw0 & 0xf) << 1 | (hw1 >> 7) & 1);
        var m = (int)((hw1 & 0xf) << 1 | (hw1 >> 5) & 1);
        var opc1 = ((hw0 >> 5) & 4) | ((hw0 >> 4) & 3); // bits 23, 21, 20
        var op = (hw1 >> 6) & 1;
        var fpscr = regs.Fpscr;
        uint result;
        switch (opc1)
        {
            case 0:
            {
                // VMLA, VMLS: Sd + (Sn × Sm), the product negated for VMLS, each step rounded
                var product = Vfp32.Mul(S(regs, n), S(regs, m), ref fpscr);
                result = Vfp32.Add(S(regs, d), op != 0 ? product ^ 0x80000000 : product, ref fpscr);
                break;
            }

            case 1:
            {
                // VNMLS (op 0): -Sd + product; VNMLA (op 1): -Sd - product
                var product = Vfp32.Mul(S(regs, n), S(regs, m), ref fpscr);
                result = Vfp32.Add(S(regs, d) ^ 0x80000000, op != 0 ? product ^ 0x80000000 : product, ref fpscr);
                break;
            }

            case 2:
                // VMUL, VNMUL (the product negated)
                result = Vfp32.Mul(S(regs, n), S(regs, m), ref fpscr);
                if (op != 0)
                {
                    result ^= 0x80000000;
                }

                break;
            case 3:
                // VADD, VSUB
                result = op == 0 ? Vfp32.Add(S(regs, n), S(regs, m), ref fpscr) : Vfp32.Sub(S(regs, n), S(regs, m), ref fpscr);
                break;
            case 4:
                if (op != 0)
                {
                    return -1;
                }

                result = Vfp32.Div(S(regs, n), S(regs, m), ref fpscr); // VDIV
                break;
            case 5:
                // VFNMS (op 0): -Sd + Sn × Sm; VFNMA (op 1): -Sd - Sn × Sm, fused
                result = Vfp32.MulAdd(S(regs, d) ^ 0x80000000, op != 0 ? S(regs, n) ^ 0x80000000 : S(regs, n), S(regs, m), ref fpscr);
                break;
            case 6:
                // VFMA (op 0), VFMS (op 1): Sd ± Sn × Sm, fused
                result = Vfp32.MulAdd(S(regs, d), op != 0 ? S(regs, n) ^ 0x80000000 : S(regs, n), S(regs, m), ref fpscr);
                break;
            default:
                return Other(core, hw0, hw1, d, m);
        }

        S(regs, d, result);
        regs.Fpscr = fpscr;
        return 1;
    }

    // opc1 1x11 (A6.4): VMOV immediate and register, VABS, VNEG, VSQRT, VCVTB, VCVTT, VCMP, VCMPE, the VCVTs
    private static int Other(CortexM33Core core, uint hw0, uint hw1, int d, int m)
    {
        var regs = core.Regs;
        var fpscr = regs.Fpscr;
        var opc2 = hw0 & 0xf;
        var opc3 = (hw1 >> 6) & 3;
        if ((opc3 & 1) == 0)
        {
            // VMOV (immediate): VFPExpandImm of imm4H:imm4L (A6.4.1)
            var imm8 = (hw0 & 0xf) << 4 | (hw1 & 0xf);
            var b = (imm8 >> 6) & 1;
            S(regs, d, (imm8 >> 7) << 31 | (b ^ 1) << 30 | (b != 0 ? 0x1fu << 25 : 0) | ((imm8 >> 4) & 3) << 23 | (imm8 & 0xf) << 19);
            return 1;
        }

        var sm = S(regs, m);
        switch (opc2)
        {
            case 0:
                // VMOV (register), VABS: the bits, the sign cleared for VABS
                S(regs, d, opc3 == 3 ? sm & 0x7fffffff : sm);
                return 1;
            case 1:
                if (opc3 == 1)
                {
                    S(regs, d, sm ^ 0x80000000); // VNEG
                    return 1;
                }

                S(regs, d, Vfp32.Sqrt(sm, ref fpscr)); // VSQRT
                break;
            case 2:
            {
                // VCVTB, VCVTT (T: hw1[7]) half precision to single
                var half = (hw1 & 0x80) != 0 ? sm >> 16 : sm & 0xffff;
                S(regs, d, Vfp32.HalfToSingle(half, (fpscr & (1u << 26)) != 0, ref fpscr));
                break;
            }

            case 3:
            {
                // VCVTB, VCVTT single to half precision, into the bottom or top half of Sd
                var half = Vfp32.SingleToHalf(sm, (fpscr & (1u << 26)) != 0, ref fpscr);
                var old = S(regs, d);
                S(regs, d, (hw1 & 0x80) != 0 ? (old & 0xffff) | half << 16 : (old & 0xffff0000) | half);
                break;
            }

            case 4:
            case 5:
            {
                // VCMP, VCMPE (E: hw1[7]), with Sm or with +0.0
                var nzcv = Vfp32.Compare(S(regs, d), opc2 == 5 ? 0u : sm, (hw1 & 0x80) != 0, ref fpscr);
                fpscr = (fpscr & 0x0fffffff) | nzcv << 28;
                break;
            }

            case 8:
            {
                // VCVT to single from a signed (hw1[7] set) or unsigned integer, the FPSCR's rounding
                var signed = (hw1 & 0x80) != 0;
                S(regs, d, Vfp32.FromFixed(sm, 32, 0, !signed, ref fpscr));
                break;
            }

            case 10:
            case 11:
            case 14:
            case 15:
            {
                // VCVT between single and fixed point: 16 (sx 0) or 32 bits, signed or unsigned (opc2's bit 0),
                // to fixed (opc2's bit 2) rounding toward zero; the operand and result in Sd
                var width = (hw1 & 0x80) != 0 ? 32 : 16;
                var imm5 = (int)((hw1 & 0xf) << 1 | (hw1 >> 5) & 1);
                var fractionBits = width - imm5;
                var unsigned = (opc2 & 1) != 0;
                if (fractionBits < 0)
                {
                    return -1;
                }

                var sd = S(regs, d);
                if ((opc2 & 4) != 0)
                {
                    if (width == 16 && fractionBits == 0 && (sd & 0x7f800000) == 0 && (sd & 0x7fffff) != 0
                        && (fpscr & (1u << 24)) == 0)
                    {
                        // kept from Renode: to a 16-bit fixed-point value with no fraction bits, a subnormal operand
                        // raises UFC
                        fpscr |= Vfp32.Ufc;
                    }

                    var value = Vfp32.ToFixed(sd, width, fractionBits, unsigned, true, ref fpscr);
                    S(regs, d, width == 16 ? unsigned ? value & 0xffff : (uint)(short)value : value);
                }
                else
                {
                    S(regs, d, Vfp32.FromFixed(sd, width, fractionBits, unsigned, ref fpscr));
                }

                break;
            }

            case 12:
            case 13:
                // VCVT (hw1[7] set: toward zero) or VCVTR (the FPSCR's rounding) to an unsigned (12) or signed integer
                S(regs, d, Vfp32.ToFixed(sm, 32, 0, opc2 == 12, (hw1 & 0x80) != 0, ref fpscr));
                break;
            default:
                return -1; // VCVT between double and single precision, and the unallocated ones
        }

        regs.Fpscr = fpscr;
        return 1;
    }

    // 8, 16 and 32-bit transfers (A6.6): VMOV between a core register and an S register, VMRS, VMSR
    private static int Transfer(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var a = (hw0 >> 5) & 7;
        var load = (hw0 & 0x10) != 0;
        var rt = (int)((hw1 >> 12) & 0xf);
        if ((hw1 & 0x100) != 0)
        {
            return -1; // to or from a scalar (CP11): not decoded here
        }

        if (a == 0)
        {
            var n = (int)((hw0 & 0xf) << 1 | (hw1 >> 7) & 1);
            if (load)
            {
                regs.R[rt] = S(regs, n);
            }
            else
            {
                S(regs, n, regs.R[rt]);
            }

            return 1;
        }

        if (a == 7 && (hw0 & 0xf) == 1)
        {
            if (load)
            {
                // VMRS: Rt = FPSCR, or APSR's NZCV from it for Rt 15
                if (rt == 15)
                {
                    regs.Xpsr = (regs.Xpsr & 0x0fffffff) | (regs.Fpscr & 0xf0000000);
                }
                else
                {
                    regs.R[rt] = regs.Fpscr;
                }
            }
            else
            {
                // VMSR: kept from Renode, all 32 bits kept (FPv4-SP's FPSCR has N, Z, C, V, AHP, DN, FZ, RMode, IDC and
                // the cumulative flags alone, A2.5.2)
                regs.Fpscr = regs.R[rt];
            }

            return 1;
        }

        return -1;
    }

    // 64-bit transfers (A6.7): VMOV between two core registers and two S registers (CP10) or a D register (CP11)
    private static int Transfer64(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var load = (hw0 & 0x10) != 0;
        var rt = (int)((hw1 >> 12) & 0xf);
        var rt2 = (int)(hw0 & 0xf);
        var vm = (int)(hw1 & 0xf);
        var mBit = (int)((hw1 >> 5) & 1);
        var first = (hw1 & 0x100) != 0 ? (mBit << 4 | vm) * 2 : vm << 1 | mBit;
        if (first > 30)
        {
            return -1;
        }

        if (load)
        {
            regs.R[rt] = S(regs, first);
            regs.R[rt2] = S(regs, first + 1);
        }
        else
        {
            S(regs, first, regs.R[rt]);
            S(regs, first + 1, regs.R[rt2]);
        }

        return 1;
    }

    // extension register loads and stores (A6.5): VLDR, VSTR, VLDM, VSTM, VPUSH, VPOP; S registers (CP10) or D (CP11)
    private static int LoadStore(CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var p = (hw0 & 0x100) != 0;
        var u = (hw0 & 0x80) != 0;
        var w = (hw0 & 0x20) != 0;
        var load = (hw0 & 0x10) != 0;
        var rn = (int)(hw0 & 0xf);
        var isDouble = (hw1 & 0x100) != 0;
        var imm8 = hw1 & 0xff;
        var first = isDouble
            ? (int)(((hw0 >> 6) & 1) << 4 | (hw1 >> 12) & 0xf) * 2
            : (int)(((hw1 >> 12) & 0xf) << 1 | (hw0 >> 6) & 1);
        var @base = rn == 15 ? (regs.Pc & ~3u) : regs.R[rn];
        if (p && !w)
        {
            // VLDR, VSTR: one register at Rn ± imm8 × 4
            var address = u ? @base + imm8 * 4 : @base - imm8 * 4;
            Transfer(core, load, first, isDouble ? 2 : 1, address);
            return 1;
        }

        if (p == u || (rn == 15 && w))
        {
            return -1;
        }

        // VLDM, VSTM: increment after (P 0, U 1) or decrement before with writeback (P 1, U 0, W 1)
        var words = (int)imm8;
        if (words == 0 || first + words > 32 || (isDouble && (words & 1) != 0))
        {
            return -1;
        }

        var start = u ? @base : @base - imm8 * 4;
        if (w)
        {
            regs.R[rn] = u ? @base + imm8 * 4 : @base - imm8 * 4;
        }

        Transfer(core, load, first, words, start);
        return 1;
    }

    private static void Transfer(CortexM33Core core, bool load, int first, int words, uint address)
    {
        var regs = core.Regs;
        for (var i = 0; i < words; i++)
        {
            if (load)
            {
                S(regs, first + i, core.Chip.ReadUint32(address + (uint)(i * 4)));
            }
            else
            {
                core.Chip.WriteUint32(address + (uint)(i * 4), S(regs, first + i));
            }
        }
    }
}

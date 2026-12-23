// The Cortex-M4F's FPU instructions (FPv4-SP, DDI 0403E A6): data processing, conversions, compares, moves, loads and
// stores, VMRS and VMSR; D registers only as pairs of S registers (loads, stores, moves). The registers start from
// special values (zeros, infinities, NaNs quiet and signalling, subnormals, the largest and smallest normals) or random
// bits, the FPSCR from a random rounding mode, FZ, DN, AHP and flags.
namespace ArmV7MDiff;

internal sealed partial class RandomProgram
{
    private static readonly uint[] SpecialFloats =
    [
        0x00000000, 0x80000000, 0x3f800000, 0xbf800000, 0x7f800000, 0xff800000, 0x7fc00000, 0xffc00000, 0x7f800001,
        0xff800001, 0x7fa00000, 0x00000001, 0x80000001, 0x007fffff, 0x807fffff, 0x00800000, 0x80800000, 0x7f7fffff,
        0xff7fffff, 0x3f000000, 0x40000000, 0x4b000000, 0x4f000000, 0xcf000000, 0x4effffff, 0xcf000001, 0x47800000,
        0x477fe000, 0x38800000, 0x33800000, 0x3eaaaaab, 0x40490fdb, 0x5f000000, 0xdf000000, 0x4f800000, 0x3fc00000,
    ];

    private uint RandomFloat() => r.Next(3) == 0 ? (uint)r.NextInt64(1L << 32)
        : r.Next(4) == 0 ? (uint)(r.Next(256) << 23 | r.Next(0x800000)) | (r.Next(2) == 0 ? 0x80000000u : 0)
        : SpecialFloats[r.Next(SpecialFloats.Length)];

    private uint RandomFpscr()
    {
        var value = (uint)r.Next(4) << 22; // RMode
        if (r.Next(3) == 0)
        {
            value |= 1u << 24; // FZ
        }

        if (r.Next(3) == 0)
        {
            value |= 1u << 25; // DN
        }

        if (r.Next(3) == 0)
        {
            value |= 1u << 26; // AHP
        }

        value |= (uint)r.Next(16) << 28; // NZCV
        value |= (uint)(r.Next(2) == 0 ? r.Next(0x20) : 0); // IOC, DZC, OFC, UFC, IXC
        value |= (uint)(r.Next(4) == 0 ? 0x80 : 0); // IDC
        return value;
    }

    private uint Sreg() => (uint)r.Next(32);

    private void FpuInstruction()
    {
        var sd = Sreg();
        var sn = Sreg();
        var sm = Sreg();
        var vd = sd >> 1;
        var d = sd & 1;
        var vn = sn >> 1;
        var n = sn & 1;
        var vm = sm >> 1;
        var m = sm & 1;
        // no double-precision data processing: Renode's cortex-m4f runs it (and has D16 to D31), FPv4-SP and the
        // profile do not (README.md, "Known differences")
        var size = 0u;
        var cp = 0xa00u | size << 8;
        switch (r.Next(16))
        {
            case 0:
            case 1:
            case 2:
            {
                // VMLA, VMLS, VNMLA, VNMLS, VMUL, VNMUL, VADD, VSUB, VDIV, VFNMA, VFNMS, VFMA, VFMS
                var opc1 = new uint[] { 0, 1, 2, 3, 8, 9, 10 }[r.Next(7)];
                var op = (uint)r.Next(2);
                if (opc1 == 8)
                {
                    op = 0;
                }

                Emit32(0xee00 | opc1 << 4 | d << 6 | vn, vd << 12 | cp | n << 7 | op << 6 | m << 5 | vm);
                break;
            }

            case 3:
                // VMOV (immediate)
                Emit32(0xeeb0 | d << 6 | (uint)r.Next(16), vd << 12 | cp | (uint)r.Next(16));
                break;
            case 4:
            case 5:
            {
                // VMOV (register), VABS, VNEG, VSQRT; VCVTB, VCVTT; VCMP, VCMPE (with 0)
                var forms = new (uint Opc2, uint Opc3)[] { (0, 1), (0, 3), (1, 1), (1, 3), (2, 1), (2, 3), (3, 1), (3, 3), (4, 1), (4, 3), (5, 1), (5, 3) };
                var (opc2, opc3) = forms[r.Next(forms.Length)];
                if (opc2 == 5)
                {
                    vm = 0;
                    m = 0;
                }

                Emit32(0xeeb0 | d << 6 | opc2, vd << 12 | cp | opc3 << 6 | m << 5 | vm);
                break;
            }

            case 6:
            {
                // VCVT between floating point and integer (VCVTR: the FPSCR's rounding)
                var forms = new (uint Opc2, uint Opc3)[] { (8, 1), (8, 3), (12, 1), (12, 3), (13, 1), (13, 3) };
                var (opc2, opc3) = forms[r.Next(forms.Length)];
                Emit32(0xeeb0 | d << 6 | opc2, vd << 12 | cp | opc3 << 6 | m << 5 | vm);
                break;
            }

            case 7:
            {
                // VCVT between floating point and fixed point: 16 or 32 bits, signed or unsigned, fbits
                var opc2 = new uint[] { 10, 11, 14, 15 }[r.Next(4)];
                var sx = (uint)r.Next(2);
                var bits = sx == 0 ? 16 : 32;
                var imm = (uint)(bits - r.Next(bits == 16 ? 0 : 1, bits + 1) & 0x1f);
                Emit32(0xeeb0 | d << 6 | opc2, vd << 12 | cp | sx << 7 | 1u << 6 | (imm & 1) << 5 | imm >> 1);
                break;
            }

            case 8:
                // VMOV between a core register and an S register
                Emit32(0xee00 | (uint)r.Next(2) << 4 | vn, (uint)Reg() << 12 | 0xa10 | n << 7);
                break;
            case 9:
            {
                // VMOV between two core registers and two S registers, or a D register
                var rt = (uint)Reg();
                var rt2 = (uint)Reg();
                var load = (uint)r.Next(2);
                if (load == 1 && rt2 == rt)
                {
                    rt2 = (rt + 1) % 13;
                }

                if (r.Next(2) == 0)
                {
                    if (sm == 31)
                    {
                        sm = 30;
                    }

                    Emit32(0xec40 | load << 4 | rt2, rt << 12 | 0xa10 | (sm & 1) << 5 | sm >> 1);
                }
                else
                {
                    Emit32(0xec40 | load << 4 | rt2, rt << 12 | 0xb10 | (uint)r.Next(16));
                }

                break;
            }

            case 10:
            {
                // VMRS, VMSR (FPSCR); VMRS APSR_nzcv
                var rt = r.Next(4) == 0 ? 15u : (uint)Reg();
                if (r.Next(3) == 0 && rt != 15)
                {
                    Emit32(0xeee1, rt << 12 | 0xa10);
                }
                else
                {
                    Emit32(0xeef1, rt << 12 | 0xa10);
                }

                break;
            }

            case 11:
            case 12:
            {
                // VLDR, VSTR (a word-aligned base, or not)
                var rn = (uint)Reg();
                var double64 = r.Next(4) == 0;
                Emit32(0xed00 | (uint)r.Next(2) << 7 | (double64 ? 0 : d) << 6 | (uint)r.Next(2) << 4 | rn,
                    (double64 ? (uint)r.Next(16) : vd) << 12 | (double64 ? 0xb00u : 0xa00u) | (uint)r.Next(64));
                break;
            }

            case 13:
            {
                // VLDM, VSTM (increment after, with writeback or not; decrement before with writeback), VPUSH, VPOP
                var rn = r.Next(3) == 0 ? 13u : (uint)Reg();
                var mode = r.Next(3);
                var (p, u, w) = mode switch { 0 => (0u, 1u, 0u), 1 => (0u, 1u, 1u), _ => (1u, 0u, 1u) };
                if (r.Next(3) == 0)
                {
                    var first = (uint)r.Next(16);
                    var count = (uint)r.Next(1, (int)Math.Min(16 - first, 4) + 1);
                    Emit32(0xec00 | p << 8 | u << 7 | w << 5 | (uint)r.Next(2) << 4 | rn, first << 12 | 0xb00 | count * 2);
                }
                else
                {
                    var count = (uint)r.Next(1, (int)Math.Min(32 - sd, 6) + 1);
                    Emit32(0xec00 | p << 8 | u << 7 | d << 6 | w << 5 | (uint)r.Next(2) << 4 | rn, vd << 12 | 0xa00 | count);
                }

                break;
            }

            default:
                // VCMP, VCMPE (registers)
                Emit32(0xeeb4 | d << 6, vd << 12 | cp | (uint)r.Next(2) << 7 | 1u << 6 | m << 5 | vm);
                break;
        }
    }
}

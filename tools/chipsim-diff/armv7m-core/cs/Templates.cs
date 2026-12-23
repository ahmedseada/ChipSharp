// The integer instruction templates (DDI 0403E, A5.2 and A5.3): each writes one valid encoding with random fields,
// SP and PC only where the architecture allows them, the DSP extension's on the Cortex-M4F alone.
namespace ArmV7MDiff;

internal sealed partial class RandomProgram
{
    private void Thumb16()
    {
        switch (r.Next(22))
        {
            case 0:
                Emit16((uint)r.Next(3) << 11 | (uint)r.Next(32) << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // LSL, LSR, ASR #imm
                break;
            case 1:
                Emit16(0x1800 | (uint)r.Next(4) << 9 | (uint)LowReg() << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // ADD, SUB reg, imm3
                break;
            case 2:
            case 3:
                Emit16(0x2000 | (uint)r.Next(4) << 11 | (uint)LowReg() << 8 | (uint)r.Next(256)); // MOV, CMP, ADD, SUB #imm8
                break;
            case 4:
            case 5:
                Emit16(0x4000 | (uint)r.Next(16) << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // data processing
                break;
            case 6:
            {
                // ADD, CMP, MOV with high registers (not SP or PC; CMP not both low)
                var op = (uint)r.Next(3);
                var rm = (uint)RegOrLr();
                var rd = (uint)RegOrLr();
                if (op == 1 && rm < 8 && rd < 8)
                {
                    rd = 8 + rd % 5;
                }

                if (rd > 12 && op != 1)
                {
                    rd = 14;
                }

                Emit16(0x4400 | op << 8 | (rd & 8) << 4 | rm << 3 | (rd & 7));
                break;
            }

            case 7:
                Emit16(0x4800 | (uint)LowReg() << 8 | (uint)r.Next(256)); // LDR literal
                break;
            case 8:
            case 9:
                Emit16(0x5000 | (uint)r.Next(8) << 9 | (uint)LowReg() << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // load/store register
                break;
            case 10:
            case 11:
                Emit16(0x6000 | (uint)r.Next(4) << 11 | (uint)r.Next(32) << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // STR, LDR, STRB, LDRB #imm
                break;
            case 12:
                Emit16(0x8000 | (uint)r.Next(2) << 11 | (uint)r.Next(32) << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // STRH, LDRH #imm
                break;
            case 13:
                Emit16(0x9000 | (uint)r.Next(2) << 11 | (uint)LowReg() << 8 | (uint)r.Next(64)); // STR, LDR [SP, #imm]
                break;
            case 14:
                Emit16(0xa000 | (uint)r.Next(2) << 11 | (uint)LowReg() << 8 | (uint)r.Next(256)); // ADR, ADD Rd, SP, #imm
                break;
            case 15:
                Emit16(0xb200 | (uint)r.Next(4) << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // SXTH, SXTB, UXTH, UXTB
                break;
            case 16:
                Emit16(0xba00 | (uint)new[] { 0, 1, 3 }[r.Next(3)] << 6 | (uint)LowReg() << 3 | (uint)LowReg()); // REV, REV16, REVSH
                break;
            case 17:
                if (r.Next(2) == 0)
                {
                    Emit16(0xb400 | (uint)r.Next(1, 512)); // PUSH, with LR or not
                }
                else
                {
                    Emit16(0xbc00 | (uint)r.Next(1, 256)); // POP, without the PC
                }

                break;
            case 18:
            {
                // STM (Rn not in the list, or its lowest), LDM
                var rn = LowReg();
                var list = (uint)r.Next(1, 256);
                var load = r.Next(2);
                if (load == 0 && (list & (1u << rn)) != 0 && (list & ((1u << rn) - 1)) != 0)
                {
                    list &= ~(1u << rn);
                    if (list == 0)
                    {
                        list = 1u << ((rn + 1) & 7);
                    }
                }

                Emit16(0xc000 | (uint)load << 11 | (uint)rn << 8 | list);
                break;
            }

            case 19:
                if (!InIt)
                {
                    Emit16(0xd000 | (uint)r.Next(14) << 8 | Forward8()); // B<cond>, forward
                }
                else if (LastInIt)
                {
                    Emit16(0xe000 | Forward8()); // B, the IT block's last
                }
                else
                {
                    Emit16(0xbf00);
                }

                break;
            case 20:
                if (!InIt)
                {
                    // CBZ, CBNZ
                    Emit16(0xb100 | (uint)r.Next(2) << 11 | (uint)r.Next(2) << 9 | (uint)r.Next(1, 32) << 3 | (uint)LowReg());
                }
                else
                {
                    Emit16(0xbf10); // YIELD
                }

                break;
            default:
                if (!InIt || LastInIt)
                {
                    Emit16(0xe000 | Forward8()); // B, forward
                }
                else
                {
                    Emit16(0xbf00);
                }

                break;
        }
    }

    // a small forward branch offset (halfwords), now and then 0 (the next instruction but one) or backward
    private uint Forward8() => r.Next(10) == 0 ? (uint)(256 - r.Next(1, 6)) & 0xff : (uint)r.Next(0, 12);

    private void Thumb32()
    {
        switch (r.Next(20))
        {
            case 0:
            case 1:
                ModifiedImmediate();
                break;
            case 2:
                PlainImmediate();
                break;
            case 3:
            case 4:
                ShiftedRegister();
                break;
            case 5:
            case 6:
                DataProcessingRegister();
                break;
            case 7:
                Multiply();
                break;
            case 8:
                LongMultiply();
                break;
            case 9:
            case 10:
            case 11:
                LoadStoreSingle();
                break;
            case 12:
                LoadStoreMultiple();
                break;
            case 13:
                LoadStoreDual();
                break;
            case 14:
                Exclusive();
                break;
            case 15:
                Branch32();
                break;
            case 16:
                SpecialRegister();
                break;
            case 17:
                // NOP.W, YIELD.W, DSB, DMB, ISB, CLREX
                switch (r.Next(4))
                {
                    case 0:
                        Emit32(0xf3af, 0x8000 | (uint)r.Next(2));
                        break;
                    case 1 when !InIt:
                        Emit32(0xf3bf, 0x8f2f);
                        break;
                    default:
                        Emit32(0xf3bf, 0x8f4f | (uint)r.Next(3) << 4);
                        break;
                }

                break;
            default:
                ModifiedImmediate();
                break;
        }
    }

    private void ModifiedImmediate()
    {
        var ops = new uint[] { 0, 1, 2, 3, 4, 8, 10, 11, 13, 14 };
        var op = ops[r.Next(ops.Length)];
        var s = (uint)r.Next(2);
        var rn = (uint)Reg();
        var rd = (uint)Reg();
        if (op is 0 or 4 or 8 or 13 && s == 1 && r.Next(3) == 0)
        {
            rd = 15; // TST, TEQ, CMN, CMP
        }

        if (op is 2 or 3 && r.Next(3) == 0)
        {
            rn = 15; // MOV, MVN
        }

        var imm12 = (uint)r.Next(4096);
        Emit32(0xf000 | (imm12 >> 11) << 10 | op << 5 | s << 4 | rn, ((imm12 >> 8) & 7) << 12 | rd << 8 | (imm12 & 0xff));
    }

    private void PlainImmediate()
    {
        var rd = (uint)Reg();
        var rn = (uint)Reg();
        var imm12 = (uint)r.Next(4096);
        switch (r.Next(dsp ? 9 : 8))
        {
            case 0:
            case 1:
                // ADDW, SUBW (Rn 15: ADR)
                if (r.Next(4) == 0)
                {
                    rn = 15;
                }

                Emit32(0xf200 | (imm12 >> 11) << 10 | (r.Next(2) == 0 ? 0u : 0xa0u) | rn, ((imm12 >> 8) & 7) << 12 | rd << 8 | (imm12 & 0xff));
                break;
            case 2:
            {
                // MOVW, MOVT
                var imm16 = (uint)r.Next(65536);
                Emit32(0xf240 | (r.Next(2) == 0 ? 0u : 0x80u) | ((imm16 >> 11) & 1) << 10 | imm16 >> 12, ((imm16 >> 8) & 7) << 12 | rd << 8 | (imm16 & 0xff));
                break;
            }

            case 3:
            case 4:
            {
                // SSAT, USAT (LSL or ASR by 1 to 31)
                var asr = (uint)r.Next(2);
                var shift = asr == 1 ? (uint)r.Next(1, 32) : (uint)r.Next(32);
                var unsigned = (uint)r.Next(2);
                Emit32(0xf300 | unsigned << 7 | asr << 5 | rn, (shift >> 2) << 12 | rd << 8 | (shift & 3) << 6 | (uint)r.Next(32));
                break;
            }

            case 5:
            {
                // SBFX, UBFX
                var lsb = (uint)r.Next(32);
                var width = (uint)r.Next(1, 33 - (int)lsb);
                Emit32(0xf340 | (uint)r.Next(2) << 7 | rn, (lsb >> 2) << 12 | rd << 8 | (lsb & 3) << 6 | (width - 1));
                break;
            }

            case 6:
            case 7:
            {
                // BFI, BFC (Rn 15)
                var lsb = (uint)r.Next(32);
                var msb = (uint)r.Next((int)lsb, 32);
                if (r.Next(4) == 0)
                {
                    rn = 15;
                }

                Emit32(0xf360 | rn, (lsb >> 2) << 12 | rd << 8 | (lsb & 3) << 6 | msb);
                break;
            }

            default:
                // SSAT16, USAT16
                Emit32(0xf320 | (uint)r.Next(2) << 7 | rn, rd << 8 | (uint)r.Next(16));
                break;
        }
    }

    private void ShiftedRegister()
    {
        var ops = dsp ? new uint[] { 0, 1, 2, 3, 4, 6, 8, 10, 11, 13, 14 } : [0, 1, 2, 3, 4, 8, 10, 11, 13, 14];
        var op = ops[r.Next(ops.Length)];
        var s = op == 6 ? 0u : (uint)r.Next(2);
        var rn = (uint)Reg();
        var rd = (uint)Reg();
        var rm = (uint)Reg();
        if (op is 0 or 4 or 8 or 13 && s == 1 && r.Next(3) == 0)
        {
            rd = 15;
        }

        if (op is 2 or 3 && r.Next(3) == 0)
        {
            rn = 15;
        }

        var amount = (uint)r.Next(32);
        var type = op == 6 ? (uint)r.Next(2) << 1 : (uint)r.Next(4);
        Emit32(0xea00 | op << 5 | s << 4 | rn, (amount >> 2) << 12 | rd << 8 | (amount & 3) << 6 | type << 4 | rm);
    }

    private void DataProcessingRegister()
    {
        var rn = (uint)Reg();
        var rd = (uint)Reg();
        var rm = (uint)Reg();
        switch (r.Next(dsp ? 6 : 3))
        {
            case 0:
                // LSL, LSR, ASR, ROR (register)
                Emit32(0xfa00 | (uint)r.Next(8) << 4 | rn, 0xf000 | rd << 8 | rm);
                break;
            case 1:
            {
                // SXTH, UXTH, SXTB, UXTB (and SXTAH, UXTAH, SXTB16, UXTB16, SXTAB16, UXTAB16, SXTAB, UXTAB)
                var op = dsp ? (uint)r.Next(6) : new uint[] { 0, 1, 4, 5 }[r.Next(4)];
                if (!dsp || r.Next(2) == 0)
                {
                    rn = 15;
                }

                Emit32(0xfa00 | op << 4 | rn, 0xf080 | rd << 8 | (uint)r.Next(4) << 4 | rm);
                break;
            }

            case 2:
            {
                // REV, REV16, RBIT, REVSH, CLZ (Rm in both fields)
                var clz = r.Next(5) == 0;
                Emit32(clz ? 0xfab0 | rm : 0xfa90 | rm, 0xf080 | rd << 8 | (clz ? 0u : (uint)r.Next(4) << 4) | rm);
                break;
            }

            case 3:
            case 4:
            {
                // the parallel additions and subtractions
                var op = new uint[] { 0, 1, 2, 4, 5, 6 }[r.Next(6)];
                var prefix = new uint[] { 0, 1, 2, 4, 5, 6 }[r.Next(6)];
                Emit32(0xfa80 | op << 4 | rn, 0xf000 | rd << 8 | prefix << 4 | rm);
                break;
            }

            default:
                // QADD, QDADD, QSUB, QDSUB, SEL
                if (r.Next(4) == 0)
                {
                    Emit32(0xfaa0 | rn, 0xf080 | rd << 8 | rm);
                }
                else
                {
                    Emit32(0xfa80 | rn, 0xf080 | rd << 8 | (uint)r.Next(4) << 4 | rm);
                }

                break;
        }
    }

    private void Multiply()
    {
        var rn = (uint)Reg();
        var rd = (uint)Reg();
        var rm = (uint)Reg();
        var ra = r.Next(3) == 0 ? 15u : (uint)Reg();
        if (!dsp)
        {
            // MUL, MLA, MLS
            var mls = r.Next(3) == 0;
            Emit32(0xfb00 | rn, (mls ? (uint)Reg() : ra) << 12 | rd << 8 | (mls ? 0x10u : 0) | rm);
            return;
        }

        var op1 = (uint)r.Next(8);
        uint op2 = op1 switch
        {
            0 => ra == 15 ? 0u : (uint)r.Next(2),
            1 => (uint)r.Next(4),
            7 => 0,
            _ => (uint)r.Next(2),
        };
        if ((op1 == 6 || (op1 == 0 && op2 == 1)) && ra == 15)
        {
            ra = (uint)Reg(); // SMMLS and MLS take Ra
        }

        Emit32(0xfb00 | op1 << 4 | rn, ra << 12 | rd << 8 | op2 << 4 | rm);
    }

    private void LongMultiply()
    {
        var rn = (uint)Reg();
        var rm = (uint)Reg();
        var lo = (uint)Reg();
        var hi = (uint)Reg();
        if (hi == lo)
        {
            hi = (lo + 1) % 13;
        }

        var forms = dsp
            ? new (uint, uint)[] { (0, 0), (2, 0), (4, 0), (6, 0), (1, 15), (3, 15), (4, 8), (4, 9), (4, 10), (4, 11), (4, 12), (4, 13), (5, 12), (5, 13), (6, 6) }
            : [(0, 0), (2, 0), (4, 0), (6, 0), (1, 15), (3, 15)];
        var (op1, op2) = forms[r.Next(forms.Length)];
        if (op2 == 15)
        {
            Emit32(0xfb80 | op1 << 4 | rn, 0xf000 | lo << 8 | 0xf0 | rm); // SDIV, UDIV
        }
        else
        {
            Emit32(0xfb80 | op1 << 4 | rn, lo << 12 | hi << 8 | op2 << 4 | rm);
        }
    }

    private void LoadStoreSingle()
    {
        var size = (uint)r.Next(3); // byte, halfword, word
        var load = r.Next(3) != 0;
        var signed = load && size < 2 && r.Next(3) == 0;
        var rt = (uint)Reg();
        var rn = (uint)(r.Next(8) == 0 ? 13 : Reg());
        var hw0 = 0xf800 | (signed ? 0x100u : 0) | size << 5 | (load ? 0x10u : 0);
        switch (r.Next(4))
        {
            case 0:
                // 12-bit immediate (a literal for a load, now and then)
                if (load && r.Next(4) == 0)
                {
                    Emit32(hw0 | (uint)r.Next(2) << 7 | 0xf, rt << 12 | (uint)r.Next(4096));
                }
                else
                {
                    Emit32(hw0 | 0x80 | rn, rt << 12 | (uint)r.Next(4096));
                }

                break;
            case 1:
                // register offset, LSL 0 to 3
                Emit32(hw0 | rn, rt << 12 | (uint)r.Next(4) << 4 | (uint)Reg());
                break;
            default:
            {
                // 8-bit immediate: writeback (pre or post, Rn not Rt nor SP), negative, unprivileged
                var puw = new uint[] { 1, 3, 5, 7, 4, 6 }[r.Next(6)];
                if ((puw & 1) != 0 && (rn == rt || rn == 13))
                {
                    rn = (rt + 1) % 13;
                }

                Emit32(hw0 | rn, rt << 12 | 0x800 | puw << 8 | (uint)r.Next(256));
                break;
            }
        }
    }

    private void LoadStoreMultiple()
    {
        var rn = (uint)Reg();
        var load = (uint)r.Next(2);
        var w = (uint)r.Next(2);
        var list = (uint)r.Next(0x2000) | (load == 0 || r.Next(2) == 0 ? (uint)r.Next(2) << 14 : 0); // no SP, no PC
        if (w == 1)
        {
            list &= ~(1u << (int)rn);
        }

        while (BitCount(list) < 2)
        {
            list |= 1u << r.Next(13);
            if (w == 1)
            {
                list &= ~(1u << (int)rn);
            }
        }

        Emit32(0xe800 | (r.Next(2) == 0 ? 0x80u : 0x100u) | w << 5 | load << 4 | rn, list);
    }

    private static int BitCount(uint value) => System.Numerics.BitOperations.PopCount(value);

    private void LoadStoreDual()
    {
        var load = (uint)r.Next(2);
        var rt = (uint)Reg();
        var rt2 = (uint)Reg();
        if (rt2 == rt)
        {
            rt2 = (rt + 1) % 13;
        }

        var rn = (uint)Reg();
        var (p, w) = new (uint, uint)[] { (1, 0), (1, 1), (0, 1) }[r.Next(3)];
        if (w == 1 && (rn == rt || rn == rt2))
        {
            rn = (Math.Max(rt, rt2) + 1) % 13;
            if (rn == rt || rn == rt2)
            {
                rn = (rn + 1) % 13;
            }
        }

        Emit32(0xe840 | p << 8 | (uint)r.Next(2) << 7 | w << 5 | load << 4 | rn, rt << 12 | rt2 << 8 | (uint)r.Next(64));
    }

    private void Exclusive()
    {
        var rn = (uint)Reg();
        var rt = (uint)Reg();
        var rd = (uint)Reg();
        while (rd == rt || rd == rn)
        {
            rd = (rd + 1) % 13;
        }

        switch (r.Next(6))
        {
            case 0:
            case 1:
                Emit32(0xe850 | rn, rt << 12 | 0xf00 | (uint)r.Next(4)); // LDREX
                break;
            case 2:
            case 3:
                Emit32(0xe840 | rn, rt << 12 | rd << 8 | (uint)r.Next(4)); // STREX
                break;
            case 4:
                Emit32(0xe8d0 | rn, rt << 12 | 0xf4f | (uint)r.Next(2) << 4); // LDREXB, LDREXH
                break;
            default:
                Emit32(0xe8c0 | rn, rt << 12 | 0xf40 | (uint)r.Next(2) << 4 | rd); // STREXB, STREXH
                break;
        }
    }

    private void Branch32()
    {
        var offset = (uint)r.Next(0, 24); // halfwords forward
        if (InIt && !LastInIt)
        {
            Emit32(0xf3af, 0x8000);
            return;
        }

        switch (r.Next(3))
        {
            case 0 when !InIt:
                // B<cond>.W, T3
                Emit32(0xf000 | (uint)r.Next(14) << 6, 0x8000 | 0x2800 & 0 | offset);
                break;
            case 1:
                // BL
                Emit32(0xf000, 0xf800 | offset);
                break;
            default:
                // B.W, T4
                Emit32(0xf000, 0xb800 | offset);
                break;
        }
    }

    private void SpecialRegister()
    {
        var rd = (uint)Reg();
        if (r.Next(2) == 0)
        {
            var sysm = new uint[] { 0, 1, 2, 3, 5, 6, 7, 8, 9, 16, 17, 18, 19, 20 }[r.Next(14)];
            Emit32(0xf3ef, 0x8000 | rd << 8 | sysm); // MRS
        }
        else
        {
            // MSR APSR: the flags (mask 2), GE (mask 1, the DSP extension), both
            var mask = dsp ? (uint)r.Next(1, 4) : 2u;
            Emit32(0xf380 | rd, 0x8000 | mask << 10 | (uint)r.Next(4));
        }
    }
}

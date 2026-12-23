// Ported to C# from c1570/rp2350js src/cortex-m33/coprocessor.ts at b0d4cd4494bf80ee5497934113276da66e73f954, changed:
// C# names and types (the halfwords, the SIO offsets and values, the DCP's halves and the RCP's salt uints, the
// register numbers and opcodes ints); the module's Float64Array scratch is gone: readDouble and writeDouble put the
// two halves together and apart by their bits (BitConverter), as the Float64Array does, and isSignNegative reads the
// double's top bit; the DCP's arithmetic is JavaScript's (FpuHelpers.JsAdd, JsSub, JsMul, JsDiv, JsSqrt, JsFround, for
// a NaN's bits), its NaN the literal JavaScript's (0x7ff8000000000000). Since the core moved to CortexM/ in W6g (to be
// shared with the ARMv7-M chips), it reaches these coprocessors through its chip (ICortexMChip's HasCoprocessor and
// ExecuteCoprocessor, which IM33Chip answers): Has is execute-thumb32.ts's list of them (CP0, CP4, CP5, CP7), and the
// chip, an IM33Chip, is passed to each function that reads core.chip in the TypeScript (its SIO, and its PPB's state
// for a core, the DCP's and the RCP's). Nothing else: the same decoding, the same status bits, the same cycle counts.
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

using ChipSharp.Simulators.CortexM;

namespace ChipSharp.Simulators.Rp2350;

/// <summary>
/// rp2350js's RP2350 Cortex-M33 coprocessors: CP0 GPIOC, CP4/5 DCP, CP7 RCP. See RP2350 datasheet §3.6.
/// </summary>
public static class Coprocessor
{
    // Encoding (RP2350 datasheet §3.6.1, pico-sdk hardware/gpio_coproc.h):
    //   CRm selects the SIO register: c0/c1 OUT lo/hi, c4/c5 OE lo/hi, c8/c9 IN lo/hi.
    //   MCR  p0, #op, Rt, c0, CRm       op 0-3: put/xor/set/clr Rt into the register,
    //                                   op 5-7: xor/set/clr the single pin Rt.
    //   MRC  p0, #0, Rt, c0, CRm        read the register.
    //   MCRR p0, #op, Rt, Rt2, CRm      op 0-3: put/xor/set/clr, Rt=lo, Rt2=hi,
    //                                   op 4: write Rt2[0] to pin Rt,
    //                                   op 5-7: xor/set/clr pin Rt if Rt2[0] is set,
    //                                   op 8-11: put/xor/set/clr Rt into register Rt2 (0=lo, 1=hi).
    //   MRRC p0, #0, Rt, Rt2, CRm       read lo into Rt and hi into Rt2.
    // The SIO keeps each hi register 4 bytes above its lo register.
    private const int GPIOC_SIO_IN = 0x004;
    private const int GPIOC_SIO_OUT = 0x010;
    private const int GPIOC_SIO_OE = 0x030;

    // Offsets of the SET/CLR/XOR aliases relative to the plain register
    private const int GPIOC_SIO_SET = 0x008;
    private const int GPIOC_SIO_CLR = 0x010;
    private const int GPIOC_SIO_XOR = 0x018;

    // Operation codes shared by the MCR/MCRR forms
    private const int GPIOC_OP_PUT = 0;
    private const int GPIOC_OP_XOR = 1;
    private const int GPIOC_OP_SET = 2;
    private const int GPIOC_OP_CLR = 3;

    /// <summary>
    /// Whether <paramref name="coproc"/> is one of these coprocessors: execute-thumb32.ts's dispatchCoprocessor sends
    /// CP0, CP4, CP5 and CP7 here.
    /// </summary>
    public static bool Has(uint coproc) => coproc == 0 || coproc == 4 || coproc == 5 || coproc == 7;

    /// <summary>Coprocessor dispatch entry point.</summary>
    public static int CoprocessorExecute(IM33Chip chip, CortexM33Core core, uint hw0, uint hw1)
    {
        var coproc = (int)((hw1 >> 8) & 0xf);
        // CPACR enable check: 2 bits per coprocessor; access=0 → NOCP UsageFault.
        // (The FPU/CP10-11 path has its own check inside fpuExecute.)
        var access = (core.Ppb().Cpacr >> (coproc * 2)) & 0x3;
        if (access == 0)
        {
            core.Ppb().Cfsr |= 1u << 21; // NOCP
            core.PendingFault = (int)Fault.UsageFault;
            return -1;
        }

        switch (coproc)
        {
            case 0:
                return Cp0Gpioc(chip, core, hw0, hw1);
            case 4:
            case 5:
                return Cp45Dcp(chip, core, hw0, hw1);
            case 7:
                return Cp7Rcp(chip, core, hw0, hw1);
            default:
                return -1;
        }
    }

    /// <summary>Check if the instruction is MCR/MRC (vs CDP). The T1 encoding has
    /// hw0[15:12]=0xE; the T2 (unconditional) encoding has hw0[15:12]=0xF.</summary>
    private static bool IsMrcMcr(uint hw0, uint hw1)
    {
        var top = (hw0 >> 12) & 0xf;
        return (top == 0xe || top == 0xf) && (hw1 & 0x10) != 0;
    }

    /// <summary>
    /// Write an MRC (coprocessor → ARM register) result. Per ARMv8-M, when Rt=15
    /// (PC / APSR_nzcv) the transfer targets the condition flags: only
    /// result[31:28] are written to N/Z/C/V and the PC is left unchanged.
    /// </summary>
    private static void WriteMrcResult(CortexM33Core core, int rt, uint value)
    {
        if (rt == 15)
        {
            core.Regs.Xpsr = (core.Regs.Xpsr & 0x0fffffff) | (value & 0xf0000000);
        }
        else
        {
            core.Regs.R[rt] = value;
        }
    }

    // ============================================================================
    // CP0 — GPIO Coprocessor (GPIOC)
    // ============================================================================

    /// <summary>SIO offset of the lo register selected by CRm, or -1 if CRm is not a GPIOC register.</summary>
    private static int GpiocBaseOffset(int crm)
    {
        switch (crm & 0xe)
        {
            case 0:
                return GPIOC_SIO_OUT;
            case 4:
                return GPIOC_SIO_OE;
            case 8:
                return GPIOC_SIO_IN;
            default:
                return -1;
        }
    }

    private static uint GpiocRead(IM33Chip chip, CortexM33Core core, int @base, bool hi)
    {
        if (@base < 0)
        {
            return 0;
        }

        return chip.Sio.ReadUint32((uint)(@base + (hi ? 4 : 0)), core.CoreIndex);
    }

    /// <summary>Apply op with value to the OUT or OE register at base (inputs are read-only).</summary>
    private static void GpiocWrite(IM33Chip chip, CortexM33Core core, int @base, bool hi, int op, uint value)
    {
        if (@base != GPIOC_SIO_OUT && @base != GPIOC_SIO_OE)
        {
            return;
        }

        var offset = @base + (hi ? 4 : 0);
        switch (op)
        {
            case GPIOC_OP_XOR:
                offset += GPIOC_SIO_XOR;
                break;
            case GPIOC_OP_SET:
                offset += GPIOC_SIO_SET;
                break;
            case GPIOC_OP_CLR:
                offset += GPIOC_SIO_CLR;
                break;
            default:
                break;
        }

        chip.Sio.WriteUint32((uint)offset, value, core.CoreIndex);
    }

    /// <summary>Apply op to a single pin (0..63) of the OUT or OE register at base.</summary>
    private static void GpiocWriteBit(IM33Chip chip, CortexM33Core core, int @base, uint pin, int op)
    {
        var index = (int)(pin & 0x3f);
        var hi = index >= 32;
        GpiocWrite(chip, core, @base, hi, op, 1u << (index & 31));
    }

    private static int Cp0Gpioc(IM33Chip chip, CortexM33Core core, uint hw0, uint hw1)
    {
        var regs = core.Regs;
        var hw0Hi = (hw0 >> 8) & 0xff;
        var crm = (int)(hw1 & 0xf);
        var rt = (int)((hw1 >> 12) & 0xf);
        var @base = GpiocBaseOffset(crm);
        var isRead = ((hw0 >> 4) & 1) != 0; // L bit

        if (hw0Hi == 0xec || hw0Hi == 0xfc)
        {
            // MCRR / MRRC
            var mcrrOpc1 = (int)((hw1 >> 4) & 0xf);
            var rt2 = (int)(hw0 & 0xf);
            if (isRead)
            {
                regs.R[rt] = GpiocRead(chip, core, @base, false);
                regs.R[rt2] = GpiocRead(chip, core, @base, true);
                return 1;
            }

            var lo = regs.R[rt];
            var hi = regs.R[rt2];
            if (mcrrOpc1 <= 3)
            {
                GpiocWrite(chip, core, @base, false, mcrrOpc1, lo);
                GpiocWrite(chip, core, @base, true, mcrrOpc1, hi);
            }
            else if (mcrrOpc1 == 4)
            {
                GpiocWriteBit(chip, core, @base, lo, (hi & 1) != 0 ? GPIOC_OP_SET : GPIOC_OP_CLR);
            }
            else if (mcrrOpc1 <= 7)
            {
                if ((hi & 1) != 0)
                {
                    GpiocWriteBit(chip, core, @base, lo, mcrrOpc1 - 4);
                }
            }
            else if (mcrrOpc1 <= 11)
            {
                // Rt2 selects the register; other indices are undefined
                if (hi <= 1)
                {
                    GpiocWrite(chip, core, @base, hi == 1, mcrrOpc1 - 8, lo);
                }
            }

            return 1;
        }

        if (!IsMrcMcr(hw0, hw1))
        {
            return 1; // CDP → NOP
        }

        var opc1 = (int)((hw0 >> 5) & 0x7);
        var hiBank = (crm & 1) != 0;
        if (isRead)
        {
            WriteMrcResult(core, rt, GpiocRead(chip, core, @base, hiBank));
            return 1;
        }

        var value = regs.R[rt];
        if (opc1 <= 3)
        {
            GpiocWrite(chip, core, @base, hiBank, opc1, value);
        }
        else if (opc1 >= 5)
        {
            GpiocWriteBit(chip, core, @base, value, opc1 - 4);
        }

        return 1;
    }

    // ============================================================================
    // CP4/CP5 — Double-Precision Coprocessor (DCP)
    // ============================================================================

    // Saturating f64→i32 cast: NaN→0, out-of-range→MAX/MIN, in-range→truncation
    // toward zero.
    private static int F64ToI32Sat(double d)
    {
        if (double.IsNaN(d))
        {
            return 0;
        }

        if (d >= 2147483647)
        {
            return 0x7fffffff;
        }

        if (d <= -2147483648)
        {
            return -2147483648;
        }

        return (int)Math.Truncate(d);
    }

    // Saturating f64→u32 cast: NaN→0, negatives→0, out-of-range→MAX, in-range→
    // truncation toward zero.
    private static uint F64ToU32Sat(double d)
    {
        if (double.IsNaN(d) || d < 0)
        {
            return 0;
        }

        if (d >= 4294967296)
        {
            return 0xffffffff;
        }

        return (uint)Math.Truncate(d);
    }

    // The double whose two halves (low word first) are DCP register idx, as the TypeScript's Float64Array reads it.
    private static double ReadDouble(M33CoreState st, int idx) =>
        BitConverter.UInt64BitsToDouble((ulong)st.DcpHalves[idx * 2 + 1] << 32 | st.DcpHalves[idx * 2]);

    private static void WriteDouble(M33CoreState st, int idx, double val)
    {
        var bits = BitConverter.DoubleToUInt64Bits(val);
        st.DcpHalves[idx * 2] = (uint)bits;
        st.DcpHalves[idx * 2 + 1] = (uint)(bits >> 32);
    }

    private static int Cp45Dcp(IM33Chip chip, CortexM33Core core, uint hw0, uint hw1)
    {
        var st = chip.Ppb.CoreState[core.CoreIndex];

        if (IsMrcMcr(hw0, hw1))
        {
            // MCR/MRC transfer.
            var mcrOpc1 = (hw0 >> 5) & 0x7;
            if (mcrOpc1 != 0)
            {
                return 1; // NOP for non-zero opc1
            }

            var mcrOpc2 = (int)((hw1 >> 5) & 0x7);
            var crm = (int)(hw1 & 0xf);
            var rt = (int)((hw1 >> 12) & 0xf);
            var isRead = ((hw0 >> 4) & 1) != 0;
            var halfIdx = (crm & 0x7) * 2 + (mcrOpc2 & 1);
            if (isRead)
            {
                WriteMrcResult(core, rt, st.DcpHalves[halfIdx]);
            }
            else
            {
                st.DcpHalves[halfIdx] = core.Regs.R[rt];
            }

            return 1;
        }

        // CDP fields
        //   opc1=(hw0>>4)&0xf, CRn=hw0&0x7 (source #1)
        //   CRd=(hw1>>12)&0x7 (destination), opc2=(hw1>>5)&0x7, CRm=hw1&0x7 (source #2)
        var opc1 = (hw0 >> 4) & 0xf;
        var opc2 = (hw1 >> 5) & 0x7;
        var rd = (int)((hw1 >> 12) & 0x7);
        var rn = (int)(hw0 & 0x7);
        var rm = (int)(hw1 & 0x7);

        switch (opc1)
        {
            case 0:
            {
                // Arithmetic
                var a = ReadDouble(st, rn);
                var b = ReadDouble(st, rm);
                double result;
                switch (opc2)
                {
                    case 0:
                        result = FpuHelpers.JsAdd(a, b);
                        break;
                    case 1:
                        result = FpuHelpers.JsSub(a, b);
                        break;
                    case 2:
                        result = FpuHelpers.JsMul(a, b);
                        break;
                    case 3:
                        // Native f64 division: finite/0 = ±Inf, 0/0 = NaN. No special-case.
                        result = FpuHelpers.JsDiv(a, b);
                        break;
                    case 4:
                        result = a < 0 ? FpuHelpers.QNAN : FpuHelpers.JsSqrt(a);
                        break; // dsqrt (unary, uses Rn)
                    default:
                        return 1;
                }

                WriteDouble(st, rd, result);
                UpdateDcpStatus(st, result);
                return opc2 == 3 ? 18 : opc2 == 4 ? 28 : opc2 == 2 ? 5 : 4;
            }

            case 1:
            {
                // Compares
                var a = ReadDouble(st, rn);
                var b = ReadDouble(st, rm);
                bool eq;
                switch (opc2)
                {
                    case 0:
                        eq = a == b;
                        break;
                    case 1:
                        eq = a < b;
                        break;
                    case 2:
                        eq = a <= b;
                        break;
                    case 3:
                        eq = a > b;
                        break;
                    case 4:
                        eq = a >= b;
                        break;
                    default:
                        return 1;
                }

                st.DcpStatus = eq ? 1u : 0;
                return 4;
            }

            case 2:
            {
                // Conversions. Each updates the status register.
                switch (opc2)
                {
                    case 0:
                    {
                        // i2d: half A of CRn holds an i32.
                        double r = (int)st.DcpHalves[rn * 2];
                        WriteDouble(st, rd, r);
                        UpdateDcpStatus(st, r);
                        return 4;
                    }

                    case 1:
                    {
                        // u2d: half A of CRn holds a u32.
                        double r = st.DcpHalves[rn * 2];
                        WriteDouble(st, rd, r);
                        UpdateDcpStatus(st, r);
                        return 4;
                    }

                    case 2:
                    {
                        // d2i: saturating cast, not JS modular wrap (>>> 0 would silently wrap).
                        var d = ReadDouble(st, rn);
                        st.DcpHalves[rd * 2] = (uint)F64ToI32Sat(d);
                        st.DcpHalves[rd * 2 + 1] = 0;
                        UpdateDcpStatus(st, d);
                        return 4;
                    }

                    case 3:
                    {
                        // d2u: saturating cast.
                        var d = ReadDouble(st, rn);
                        st.DcpHalves[rd * 2] = F64ToU32Sat(d);
                        st.DcpHalves[rd * 2 + 1] = 0;
                        UpdateDcpStatus(st, d);
                        return 4;
                    }

                    case 4:
                    {
                        // d2f: f64 → f32 in half A (half B cleared). Math.fround rounds to float32
                        // precision, then floatToBits reinterprets the bits.
                        var d = ReadDouble(st, rn);
                        var f = FpuHelpers.JsFround(d);
                        var f32bits = ExecuteFpu.FloatToBits(f);
                        st.DcpHalves[rd * 2] = f32bits;
                        st.DcpHalves[rd * 2 + 1] = 0;
                        UpdateDcpStatus(st, f);
                        return 4;
                    }

                    case 5:
                    {
                        // f2d: f32 in half A of CRn → f64 in CRd.
                        var r = ExecuteFpu.BitsToFloat(st.DcpHalves[rn * 2]);
                        WriteDouble(st, rd, r);
                        UpdateDcpStatus(st, r);
                        return 4;
                    }

                    default:
                        return 1;
                }
            }

            case 3:
            {
                // Status
                if (opc2 == 0)
                {
                    // dcpstat_get
                    st.DcpHalves[rd * 2] = st.DcpStatus;
                    st.DcpHalves[rd * 2 + 1] = 0;
                }
                else if (opc2 == 1)
                {
                    // dcpstat_clr
                    st.DcpStatus = 0;
                }

                return 1;
            }

            default:
                return 1;
        }
    }

    // Sign-bit check: true for -0.0 and negative NaN too, where JS `val < 0` returns false.
    private static bool IsSignNegative(double val) => (BitConverter.DoubleToUInt64Bits(val) & 0x8000000000000000) != 0;

    private static void UpdateDcpStatus(M33CoreState st, double val)
    {
        uint s = 0;
        if (val == 0)
        {
            s |= 1; // includes +0 and -0
        }

        if (IsSignNegative(val))
        {
            s |= 2;
        }

        if (!double.IsNaN(val) && !double.IsFinite(val))
        {
            s |= 4; // infinity only (excludes NaN)
        }

        if (double.IsNaN(val))
        {
            s |= 8;
        }

        st.DcpStatus = s;
    }

    // ============================================================================
    // CP7 — Redundancy Coprocessor (RCP)
    // ============================================================================

    private static int Cp7Rcp(IM33Chip chip, CortexM33Core core, uint hw0, uint hw1)
    {
        var st = chip.Ppb.CoreState[core.CoreIndex];
        var hw0Hi = (hw0 >> 8) & 0xff;
        var isMcrrMrrc = hw0Hi == 0xec || hw0Hi == 0xfc;

        if (isMcrrMrrc)
        {
            return Cp7McrrMrrc(chip, core, hw0, hw1);
        }

        // MCR/MRC/CDP family (0xEE or 0xFE prefix).
        if (!IsMrcMcr(hw0, hw1))
        {
            // CDP.
            var cdpOpc1 = (hw0 >> 4) & 0xf;
            var cdpOpc2 = (hw1 >> 5) & 0x7;
            if (cdpOpc1 == 0 && cdpOpc2 == 1)
            {
                // rcp_panic → NMI.
                core.PendingFault = (int)Fault.Nmi;
            }

            return 1;
        }

        var opc1 = (hw0 >> 5) & 0x7;
        var opc2 = (hw1 >> 5) & 0x7;
        var crn = hw0 & 0xf;
        var crm = hw1 & 0xf;
        var rt = (int)((hw1 >> 12) & 0xf);
        var isRead = ((hw0 >> 4) & 1) != 0;
        var imm = (crn << 4) | crm;
        var regs = core.Regs;

        switch (opc1)
        {
            case 0:
                if (opc2 == 1)
                {
                    if (isRead)
                    {
                        // rcp_canary_get: R[t] = salt ^ 0xDEADBEEF (or 0 ^ 0xDEADBEEF if invalid).
                        var salt = st.RcpSaltValid ? st.RcpSalt : 0;
                        WriteMrcResult(core, rt, salt ^ 0xdeadbeef);
                    }
                    else
                    {
                        // rcp_canary_check: assert R[t] == expected.
                        var salt = st.RcpSaltValid ? st.RcpSalt : 0;
                        if (regs.R[rt] != (salt ^ 0xdeadbeef))
                        {
                            core.PendingFault = (int)Fault.Nmi;
                        }
                    }
                }

                return 1;
            case 1:
                if (isRead && rt == 15 && opc2 == 0 && crn == 0 && crm == 0)
                {
                    // rcp_canary_status: N = salt_valid (1=valid), Z/C/V cleared.
                    var n = st.RcpSaltValid ? 0x80000000u : 0;
                    regs.Xpsr = (regs.Xpsr & 0x0fffffff) | n;
                }
                else if (!isRead && opc2 == 0 && crn == 0 && crm == 0)
                {
                    // rcp_bvalid: assert R[t] is a valid boolean (0xa500a500 or 0x00c300c3).
                    var v = regs.R[rt];
                    if (v != 0xa500a500 && v != 0x00c300c3)
                    {
                        core.PendingFault = (int)Fault.Nmi;
                    }
                }

                return 1;
            case 2:
                if (!isRead && opc2 == 0 && crn == 0 && crm == 0)
                {
                    // rcp_btrue: assert R[t] == 0xa500a500.
                    if (regs.R[rt] != 0xa500a500)
                    {
                        core.PendingFault = (int)Fault.Nmi;
                    }
                }

                return 1;
            case 3:
                if (!isRead && opc2 == 1 && crn == 0 && crm == 0)
                {
                    // rcp_bfalse: assert R[t] == 0x00c300c3.
                    if (regs.R[rt] != 0x00c300c3)
                    {
                        core.PendingFault = (int)Fault.Nmi;
                    }
                }

                return 1;
            case 4:
                if (!isRead && opc2 == 0)
                {
                    // rcp_count_init.
                    st.RcpCount = (int)imm;
                }

                return 1;
            case 5:
                if (!isRead && opc2 == 1)
                {
                    // rcp_count_check: assert counter == imm, then increment.
                    if (st.RcpCount != (int)imm)
                    {
                        core.PendingFault = (int)Fault.Nmi;
                    }
                    else
                    {
                        st.RcpCount = (st.RcpCount + 1) & 0xff;
                    }
                }

                return 1;
            default:
                return 1; // NOP for unimplemented ops.
        }
    }

    private static int Cp7McrrMrrc(IM33Chip chip, CortexM33Core core, uint hw0, uint hw1)
    {
        // L bit (hw0[4]): 0=MCRR (write), 1=MRRC (read). MRRC2 from CP7 is a NOP
        // per the reference (coprocessor.rs:676-679) — must not trigger rcp ops.
        if ((hw0 & 0x10) != 0)
        {
            return 1;
        }

        // opc1 is hw1[7:4], CRm is hw1[3:0], Rt is hw1[15:12], Rt2 is hw0[3:0].
        var opc1 = (hw1 >> 4) & 0xf;
        var crm = hw1 & 0xf;
        var rt = (int)((hw1 >> 12) & 0xf);
        var rt2 = (int)(hw0 & 0xf);
        var regs = core.Regs;

        switch (opc1)
        {
            case 7:
                if (crm == 0)
                {
                    // rcp_iequal: assert R[Rt] == R[Rt2].
                    if (regs.R[rt] != regs.R[rt2])
                    {
                        core.PendingFault = (int)Fault.Nmi;
                    }
                }

                return 1;
            case 8:
            {
                // rcp_salt_core0 (CRm=0) / rcp_salt_core1 (CRm=1). Per datasheet
                // §3.6.3.1, core 0's coprocessor port writes BOTH cores' salts during
                // early boot, so CRm selects the *target* core's salt register — not
                // the executing core. Initially the salt is invalid; rcp_salt_coreN
                // writes a 64-bit value (Rt:Rt2) and marks it valid. Writing an
                // already-valid salt is an anomaly that triggers an RCP fault (NMI).
                var target = chip.Ppb.CoreState[(int)(crm & 1)];
                if (target.RcpSaltValid)
                {
                    core.PendingFault = (int)Fault.Nmi;
                }
                else
                {
                    // 64-bit salt; the low word (Rt) seeds the stack-canary value
                    // returned by rcp_canary_get, which is all the model needs.
                    target.RcpSalt = regs.R[rt];
                    target.RcpSaltValid = true;
                }

                return 1;
            }

            default:
                return 1; // NOP for unimplemented.
        }
    }
}

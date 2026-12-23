// Ported to C# from c1570/rp2350js src/cortex-m33/registers.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (msp_ns is MspNs, and so on; R a uint[16] as the
// Uint32Array, S a float[32] as the Float32Array; xPSR, FPSCR, IT state and GE uints, the same 32 bits as JavaScript's
// numbers, whose sign nothing reads; PRIMASK, BASEPRI, FAULTMASK, CONTROL, the stack limits and the Non-secure copies
// ints, the int32 values the MSR's `value & mask` leaves in them, so that an exception's stack-limit check (limit > 0)
// reads them as JavaScript does; MSP and PSP longs, the JavaScript number itself: an int32 after an MSR, a uint32 from
// R13 or an exception's frame, which an exception's entry compares with its 8-aligned int32; IPSR an int); a setter's
// `value >>> 0` is the caller's, as the values are uints already; no save-state code (transferState). Moved from
// src/ChipSharp.Simulators/Rp2350/ to CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g, unchanged, to share the
// core with the ARMv7-M chips (docs/contributing/chipsim-arm.md). Nothing else.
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

namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// Cortex-M33 register file. R0-R15 live in an array for hot-path indexing;
/// special-purpose registers are individual properties for clarity.
/// </summary>
public sealed class M33Registers
{
    /// <summary>xPSR flag bit positions.</summary>
    public const uint XPSR_N = 0x80000000;
    public const uint XPSR_Z = 0x40000000;
    public const uint XPSR_C = 0x20000000;
    public const uint XPSR_V = 0x10000000;
    public const uint XPSR_Q = 0x08000000;
    public const uint XPSR_T = 0x01000000;

    /// <summary>GE[3:0] lives in xPSR[19:16].</summary>
    private const int XPSR_GE_SHIFT = 16;
    private const uint XPSR_GE_MASK = 0x000f0000;

    /// <summary>IT cond lives in xPSR[26:25], IT mask in xPSR[15:10].</summary>
    private const uint XPSR_IT_COND_MASK = 0x06000000;
    private const uint XPSR_IT_MASK_MASK = 0x0000fc00;
    private const uint XPSR_IT_MASK = XPSR_IT_COND_MASK | XPSR_IT_MASK_MASK;

    /// <summary>IPSR (exception number) occupies xPSR[8:0].</summary>
    private const uint XPSR_IPSR_MASK = 0x000001ff;

    /// <summary>R0-R12, SP (R13), LR (R14), PC (R15).</summary>
    public uint[] R { get; } = new uint[16];

    /// <summary>Combined APSR + IPSR + EPSR with IT-state bits.</summary>
    public uint Xpsr { get; set; } = XPSR_T;

    public int Primask { get; set; }

    public int Basepri { get; set; }

    public int Faultmask { get; set; }

    public int Control { get; set; }

    /// <summary>Main Stack Pointer (banked): the JavaScript number, an int32 or a uint32.</summary>
    public long Msp { get; set; }

    /// <summary>Process Stack Pointer (banked): the JavaScript number, an int32 or a uint32.</summary>
    public long Psp { get; set; }

    /// <summary>Non-secure MSP (TrustZone stub — not enforced in v1).</summary>
    public int MspNs { get; set; }

    /// <summary>Non-secure PSP (TrustZone stub — not enforced in v1).</summary>
    public int PspNs { get; set; }

    /// <summary>Main Stack Pointer Limit (Armv8-M).</summary>
    public int Msplim { get; set; }

    /// <summary>Process Stack Pointer Limit (Armv8-M).</summary>
    public int Psplim { get; set; }

    public int MsplimNs { get; set; }

    public int PsplimNs { get; set; }

    public int PrimaskNs { get; set; }

    public int BasepriNs { get; set; }

    public int FaultmaskNs { get; set; }

    public int ControlNs { get; set; }

    /// <summary>FPU single-precision registers S0-S31 (when CP10/11 enabled).</summary>
    public float[] S { get; } = new float[32];

    /// <summary>FP status/control register.</summary>
    public uint Fpscr { get; set; }

    /// <summary>Reset to a fresh post-power-on state. T bit set (Thumb always).</summary>
    public void Reset()
    {
        Array.Clear(R);
        Xpsr = XPSR_T;
        Primask = 0;
        Basepri = 0;
        Faultmask = 0;
        Control = 0;
        Msp = 0;
        Psp = 0;
        MspNs = 0;
        PspNs = 0;
        Msplim = 0;
        Psplim = 0;
        MsplimNs = 0;
        PsplimNs = 0;
        PrimaskNs = 0;
        BasepriNs = 0;
        FaultmaskNs = 0;
        ControlNs = 0;
        Array.Clear(S);
        Fpscr = 0;
        geApart = 0;
    }

    // --- Flag accessors ---

    public bool N
    {
        get => (Xpsr & XPSR_N) != 0;
        set
        {
            if (value)
            {
                Xpsr |= XPSR_N;
            }
            else
            {
                Xpsr &= ~XPSR_N;
            }
        }
    }

    public bool Z
    {
        get => (Xpsr & XPSR_Z) != 0;
        set
        {
            if (value)
            {
                Xpsr |= XPSR_Z;
            }
            else
            {
                Xpsr &= ~XPSR_Z;
            }
        }
    }

    public bool C
    {
        get => (Xpsr & XPSR_C) != 0;
        set
        {
            if (value)
            {
                Xpsr |= XPSR_C;
            }
            else
            {
                Xpsr &= ~XPSR_C;
            }
        }
    }

    public bool V
    {
        get => (Xpsr & XPSR_V) != 0;
        set
        {
            if (value)
            {
                Xpsr |= XPSR_V;
            }
            else
            {
                Xpsr &= ~XPSR_V;
            }
        }
    }

    public bool Q => (Xpsr & XPSR_Q) != 0;

    /// <summary>Q is sticky — once set it stays set until explicitly cleared via MSR.</summary>
    public void SetQ()
    {
        Xpsr |= XPSR_Q;
    }

    public void ClearQ()
    {
        Xpsr &= ~XPSR_Q;
    }

    /// <summary>
    /// Whether the GE bits are kept apart from xPSR, which then reads them 0 (the ARMv7-M profiles': kept from Renode,
    /// whose xPSR, MRS and stacked frames leave them out while SEL uses them; the core sets it).
    /// </summary>
    public bool GeApart { get; set; }

    private uint geApart;

    /// <summary>GE[3:0] flags in xPSR[19:16].</summary>
    public uint GE
    {
        get => GeApart ? geApart : (Xpsr >> XPSR_GE_SHIFT) & 0xf;
        set
        {
            if (GeApart)
            {
                geApart = value & 0xf;
            }
            else
            {
                Xpsr = (Xpsr & ~XPSR_GE_MASK) | ((value & 0xf) << XPSR_GE_SHIFT);
            }
        }
    }

    /// <summary>Set N and Z flags from a 32-bit unsigned result.</summary>
    public void SetNZ(uint result)
    {
        N = (result & 0x80000000) != 0;
        Z = result == 0;
    }

    /// <summary>Set all four NZCV flags.</summary>
    public void SetNZCV(bool n, bool z, bool c, bool v)
    {
        N = n;
        Z = z;
        C = c;
        V = v;
    }

    /// <summary>
    /// Whether xPSR holds the IT state where the architecture puts it, IT[1:0] in bits 26:25 and IT[7:2] in bits 15:10
    /// (DDI 0403E, B1.4.2): the ARMv7-M profiles' (the core sets it). Kept from rp2350js otherwise: IT[7:6] in bits
    /// 26:25 and IT[5:0] in bits 15:10, which an MRS or a stacked xPSR shows.
    /// </summary>
    public bool ArchitecturalItLayout { get; set; }

    /// <summary>IT block state as a single byte (cond[7:4]:mask[3:0]). 0 = not in IT block.</summary>
    public uint ItState
    {
        get => ArchitecturalItLayout
            ? ((Xpsr >> 25) & 0x03) | ((Xpsr >> 8) & 0xfc)
            : ((Xpsr >> 19) & 0xc0) | ((Xpsr >> 10) & 0x3f);
        set => Xpsr = ArchitecturalItLayout
            ? (Xpsr & ~XPSR_IT_MASK) | ((value & 0x03) << 25) | ((value & 0xfc) << 8)
            : (Xpsr & ~XPSR_IT_MASK) | ((value & 0xc0) << 19) | ((value & 0x3f) << 10);
    }

    /// <summary>IPSR field — exception number (0 = Thread mode).</summary>
    public int Ipsr => (int)(Xpsr & XPSR_IPSR_MASK);

    /// <summary>True if the processor is in Handler mode (IPSR != 0).</summary>
    public bool InHandlerMode() => Ipsr != 0;

    // --- Named register accessors ---

    public uint Sp
    {
        get => R[13];
        set => R[13] = value;
    }

    public uint Lr
    {
        get => R[14];
        set => R[14] = value;
    }

    public uint Pc
    {
        get => R[15];
        set => R[15] = value;
    }

    /// <summary>
    /// Returns true if the active SP is PSP (Thread mode + CONTROL.SPSEL=1).
    /// Handler mode always uses MSP regardless of SPSEL.
    /// </summary>
    public bool ActiveSpIsPsp() => !InHandlerMode() && (Control & 0x2) != 0;

    /// <summary>
    /// Sync R13 to the appropriate banked SP (MSP or PSP) before switching.
    /// Plain instructions (PUSH/POP/SUB SP) write R[13] directly without
    /// touching Msp/Psp; sync before any mode or SPSEL change.
    /// </summary>
    public void SyncSpToBanked()
    {
        if (ActiveSpIsPsp())
        {
            Psp = R[13];
        }
        else
        {
            Msp = R[13];
        }
    }

    /// <summary>Sync R13 from the appropriate banked SP after switching (a Uint32Array keeps the low 32 bits).</summary>
    public void SyncSpFromBanked()
    {
        R[13] = unchecked((uint)(ActiveSpIsPsp() ? Psp : Msp));
    }
}

// Ported to C# from c1570/rp2350js src/peripherals/ppb_rp2350.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954
// (the commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (offsets and read values uints, a written
// value a long, as BasePeripheral has them, and the registers kept as uints, the same 32 bits as JavaScript's numbers;
// systickReload a long, as it keeps the written number; the NVIC's banks uint[2], the priorities a byte[52] as the
// Uint8Array; M33CoreState and RegionPair classes, as the TypeScript's objects are shared by reference); the chip is an
// IM33Chip (its cores, its clock, clk_sys, its logger and its console); SystickAlarmCallback's fire is an Action given
// to the alarm; the Timer32PeriodicAlarm writes its console.warn to the chip's ConsoleWarn; no save-state code
// (transferState). readUint32ViaCore and writeUint32ViaCore can be replaced by the harness (BasePeripheral's
// ReplacedReadUint32ViaCore and ReplacedWriteUint32ViaCore), as run.mjs's and two-chips.mjs's fixSystemRegisters
// replace them. Nothing else.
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

namespace ChipSharp.Simulators.Rp2350;

/// <summary>A single MPU/SAU region's base + limit/attribute register pair.</summary>
public sealed class RegionPair
{
    public uint Rbar { get; set; }

    public uint Rlar { get; set; }
}

/// <summary>
/// Per-core PPB state visible to the Cortex-M33Core via the chip's ppb field.
/// Defined here (not on the core itself) to keep the chip-level MMIO routing
/// in one place; the core reaches it via `chip.ppb.coreState[coreIndex]`.
/// </summary>
public sealed class M33CoreState
{
    public M33CoreState(Timer32 systickTimer, Timer32PeriodicAlarm systickAlarm)
    {
        SystickTimer = systickTimer;
        SystickAlarm = systickAlarm;
    }

    // NVIC pending/enable/active bitmasks — 2 banks × 32 bits = 64 (52 used).
    public uint[] NvicPending { get; } = new uint[2];

    public uint[] NvicEnabled { get; } = new uint[2];

    public uint[] NvicActive { get; } = new uint[2];

    // Per-IRQ priority (4 bits each, top nibble of byte per ARMv8-M).
    public byte[] NvicPriority { get; } = new byte[RPPPB2350.NUM_EXTERNAL_IRQS];

    // System exception pending flags.
    public bool PendingNMI { get; set; }

    public bool PendingPendSV { get; set; }

    public bool PendingSystick { get; set; }

    // VTOR (secure alias only in v1).
    public uint Vtor { get; set; }

    // SCB scratch for AIRCR / SCR / CCR / SHCSR / CFSR / HFSR / CPACR.
    public uint Aircr { get; set; }

    public uint Scr { get; set; }

    public uint Ccr { get; set; }

    public uint Shcsr { get; set; }

    public uint Cfsr { get; set; }

    public uint Hfsr { get; set; }

    public uint Cpacr { get; set; }

    public uint Shpr2 { get; set; }

    public uint Shpr3 { get; set; }

    // Floating-point context registers.
    public uint Fpccr { get; set; }

    public uint Fpcar { get; set; }

    public uint Fpdscr { get; set; }

    // DCP (double-precision coprocessor): 8 doubles × 2 u32 halves.
    public uint[] DcpHalves { get; } = new uint[16];

    public uint DcpStatus { get; set; }

    // RCP (redundancy coprocessor): per-core salt + count.
    public uint RcpSalt { get; set; }

    public bool RcpSaltValid { get; set; }

    public int RcpCount { get; set; }

    // MPU state (8 regions).
    public uint MpuCtrl { get; set; }

    public uint MpuRnr { get; set; }

    public RegionPair[] MpuRegions { get; } = NewRegions();

    public uint[] MpuMair { get; } = new uint[2];

    // SAU state (8 regions).
    public uint SauCtrl { get; set; }

    public uint SauRnr { get; set; }

    public RegionPair[] SauRegions { get; } = NewRegions();

    public uint Sfsr { get; set; }

    public uint Sfar { get; set; }

    // SysTick per-core.
    public bool SystickCountFlag { get; set; }

    public bool SystickClkSource { get; set; }

    public bool SystickIntEnable { get; set; }

    public long SystickReload { get; set; }

    public Timer32 SystickTimer { get; }

    public Timer32PeriodicAlarm SystickAlarm { get; }

    private static RegionPair[] NewRegions()
    {
        var regions = new RegionPair[8];
        for (var i = 0; i < regions.Length; i++)
        {
            regions[i] = new RegionPair();
        }

        return regions;
    }
}

/// <summary>
/// Private Peripheral Bus (PPB) for the RP2350 Cortex-M33 cores.
///
/// The PPB region (0xE0000000 – 0xE00FFFFF) is per-core on the M33: each core
/// has its own NVIC, SCB, SysTick, MPU, SAU, FPU control, and debug registers.
/// This peripheral owns two per-core copies of that state and dispatches via
/// `readUint32ViaCore` / `writeUint32ViaCore` (same convention as the RP2040's
/// `peripherals/ppb.ts`).
///
/// Implements: CPUID read (M33 r0p1, per datasheet §3.7.5), NVIC ISER/ICER/ISPR/
/// ICPR (52 external IRQs → 2 banks), ICSR, VTOR (secure alias), SysTick CSR/RVR/
/// CVR/CALIB (per core), SHPR1/2/3, SHCSR, CFSR, HFSR, CPACR, AIRCR, SCR, CCR,
/// priority arbitration, the 16-level priority model, and MPU/SAU/FP/DWT
/// registers.
///
/// Reference: RP2350 datasheet §3.7.5; ARMv8-M Architecture Reference Manual.
/// </summary>
public sealed class RPPPB2350 : BasePeripheral<IM33Chip>
{
    // SCS (System Control Space) offsets within PPB.
    // Offsets are address bits [23:0] (mask 0xffffff) — i.e. the full offset
    // from 0xe0000000, NOT the 12-bit-only offset used by the RP2040 PPB.
    // This keeps DWT (0xe0001000) from aliasing with NVIC (0xe000e100).
    // kept from rp2350js: NVIC_IPR comes out at 0xe500 (NVIC_BASE plus an offset, 0x400, that already counts from 0xe000)
    // and SysTick's registers at 0xe020-0xe02c (SYSTICK_BASE plus offsets 0x10-0x1c); the silicon has them at
    // 0xe400 and 0xe010 (the ARMv8-M ARM). rp2350-sim's run.mjs moves the accesses (its fixSystemRegisters)
    private const uint NVIC_BASE = 0x000e100;
    private const uint SYSTICK_BASE = 0x000e010;
    private const uint SCB_BASE = 0x000ed00;

    // SCB register offsets.
    public const uint SCB_CPUID = 0xed00;
    public const uint SCB_ICSR = 0xed04;
    public const uint SCB_VTOR = 0xed08;
    public const uint SCB_AIRCR = 0xed0c;
    public const uint SCB_SCR = 0xed10;
    public const uint SCB_CCR = 0xed14;
    public const uint SCB_SHPR1 = 0xed18;
    public const uint SCB_SHPR2 = 0xed1c;
    public const uint SCB_SHPR3 = 0xed20;
    public const uint SCB_SHCSR = 0xed24;
    public const uint SCB_CFSR = 0xed28;
    public const uint SCB_HFSR = 0xed2c;
    public const uint SCB_DFSR = 0xed30;
    public const uint SCB_MMFAR = 0xed34;
    public const uint SCB_BFAR = 0xed38;
    public const uint SCB_CPACR = 0xed88;
    public const uint SCB_NSACR = 0xed8c;

    // MPU register offsets.
    public const uint MPU_TYPE = 0xed90;
    public const uint MPU_CTRL = 0xed94;
    public const uint MPU_RNR = 0xed98;
    public const uint MPU_RBAR = 0xed9c;
    public const uint MPU_RLAR = 0xeda0;
    public const uint MPU_MAIR0 = 0xedc0;
    public const uint MPU_MAIR1 = 0xedc4;

    // SAU register offsets.
    public const uint SAU_CTRL = 0xedd0;
    public const uint SAU_TYPE = 0xedd4;
    public const uint SAU_RNR = 0xedd8;
    public const uint SAU_RBAR = 0xeddc;
    public const uint SAU_RLAR = 0xede0;
    public const uint SCB_SFSR = 0xede4;
    public const uint SCB_SFAR = 0xede8;

    // Floating-point register offsets.
    public const uint SCB_FPCCR = 0xef34;
    public const uint SCB_FPCAR = 0xef38;
    public const uint SCB_FPDSCR = 0xef3c;
    public const uint SCB_MVFR0 = 0xef40;
    public const uint SCB_MVFR1 = 0xef44;
    public const uint SCB_MVFR2 = 0xef48;

    // SysTick offsets (relative to SYSTICK_BASE).
    private const uint SYST_CSR = 0x010;
    private const uint SYST_RVR = 0x014;
    private const uint SYST_CVR = 0x018;
    private const uint SYST_CALIB = 0x01c;

    // NVIC register offsets (relative to NVIC_BASE).
    private const uint NVIC_ISER0 = 0x000;
    private const uint NVIC_ISER1 = 0x004;
    private const uint NVIC_ICER0 = 0x080;
    private const uint NVIC_ICER1 = 0x084;
    private const uint NVIC_ISPR0 = 0x100;
    private const uint NVIC_ISPR1 = 0x104;
    private const uint NVIC_ICPR0 = 0x180;
    private const uint NVIC_ICPR1 = 0x184;
    private const uint NVIC_IABR0 = 0x200;
    private const uint NVIC_IABR1 = 0x204;
    private const uint NVIC_IPR0 = 0x400;
    private const uint NVIC_IPR_LAST = 0x43f; // 16 priority registers × 4 bytes

    // ICSR bits.
    private const uint ICSR_NMIPENDSET = 1u << 31;
    private const uint ICSR_PENDSVSET = 1u << 28;
    private const uint ICSR_PENDSVCLR = 1u << 27;
    private const uint ICSR_PENDSTSET = 1u << 26;
    private const uint ICSR_PENDSTCLR = 1u << 25;
    private const uint ICSR_ISRPREEMPT = 1u << 23;
    private const uint ICSR_ISRPENDING = 1u << 22;
    private const int ICSR_VECTPENDING_SHIFT = 12;
    private const uint ICSR_VECTPENDING_MASK = 0x1ff;
    private const int ICSR_VECTACTIVE_SHIFT = 0;
    private const uint ICSR_VECTACTIVE_MASK = 0x1ff;

    /// <summary>
    /// M33 CPUID value per datasheet §3.7.5.
    /// Bits:
    ///   [31:24]  implementer = 0x41 (ARM)
    ///   [23:20]  variant     = 0x0  (r0p0 family — exact variant from datasheet)
    ///   [19:16]  constant    = 0xF
    ///   [15:8]   part number = 0xD21 (Cortex-M33)
    ///   [7:4]    revision    = 0x0
    ///   [3:0]    patch        = 0x1
    /// </summary>
    private const uint M33_CPUID = 0x410fd213;

    /// <summary>RP2350 M33 supports 52 external interrupts (datasheet §3.7.2 IRQLVL).</summary>
    public const int NUM_EXTERNAL_IRQS = 52;

    /// <summary>Top-4 priority bits → 16 priority levels (datasheet §3.7.2 IRQLVL=4).</summary>
    private const int NUM_PRIORITY_LEVELS = 16;

    /// <summary>Priority stored as 4-bit field per IRQ in two u32 banks of 32.</summary>
    private const int PRIORITY_MASK = NUM_PRIORITY_LEVELS - 1;

    // ISER1's mask: (1 << (NUM_EXTERNAL_IRQS - 32)) - 1 || 0xffffffff, the 20 interrupts of bank 1
    private const uint ISER1_MASK = ((1u << (NUM_EXTERNAL_IRQS - 32)) - 1) != 0
        ? (1u << (NUM_EXTERNAL_IRQS - 32)) - 1
        : 0xffffffff;

    /// <summary>
    /// Fires the per-core SysTick reload/interrupt; a dedicated class (rather than
    /// RPPPB2350 implementing AlarmCallback itself) since there are two per-core
    /// instances, each needing its own coreIndex.
    /// </summary>
    private sealed class SystickAlarmCallback(RPPPB2350 ppb, IM33Chip rpchip, Timer32 systickTimer, int coreIndex)
    {
        public void Fire()
        {
            var st = ppb.CoreState[coreIndex];
            st.SystickCountFlag = true;
            if (st.SystickIntEnable)
            {
                st.PendingSystick = true;
                // Notify the core — it will check pendingSystick on each step.
                var core = rpchip.Core[coreIndex];
                core.InterruptsUpdated = true;
            }

            systickTimer.Set(st.SystickReload);
        }
    }

    public RPPPB2350(IM33Chip rp2350, string name)
        : base(rp2350, name)
    {
        CoreState = [MakeCoreState(0), MakeCoreState(1)];
    }

    /// <summary>Per-core state (index 0 = core 0, index 1 = core 1).</summary>
    public M33CoreState[] CoreState { get; }

    /// <summary>Retunes both cores' SysTick timers after a clk_sys change.</summary>
    public void SetSystickFrequency(double frequency)
    {
        CoreState[0].SystickTimer.Frequency = frequency;
        CoreState[1].SystickTimer.Frequency = frequency;
    }

    private M33CoreState MakeCoreState(int coreIndex)
    {
        var systickTimer = new Timer32("M33_SysTick", Rpchip.Clock, Rpchip.ClkSys);
        systickTimer.Top = 0xffffff;
        systickTimer.Mode = TimerMode.Decrement;
        // Real SysTick starts disabled (SYST_CSR.ENABLE=0) until firmware writes
        // SYST_CSR — `Timer32`'s own constructor defaults `enable` to `true`,
        // which the line below overrides. Without this, `systickAlarm.enable =
        // true` (below) schedules its periodic alarm immediately at
        // construction, with the default target=0 and an uninitialized
        // (zero) reload: an infinite same-tick reschedule loop the very
        // first time anything calls `clock.tick()`.
        systickTimer.Enable = false;
        var systickAlarm = new Timer32PeriodicAlarm(
            "M33_SysTick_Alarm",
            systickTimer,
            new SystickAlarmCallback(this, Rpchip, systickTimer, coreIndex).Fire,
            Rpchip.ConsoleWarn);
        systickAlarm.Target = 0;
        systickAlarm.Enable = true;
        return new M33CoreState(systickTimer, systickAlarm);
    }

    public override uint ReadUint32ViaCore(uint offset, int core)
    {
        var st = CoreState[core];

        // SCB block.
        if (offset == SCB_CPUID)
        {
            return M33_CPUID;
        }

        if (offset == SCB_ICSR)
        {
            // kept from rp2350js: VECTPENDING is the lowest-numbered pending exception, enabled or not (PendSV before
            // SysTick before the interrupts), and ISRPENDING counts disabled interrupts too; the silicon gives the
            // pending exception of highest priority, and only enabled interrupts. SHPR1 is not modelled (it reads as
            // an unimplemented register), and RETTOBASE and ISRPREEMPT read 0
            var hasPending =
                st.NvicPending[0] != 0 || st.NvicPending[1] != 0 || st.PendingPendSV || st.PendingSystick;
            // VECTPENDING: lowest pending vector number (system exception or NVIC).
            var vectPending = 0;
            if (st.PendingNMI)
            {
                vectPending = 2;
            }
            else if (hasPending)
            {
                vectPending = LowestPendingVector(st);
            }

            // VECTACTIVE: current exception (0 = Thread mode). Read from core IPSR.
            var coreRegs = CoreRegs(core);
            var vectActive = coreRegs.Ipsr;
            return (st.PendingNMI ? ICSR_NMIPENDSET : 0) |
                (st.PendingPendSV ? ICSR_PENDSVSET : 0) |
                (st.PendingSystick ? ICSR_PENDSTSET : 0) |
                (hasPending || st.PendingNMI ? ICSR_ISRPENDING : 0) |
                (((uint)vectPending & ICSR_VECTPENDING_MASK) << ICSR_VECTPENDING_SHIFT) |
                (((uint)vectActive & ICSR_VECTACTIVE_MASK) << ICSR_VECTACTIVE_SHIFT);
        }

        if (offset == SCB_VTOR)
        {
            return st.Vtor;
        }

        if (offset == SCB_AIRCR)
        {
            return st.Aircr;
        }

        if (offset == SCB_SCR)
        {
            return st.Scr;
        }

        if (offset == SCB_CCR)
        {
            return st.Ccr;
        }

        if (offset == SCB_SHCSR)
        {
            return st.Shcsr;
        }

        if (offset == SCB_CFSR)
        {
            return st.Cfsr;
        }

        if (offset == SCB_HFSR)
        {
            return st.Hfsr;
        }

        if (offset == SCB_CPACR)
        {
            return st.Cpacr;
        }

        // System handler priority registers — top bits of each byte give the
        // priority for one system exception ( SVC/PendSV/SysTick).
        if (offset == SCB_SHPR2)
        {
            return st.Shpr2;
        }

        if (offset == SCB_SHPR3)
        {
            return st.Shpr3;
        }

        // Floating-point registers.
        if (offset == SCB_FPCCR)
        {
            return st.Fpccr;
        }

        if (offset == SCB_FPCAR)
        {
            return st.Fpcar;
        }

        if (offset == SCB_FPDSCR)
        {
            return st.Fpdscr;
        }

        if (offset == SCB_MVFR0)
        {
            return 0x10110021; // FPv5-SP feature bits
        }

        if (offset == SCB_MVFR1)
        {
            return 0x00000000;
        }

        if (offset == SCB_MVFR2)
        {
            return 0x00000040;
        }

        // MPU registers.
        if (offset == MPU_TYPE)
        {
            return 0x00000800; // 8 regions, unified
        }

        if (offset == MPU_CTRL)
        {
            return st.MpuCtrl;
        }

        if (offset == MPU_RNR)
        {
            return st.MpuRnr;
        }

        if (offset == MPU_RBAR || offset == MPU_RLAR)
        {
            var r = st.MpuRegions[st.MpuRnr & 0x7];
            return offset == MPU_RBAR ? r.Rbar : r.Rlar;
        }

        if (offset == MPU_MAIR0)
        {
            return st.MpuMair[0];
        }

        if (offset == MPU_MAIR1)
        {
            return st.MpuMair[1];
        }

        // SAU registers.
        if (offset == SAU_CTRL)
        {
            return st.SauCtrl;
        }

        if (offset == SAU_TYPE)
        {
            return 8; // 8 regions
        }

        if (offset == SAU_RNR)
        {
            return st.SauRnr;
        }

        if (offset == SAU_RBAR || offset == SAU_RLAR)
        {
            var r = st.SauRegions[st.SauRnr & 0x7];
            return offset == SAU_RBAR ? r.Rbar : r.Rlar;
        }

        if (offset == SCB_SFSR)
        {
            return st.Sfsr;
        }

        if (offset == SCB_SFAR)
        {
            return st.Sfar;
        }

        // NVIC banks.
        if (offset == NVIC_BASE + NVIC_ISER0 || offset == NVIC_BASE + NVIC_ICER0)
        {
            return st.NvicEnabled[0];
        }

        if (offset == NVIC_BASE + NVIC_ISER1 || offset == NVIC_BASE + NVIC_ICER1)
        {
            return st.NvicEnabled[1];
        }

        if (offset == NVIC_BASE + NVIC_ISPR0 || offset == NVIC_BASE + NVIC_ICPR0)
        {
            return st.NvicPending[0];
        }

        if (offset == NVIC_BASE + NVIC_ISPR1 || offset == NVIC_BASE + NVIC_ICPR1)
        {
            return st.NvicPending[1];
        }

        if (offset == NVIC_BASE + NVIC_IABR0)
        {
            return st.NvicActive[0];
        }

        if (offset == NVIC_BASE + NVIC_IABR1)
        {
            return st.NvicActive[1];
        }

        // NVIC priority registers — 4 IRQs per reg, top nibble of each byte.
        if (offset >= NVIC_BASE + NVIC_IPR0 &&
            offset <= NVIC_BASE + NVIC_IPR_LAST &&
            (offset & 0x3) == 0)
        {
            var regIndex = (int)((offset - (NVIC_BASE + NVIC_IPR0)) >> 2);
            var result = 0u;
            for (var byteIndex = 0; byteIndex < 4; byteIndex++)
            {
                var irq = regIndex * 4 + byteIndex;
                if (irq < NUM_EXTERNAL_IRQS)
                {
                    result |= (uint)(st.NvicPriority[irq] & PRIORITY_MASK) << (8 * byteIndex + 4);
                }
            }

            return result;
        }

        // SysTick.
        if (offset == SYSTICK_BASE + SYST_CSR)
        {
            var countFlagValue = st.SystickCountFlag ? 1u << 16 : 0;
            var clkSourceValue = st.SystickClkSource ? 1u << 2 : 0;
            var tickIntValue = st.SystickIntEnable ? 1u << 1 : 0;
            var enableFlagValue = st.SystickTimer.Enable ? 1u << 0 : 0;
            st.SystickCountFlag = false;
            return countFlagValue | clkSourceValue | tickIntValue | enableFlagValue;
        }

        if (offset == SYSTICK_BASE + SYST_CVR)
        {
            return st.SystickTimer.Counter;
        }

        if (offset == SYSTICK_BASE + SYST_RVR)
        {
            return unchecked((uint)st.SystickReload);
        }

        if (offset == SYSTICK_BASE + SYST_CALIB)
        {
            return 0x0000270f;
        }

        return base.ReadUint32ViaCore(offset, core);
    }

    public override void WriteUint32ViaCore(uint offset, long value, int core)
    {
        var st = CoreState[core];
        var bits = unchecked((uint)value); // the value's 32 bits, as JavaScript's bitwise operators take them

        if (offset == SCB_ICSR)
        {
            if ((bits & ICSR_NMIPENDSET) != 0)
            {
                st.PendingNMI = true;
                MarkInterruptsUpdated(core);
            }

            if ((bits & ICSR_PENDSVSET) != 0)
            {
                st.PendingPendSV = true;
                MarkInterruptsUpdated(core);
            }

            if ((bits & ICSR_PENDSVCLR) != 0)
            {
                st.PendingPendSV = false;
            }

            if ((bits & ICSR_PENDSTSET) != 0)
            {
                st.PendingSystick = true;
                MarkInterruptsUpdated(core);
            }

            if ((bits & ICSR_PENDSTCLR) != 0)
            {
                st.PendingSystick = false;
            }

            return;
        }

        if (offset == SCB_VTOR)
        {
            st.Vtor = bits & 0xffffff00;
            return;
        }

        if (offset == SCB_AIRCR)
        {
            // Honor the VECTKEY lock token (high half must be 0x05FA).
            if (bits >> 16 != 0x05fa)
            {
                return;
            }

            st.Aircr = bits;
            return;
        }

        if (offset == SCB_SCR)
        {
            st.Scr = bits;
            return;
        }

        if (offset == SCB_CCR)
        {
            st.Ccr = bits;
            return;
        }

        if (offset == SCB_SHCSR)
        {
            st.Shcsr = bits;
            return;
        }

        if (offset == SCB_CFSR)
        {
            // W1C semantics on fault-status bits.
            st.Cfsr &= ~bits;
            return;
        }

        if (offset == SCB_HFSR)
        {
            st.Hfsr &= ~bits;
            return;
        }

        if (offset == SCB_CPACR)
        {
            st.Cpacr = bits;
            return;
        }

        if (offset == SCB_SHPR2)
        {
            st.Shpr2 = bits;
            return;
        }

        if (offset == SCB_SHPR3)
        {
            st.Shpr3 = bits;
            return;
        }

        // Floating-point registers.
        if (offset == SCB_FPCCR)
        {
            st.Fpccr = bits;
            return;
        }

        if (offset == SCB_FPCAR)
        {
            st.Fpcar = bits & ~0x3u;
            return;
        }

        if (offset == SCB_FPDSCR)
        {
            st.Fpdscr = bits;
            return;
        }

        // MPU registers.
        if (offset == MPU_CTRL)
        {
            st.MpuCtrl = bits & 0x7;
            return;
        }

        if (offset == MPU_RNR)
        {
            st.MpuRnr = bits & 0x7;
            return;
        }

        if (offset == MPU_RBAR)
        {
            st.MpuRegions[st.MpuRnr & 0x7].Rbar = bits;
            return;
        }

        if (offset == MPU_RLAR)
        {
            st.MpuRegions[st.MpuRnr & 0x7].Rlar = bits;
            return;
        }

        if (offset == MPU_MAIR0)
        {
            st.MpuMair[0] = bits;
            return;
        }

        if (offset == MPU_MAIR1)
        {
            st.MpuMair[1] = bits;
            return;
        }

        // SAU registers.
        if (offset == SAU_CTRL)
        {
            st.SauCtrl = bits & 0x3;
            return;
        }

        if (offset == SAU_RNR)
        {
            st.SauRnr = bits & 0x7;
            return;
        }

        if (offset == SAU_RBAR)
        {
            st.SauRegions[st.SauRnr & 0x7].Rbar = bits;
            return;
        }

        if (offset == SAU_RLAR)
        {
            st.SauRegions[st.SauRnr & 0x7].Rlar = bits;
            return;
        }

        if (offset == SCB_SFSR)
        {
            st.Sfsr &= ~bits; // W1C
            return;
        }

        // NVIC enable/clear/pending registers.
        if (offset == NVIC_BASE + NVIC_ISER0)
        {
            st.NvicEnabled[0] |= bits;
            MarkInterruptsUpdated(core);
            return;
        }

        if (offset == NVIC_BASE + NVIC_ISER1)
        {
            st.NvicEnabled[1] |= bits & ISER1_MASK;
            MarkInterruptsUpdated(core);
            return;
        }

        if (offset == NVIC_BASE + NVIC_ICER0)
        {
            st.NvicEnabled[0] &= ~bits;
            return;
        }

        if (offset == NVIC_BASE + NVIC_ICER1)
        {
            st.NvicEnabled[1] &= ~bits;
            return;
        }

        if (offset == NVIC_BASE + NVIC_ISPR0)
        {
            st.NvicPending[0] |= bits;
            MarkInterruptsUpdated(core);
            return;
        }

        if (offset == NVIC_BASE + NVIC_ISPR1)
        {
            st.NvicPending[1] |= bits;
            MarkInterruptsUpdated(core);
            return;
        }

        if (offset == NVIC_BASE + NVIC_ICPR0)
        {
            st.NvicPending[0] &= ~bits;
            return;
        }

        if (offset == NVIC_BASE + NVIC_ICPR1)
        {
            st.NvicPending[1] &= ~bits;
            return;
        }

        // NVIC priority registers.
        if (offset >= NVIC_BASE + NVIC_IPR0 &&
            offset <= NVIC_BASE + NVIC_IPR_LAST &&
            (offset & 0x3) == 0)
        {
            var regIndex = (int)((offset - (NVIC_BASE + NVIC_IPR0)) >> 2);
            for (var byteIndex = 0; byteIndex < 4; byteIndex++)
            {
                var irq = regIndex * 4 + byteIndex;
                if (irq < NUM_EXTERNAL_IRQS)
                {
                    var newPriority = (bits >> (8 * byteIndex + 4)) & PRIORITY_MASK;
                    st.NvicPriority[irq] = (byte)newPriority;
                }
            }

            MarkInterruptsUpdated(core);
            return;
        }

        // SysTick.
        if (offset == SYSTICK_BASE + SYST_CSR)
        {
            st.SystickClkSource = (bits & (1 << 2)) != 0;
            st.SystickIntEnable = (bits & (1 << 1)) != 0;
            st.SystickTimer.Enable = (bits & 1) != 0;
            return;
        }

        if (offset == SYSTICK_BASE + SYST_CVR)
        {
            // kept from rp2350js: the counter goes on down from 0 through 0xffffff (its top), and RVR is loaded only
            // when the alarm fires at 0, so after a CVR write (and after the first enable) the first wrap takes 2^24
            // ticks; the silicon loads RVR at the next tick (the ARMv8-M ARM, SysTick)
            st.SystickTimer.Set(0);
            // ARMv8-M §B3.3: a CVR write of any value also clears COUNTFLAG.
            st.SystickCountFlag = false;
            return;
        }

        if (offset == SYSTICK_BASE + SYST_RVR)
        {
            st.SystickReload = value;
            return;
        }

        base.WriteUint32ViaCore(offset, value, core);
    }

    /// <summary>Helper to fetch the M33Registers for a given core index.</summary>
    private M33Registers CoreRegs(int core) => Rpchip.Core[core].Regs;

    /// <summary>Same reasoning as coreRegs() — ICpuCore has no `interruptsUpdated` property.</summary>
    private void MarkInterruptsUpdated(int core)
    {
        Rpchip.Core[core].InterruptsUpdated = true;
    }

    /// <summary>
    /// Find the lowest-numbered pending external or system exception vector.
    /// Used by ICSR reads. Caller must have already confirmed *some* exception
    /// is pending. Returns the vector number (16+ for external IRQs, lower for
    /// PendSV=14 / SysTick=15).
    /// </summary>
    private static int LowestPendingVector(M33CoreState st)
    {
        // System exceptions (lower vector numbers take precedence at the same
        // priority; we report the lowest *vector number*).
        if (st.PendingPendSV)
        {
            return 14;
        }

        if (st.PendingSystick)
        {
            return 15;
        }

        for (var bank = 0; bank < 2; bank++)
        {
            var pending = st.NvicPending[bank];
            if (pending != 0)
            {
                for (var bit = 0; bit < 32; bit++)
                {
                    if ((pending & (1u << bit)) != 0)
                    {
                        return 16 + bank * 32 + bit;
                    }
                }
            }
        }

        return 0;
    }
}

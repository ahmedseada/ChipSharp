// Ported to C# from c1570/rp2350js src/cortex-m33/core.ts at commit b0d4cd4494bf80ee5497934113276da66e73f954 (the
// commit tools/rp2350-sim/setup.mjs pins), changed: C# names and types (the module's constants EXC_*, NO_PENDING_FAULT
// are CortexM33Core's; cycles a double, as JavaScript's number; pendingFault an int; currentInstrAddr and the addresses
// uints, the same 32 bits as JavaScript's numbers, which the chip takes after its >>> 0; the PPB's registers uints, see
// Rp2350/PpbRp2350.cs); the chip is an ICortexMChip (memory, PPB state, logger), and a value written goes to it as
// a uint, the low 32 bits of the TypeScript's number (rp2350js's chip gets an exception frame's return address,
// `returnAddr & ~1`, as a negative int32 from 0x80000000 up, which shows only in a frame pushed into the PPB, whose
// unimplemented-register warning prints the value); ICpuCore is not ported (the RP2350's Hazard3 cores are not), but
// its members are kept (GetCycles, AddCycles, SetOtherCore, SetTimerInterrupt); onBreak an Action of uint, blTaken the
// delegate BlTaken; the Errors JavaScript throws are InvalidOperationExceptions with the same text (an address written
// as JavaScript's toString(16) writes its int32, with a minus sign from 0x80000000 up); deliverFault's switch throws
// for a value no Fault has (JavaScript would take an exception numbered undefined; nothing sets one); a read of the
// NVIC's priorities past their 52 (ExceptionPriority of an IPSR above 67, restored from a stacked xPSR) gives 0, as
// JavaScript's undefined << 4 does; executeThumb16 and executeThumb32 are ExecuteThumb16.Execute and
// ExecuteThumb32.Execute (C# does not allow a method named as its class); no save-state code (transferState). Moved
// from src/ChipSharp.Simulators/Rp2350/ to CortexM/ (namespace ChipSharp.Simulators.CortexM) in W6g, to share the core
// with the ARMv7-M chips (docs/contributing/chipsim-arm.md): the chip it was given, the RP2350's IM33Chip, is now the
// ICortexMChip that IM33Chip extends, and ppb() returns the CortexMCoreState the RP2350's M33CoreState derives from;
// the constructor takes a CortexMProfile (ChipSharp's own, CortexMProfile.cs), the RP2350's being
// CortexMProfile.Rp2350, whose interrupt lines and priority bits are the 52 and the mask 0xe0 the TypeScript writes in
// setInterrupt, checkForInterrupts and exceptionPriority. Nothing else: the same order of operations, the same cycle
// counts, the same memory accesses in the same order.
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
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;
using ChipSharp.Simulators.Rp2;
using ChipSharp.Simulators.Rp2040;

namespace ChipSharp.Simulators.CortexM;

public enum Fault
{
    UsageFault,
    MemManage,
    BusFault,
    Nmi,
}

public enum ExecutionModeM33
{
    Thread,
    Handler,
}

/// <summary>
/// Cortex-M33 CPU core (ARMv8-M Mainline + Security + FPU + DSP).
/// See RP2350 datasheet §3.7. It reaches its chip only through <see cref="ICortexMChip"/>. With an ARMv7-M
/// <see cref="CortexMProfile"/> it is a Cortex-M3 or M4F instead, whose exceptions are Renode's NVIC's
/// (CortexM33Core.ArmV7M.cs).
/// </summary>
public sealed partial class CortexM33Core
{
    /// <summary>Exception numbers per ARMv8-M.</summary>
    public const int EXC_RESET = 1;
    public const int EXC_NMI = 2;
    public const int EXC_HARDFAULT = 3;
    public const int EXC_MEMMANAGE = 4;
    public const int EXC_BUSFAULT = 5;
    public const int EXC_USAGEFAULT = 6;
    public const int EXC_SECUREFAULT = 7;
    public const int EXC_SVCALL = 11;
    public const int EXC_DEBUGMON = 12;
    public const int EXC_PENDSV = 14;
    public const int EXC_SYSTICK = 15;

    /// <summary>First external IRQ vector number.</summary>
    public const int EXC_EXTERNAL = 16;

    // `pendingFault` when no fault is pending. A `null` used to play this role, which the
    // C build turned into 0: the same value as Fault.UsageFault, so a pending UsageFault
    // read as "none" there.
    public const int NO_PENDING_FAULT = -1;

    private const int CONTROL_FPCA = 1 << 2;
    private const uint FPCCR_LSPEN = 1u << 30;
    private const uint FPCCR_LSPACT = 1u << 0;
    private const uint UFSR_STKOF = 1u << 20;
    private const uint HFSR_FORCED = 1u << 30;
    private const uint SHCSR_MEMFAULTENA = 1u << 16;
    private const uint SHCSR_BUSFAULTENA = 1u << 17;
    private const uint SHCSR_USGFAULTENA = 1u << 18;

    // the profile's NVIC: its interrupt lines and the mask of the priority bits compared (rp2350js's 52 and 0xe0)
    private readonly int interruptLines;
    private readonly int priorityMask;

    /// <param name="chip">What the core reaches: memory, logger, PPB state, coprocessors.</param>
    /// <param name="coreLabel">The core's name in log lines.</param>
    /// <param name="coreIndex">Its index on the chip (the RP2350's two cores: 0 and 1).</param>
    /// <param name="profile">What the core is (<see cref="CortexMProfile.Rp2350"/> for the RP2350's).</param>
    /// <param name="nvic">
    /// The NVIC an ARMv7-M profile's exceptions go through (Renode's, ported; the core attaches itself to it); none for
    /// the RP2350's, whose exceptions are its PPB's.
    /// </param>
    public CortexM33Core(ICortexMChip chip, string coreLabel, int coreIndex, CortexMProfile profile, INVIC? nvic = null)
    {
        ArgumentNullException.ThrowIfNull(chip);
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();
        Profile = profile;
        Chip = chip;
        CoreLabel = coreLabel;
        CoreIndex = coreIndex;
        interruptLines = profile.InterruptLines;
        priorityMask = profile.PriorityMask;
        Regs.Reset();
        FpResultScratch = new FpResult();
        ImmCarryScratch = new ImmCarry();
        Mul64Scratch = new Mul64Result();

        // the architecture: ARMv7-M's decoder, step, time and registers' layout (CortexM33Core.ArmV7M.cs); the exception
        // model: Renode's NVIC (which Validate makes go with ARMv7-M)
        armV7 = profile.IsArmV7M;
        if (armV7)
        {
            Regs.ArchitecturalItLayout = true;
            Regs.GeApart = true;
        }

        if (profile.Exceptions == CortexMExceptionModel.RenodeNvic)
        {
            ArgumentNullException.ThrowIfNull(nvic);
            v7Nvic = nvic;
            v7State = new CortexMCoreState(0);
            ResetArmV7();
            nvic.AttachCPU(this);
        }
        else if (nvic is not null)
        {
            throw new ArgumentException("The RP2350's profile takes no NVIC: its exceptions are its PPB's.", nameof(nvic));
        }
    }

    /// <summary>What the core is: its architecture (its time and coprocessors too), quirks, FPU, NVIC, exceptions.</summary>
    public CortexMProfile Profile { get; }

    public M33Registers Regs { get; } = new();

    /// <summary>Monotonically increasing per-core cycle count.</summary>
    public double Cycles { get; set; }

    public double GetCycles() => Cycles;

    public void AddCycles(double delta)
    {
        Cycles += delta;
    }

    /// <summary>True while parked in WFI.</summary>
    public bool Waiting { get; set; }

    /// <summary>True when a WFE event has been latched but not yet consumed.</summary>
    public bool EventRegistered { get; set; }

    /// <summary>Set when IRQ pending state changes; cleared by checkForInterrupts().</summary>
    public bool InterruptsUpdated { get; set; }

    /// <summary>How many bytes to rewind the last break instruction (BKPT/UDF).</summary>
    public int BreakRewind { get; set; }

    /// <summary>Address of the instruction currently being executed (for sync-fault return).</summary>
    public uint CurrentInstrAddr { get; set; }

    // System exception pending flags.
    public bool PendingSVCall { get; set; }

    public int PendingFault { get; set; } = NO_PENDING_FAULT;

    /// <summary>Current execution mode (Thread vs Handler).</summary>
    public ExecutionModeM33 CurrentMode { get; set; } = ExecutionModeM33.Thread;

    /// <summary>Security state: true=Secure, false=Non-secure. Reset defaults to Secure.</summary>
    public bool Secure { get; set; } = true;

    /// <summary>Sibling core for SEV (send-event) inter-core wakeup. Set by the chip.</summary>
    public CortexM33Core OtherCore { get; set; } = null!;

    public void SetOtherCore(CortexM33Core other)
    {
        OtherCore = other;
    }

    /// <summary>Hook fired on BKPT / UDF trap.</summary>
    public Action<uint>? OnBreak { get; set; }

    /// <summary>Hook fired on BL / BLX (profiler / trace).</summary>
    public Action<CortexM33Core, bool> BlTaken { get; set; } = static (_, _) => { };

    /// <summary>
    /// Reusable out-parameter scratch for fpu-helpers.ts's f32 ops (see FpResult) —
    /// owned here because fpuExecute is a free function with no instance of its own.
    /// </summary>
    public FpResult FpResultScratch { get; }

    /// <summary>
    /// Reusable out-parameter scratch for execute-thumb32.ts's thumbExpandImm/
    /// thumbExpandImmC (see ImmCarry's own comment) — same reasoning/pattern as
    /// FpResultScratch above.
    /// </summary>
    public ImmCarry ImmCarryScratch { get; }

    /// <summary>
    /// Reusable out-parameter scratch for execute-thumb32.ts's mul64/mul64Signed (see
    /// Mul64Result's own comment) — same reasoning/pattern as FpResultScratch above.
    /// </summary>
    public Mul64Result Mul64Scratch { get; }

    public ICortexMChip Chip { get; }

    public string CoreLabel { get; }

    public int CoreIndex { get; }

    public ILogger Logger => Chip.Logger;

    public uint PC
    {
        get => Regs.Pc;
        set => Regs.Pc = value;
    }

    /// <summary>
    /// Fetch the per-core PPB state if the chip is ARM. (ARMv7-M profiles: the core's own, the registers Renode's NVIC
    /// passes through to it.)
    /// </summary>
    public CortexMCoreState Ppb() => v7State ?? Chip.CoreState(CoreIndex);

    // SEV (send-event): wake the sibling core if it's sleeping, otherwise latch
    // a pending event so its next WFE returns immediately.
    public void FireSEV()
    {
        if (armV7)
        {
            // ARMv7-M profile: one core, whose own event register SEV sets (DDI 0403E, B1.5.18)
            EventRegistered = true;
            return;
        }

        if (OtherCore.Waiting)
        {
            OtherCore.Waiting = false;
        }
        else
        {
            OtherCore.EventRegistered = true;
        }
    }

    /// <summary>
    /// Reset the core to its post-boot state.
    /// </summary>
    /// <param name="enableCoprocessors">When true, sets CPACR to enable full access to
    /// all 8 coprocessor slots (CP0-CP11) directly. See `RP2350.reset()`.</param>
    public void Reset(bool enableCoprocessors = false)
    {
        if (armV7)
        {
            ResetArmV7();
            return;
        }

        Regs.Reset();
        Cycles = 0;
        Waiting = false;
        EventRegistered = false;
        InterruptsUpdated = false;
        PendingSVCall = false;
        PendingFault = NO_PENDING_FAULT;
        CurrentMode = ExecutionModeM33.Thread;
        Secure = true;

        if (enableCoprocessors)
        {
            Ppb().Cpacr = 0x00ffcf03;
        }

        // ARMv8-M hardware reset: load initial MSP from [VTOR+0] and the reset
        // vector from [VTOR+4] (bit0 forced to 1 in the vector table to select
        // Thumb state; masked off here since regs.pc always holds a plain
        // word-aligned address).
        var vtor = Ppb().Vtor;
        var initialSp = Chip.ReadUint32(vtor);
        Regs.Msp = initialSp;
        Regs.Sp = initialSp;
        Regs.Pc = Chip.ReadUint32(vtor + 4) & ~1u;
    }

    public void SetTimerInterrupt(bool value)
    {
        // Cortex-M has no machine timer interrupt line.
    }

    /// <summary>
    /// Assert / deassert a hardware interrupt. Routes into the per-core NVIC
    /// pending bit array (held on the PPB peripheral so it's reachable from
    /// MMIO writes too).
    /// </summary>
    public void SetInterrupt(int irq, bool value)
    {
        if (irq < 0 || irq >= interruptLines)
        {
            return;
        }

        var st = Ppb();
        var bank = irq < 32 ? 0 : 1;
        var bit = irq < 32 ? irq : irq - 32;
        var mask = 1u << bit;
        if (value)
        {
            if ((st.NvicPending[bank] & mask) == 0)
            {
                st.NvicPending[bank] |= mask;
                InterruptsUpdated = true;
                if (Waiting && CheckForInterrupts())
                {
                    Waiting = false;
                }
            }
        }
        else
        {
            st.NvicPending[bank] &= ~mask;
        }
    }

    /// <summary>
    /// Find the highest-priority pending exception that beats the current
    /// execution priority, and enter its handler. Implements PRIMASK / FAULTMASK
    /// / BASEPRI masking + 16-level priority arbitration.
    ///
    /// Returns true if a handler was entered.
    /// </summary>
    public bool CheckForInterrupts()
    {
        var regs = Regs;
        var st = Ppb();

        // Compute current execution priority.
        var currentPriority = regs.Ipsr == 0 ? 0x100 : ExceptionPriority(regs.Ipsr);
        if (regs.Primask != 0)
        {
            currentPriority = Math.Min(currentPriority, 0);
        }

        if (regs.Faultmask != 0)
        {
            currentPriority = Math.Min(currentPriority, -1);
        }

        if (regs.Basepri != 0)
        {
            currentPriority = Math.Min(currentPriority, regs.Basepri & priorityMask);
        }

        // kept from rp2350js: the first pending exception, in the order NMI, SVCall, PendSV, SysTick, interrupts, that
        // beats the current priority is taken, not the one of highest priority; priorities are compared by their top
        // 3 bits (& 0xe0, the profile's PriorityMask), where the RP2350's M33 has 4 (16 levels); the silicon takes the
        // highest
        if (st.PendingNMI && ExceptionPriority(EXC_NMI) < currentPriority)
        {
            st.PendingNMI = false;
            ExceptionEntry(EXC_NMI);
            return true;
        }

        if (PendingSVCall && ExceptionPriority(EXC_SVCALL) < currentPriority)
        {
            PendingSVCall = false;
            ExceptionEntry(EXC_SVCALL);
            return true;
        }

        if (st.PendingPendSV && ExceptionPriority(EXC_PENDSV) < currentPriority)
        {
            st.PendingPendSV = false;
            ExceptionEntry(EXC_PENDSV);
            return true;
        }

        if (st.PendingSystick && ExceptionPriority(EXC_SYSTICK) < currentPriority)
        {
            st.PendingSystick = false;
            ExceptionEntry(EXC_SYSTICK);
            return true;
        }

        // External IRQs: highest-priority (lowest number) wins. Priorities are
        // stored as the top nibble (4-bit); convert to the unified &0xE0 byte
        // scale used by exceptionPriority / BASEPRI / system exceptions.
        var bestVector = -1;
        var bestPriority = currentPriority;
        for (var irq = 0; irq < interruptLines; irq++)
        {
            var bank = irq < 32 ? 0 : 1;
            var bit = irq < 32 ? irq : irq - 32;
            if ((st.NvicPending[bank] & (1u << bit)) != 0 && (st.NvicEnabled[bank] & (1u << bit)) != 0)
            {
                var pri = (st.NvicPriority[irq] << 4) & priorityMask;
                if (pri < bestPriority)
                {
                    bestPriority = pri;
                    bestVector = EXC_EXTERNAL + irq;
                }
            }
        }

        if (bestVector >= 0)
        {
            var irq = bestVector - EXC_EXTERNAL;
            var bank = irq < 32 ? 0 : 1;
            var bit = irq < 32 ? irq : irq - 32;
            st.NvicPending[bank] &= ~(1u << bit);
            st.NvicActive[bank] |= 1u << bit;
            ExceptionEntry(bestVector);
            return true;
        }

        InterruptsUpdated = false;
        return false;
    }

    /// <summary>Compute the priority of a given exception vector.</summary>
    private int ExceptionPriority(int excNum)
    {
        var st = Ppb();
        switch (excNum)
        {
            case EXC_RESET:
                return -3;
            case EXC_NMI:
                return -2;
            case EXC_HARDFAULT:
                return -1;
            case EXC_SVCALL:
                // SVCall priority is SHPR2 byte 0 (bits [31:24]). Unified &0xE0 scale.
                return (int)((st.Shpr2 >> 24) & (uint)priorityMask);
            case EXC_PENDSV:
                // PendSV priority is SHPR3 byte 1 (bits [23:16]).
                return (int)((st.Shpr3 >> 16) & (uint)priorityMask);
            case EXC_SYSTICK:
                // SysTick priority is SHPR3 byte 0 (bits [31:24]).
                return (int)((st.Shpr3 >> 24) & (uint)priorityMask);
            default:
                if (excNum >= EXC_EXTERNAL)
                {
                    // External IRQ priorities are stored as the top nibble (4-bit) of the
                    // byte; shift to full-byte and mask to the unified &0xE0 scale.
                    // (An IPSR past the 52 interrupts, restored from a stacked xPSR, reads past the Uint8Array's
                    // end: undefined, which << makes 0.)
                    var irq = excNum - EXC_EXTERNAL;
                    return ((irq < st.NvicPriority.Length ? st.NvicPriority[irq] : 0) << 4) & priorityMask;
                }

                return 0x100; // unused / reserved
        }
    }

    /// <summary>Exception entry with FP stacking, stack-limit check, lockup detection.</summary>
    public void ExceptionEntry(int excNum)
    {
        var regs = Regs;
        var st = Ppb();

        // Lockup: HardFault-in-HardFault. Real hardware enters a "stable fault"
        // state and stops fetching; we just return without taking the exception.
        if (excNum == EXC_HARDFAULT && regs.Ipsr == EXC_HARDFAULT)
        {
            return;
        }

        regs.SyncSpToBanked();
        var usePsp = !regs.InHandlerMode() && regs.ActiveSpIsPsp();
        var originalSp = usePsp ? regs.Psp : regs.Msp;
        var alignedSp = unchecked((int)originalSp) & ~0x7;
        // kept from rp2350js: an SP of 0x80000000 or above, read from R13 (a uint32), never equals its int32 aligned
        // copy, so the frame is stacked as padded (bit 9 of the stacked xPSR set, 4 more bytes popped on the return);
        // the silicon pads only an SP that is not 8-aligned
        var wasPadded = alignedSp != originalSp;

        var hadFp = (regs.Control & CONTROL_FPCA) != 0;
        var fpExtra = hadFp ? 72 : 0;
        var frameSp = unchecked((uint)((long)alignedSp - 0x20 - fpExtra));

        // Stack-limit check.
        var limit = usePsp ? regs.Psplim : regs.Msplim;
        if (limit > 0 && frameSp < limit)
        {
            st.Cfsr |= UFSR_STKOF;
            regs.Control &= ~0x2;
            regs.SyncSpFromBanked();
            PendingFault = (int)Fault.UsageFault;
            return;
        }

        // Stacked xPSR.
        const uint itMask = 0x0600fc00;
        var itBits = ((regs.ItState & 0xc0) << 19) | ((regs.ItState & 0x3f) << 10);
        var stackedXpsr = (regs.Xpsr & ~itMask) | itBits;
        if (wasPadded)
        {
            stackedXpsr |= 1u << 9;
        }

        // Push basic frame.
        Chip.WriteUint32(frameSp, regs.R[0]);
        Chip.WriteUint32(frameSp + 4, regs.R[1]);
        Chip.WriteUint32(frameSp + 8, regs.R[2]);
        Chip.WriteUint32(frameSp + 12, regs.R[3]);
        Chip.WriteUint32(frameSp + 16, regs.R[12]);
        Chip.WriteUint32(frameSp + 20, regs.Lr);
        // Return address: synchronous faults (3-7) retry the faulting instruction
        // (currentInstrAddr); async exceptions (SVC, PendSV, SysTick, IRQs) return
        // to the next instruction (regs.pc).
        var returnAddr =
            excNum >= EXC_HARDFAULT && excNum <= EXC_SECUREFAULT ? CurrentInstrAddr : regs.Pc;
        Chip.WriteUint32(frameSp + 24, returnAddr & ~1u);
        Chip.WriteUint32(frameSp + 28, stackedXpsr);

        // FP context.
        if (hadFp)
        {
            var fpRegionSp = frameSp + 0x20;
            st.Fpcar = fpRegionSp;
            if ((st.Fpccr & FPCCR_LSPEN) != 0)
            {
                st.Fpccr |= FPCCR_LSPACT;
            }
            else
            {
                // kept from rp2350js: S0-S15 are stacked as their values' whole parts (regs.s[i] >>> 0), not their
                // bits; the silicon stacks the bits
                for (var i = 0; i < 16; i++)
                {
                    Chip.WriteUint32(fpRegionSp + (uint)(i * 4), Js.ToUint32(regs.S[i]));
                }

                Chip.WriteUint32(fpRegionSp + 64, regs.Fpscr);
                Chip.WriteUint32(fpRegionSp + 68, 0);
            }
        }

        if (usePsp)
        {
            regs.Psp = frameSp;
        }
        else
        {
            regs.Msp = frameSp;
        }

        // EXC_RETURN: FType[4]=0 when FP frame present.
        var excReturn = hadFp ? 0xffffffe0 : 0xfffffff0;
        if (regs.InHandlerMode())
        {
            excReturn |= 0x1;
        }
        else if (usePsp)
        {
            excReturn |= 0xd;
        }
        else
        {
            excReturn |= 0x9;
        }

        regs.Lr = excReturn;

        var vector = Chip.ReadUint32(st.Vtor + (uint)excNum * 4);
        regs.Pc = vector & ~1u;

        regs.Xpsr = (regs.Xpsr & ~0x1ffu) | (uint)excNum;
        regs.Control &= ~0x2;
        regs.Control &= ~CONTROL_FPCA;
        regs.ItState = 0;
        regs.SyncSpFromBanked();
        CurrentMode = ExecutionModeM33.Handler;
        EventRegistered = true;
    }

    /// <summary>Exception return: pop frame, FP unstacking, integrity check, tail-chain.</summary>
    public void ExceptionReturn(uint excReturn)
    {
        var regs = Regs;
        var st = Ppb();
        var returnToPsp = (excReturn & 0x4) != 0;
        var returnToHandler = (excReturn & 0x8) == 0;
        var hadFpFrame = (excReturn & 0x10) == 0;

        // Integrity check: FType must match lazy-FP state.
        var lspact = (st.Fpccr & FPCCR_LSPACT) != 0;
        if (hadFpFrame ? !lspact && st.Fpcar == 0 : lspact)
        {
            st.Cfsr |= 1u << 17; // INVPC
            PendingFault = (int)Fault.UsageFault;
            return;
        }

        regs.SyncSpToBanked();
        // the chip takes the address after its >>> 0, so an int32 MSP or PSP is its uint32
        var frameSp = unchecked((uint)(returnToPsp ? regs.Psp : regs.Msp));

        // Pop basic frame.
        regs.R[0] = Chip.ReadUint32(frameSp);
        regs.R[1] = Chip.ReadUint32(frameSp + 4);
        regs.R[2] = Chip.ReadUint32(frameSp + 8);
        regs.R[3] = Chip.ReadUint32(frameSp + 12);
        regs.R[12] = Chip.ReadUint32(frameSp + 16);
        regs.Lr = Chip.ReadUint32(frameSp + 20);
        var newPc = Chip.ReadUint32(frameSp + 24);
        var psr = Chip.ReadUint32(frameSp + 28);

        // Lazy FP flush + pop. The FP region lives at frameSp + 0x20 (above the
        // basic frame), computed from the local popping SP — NOT from the global
        // st.fpcar, which is overwritten by each FP-frame entry and would be wrong
        // for nested FP exceptions.
        if (hadFpFrame && lspact)
        {
            FlushLazyFp();
        }

        if (hadFpFrame)
        {
            var fpRegionSp = frameSp + 0x20;
            for (var i = 0; i < 16; i++)
            {
                // kept from rp2350js: the stacked word comes back as a number (a Float32Array keeps its nearest
                // float), not as bits
                regs.S[i] = (float)(double)Chip.ReadUint32(fpRegionSp + (uint)(i * 4));
            }

            regs.Fpscr = Chip.ReadUint32(fpRegionSp + 64);
        }

        var padBit = (psr & (1u << 9)) != 0 ? 4u : 0;
        var frameSize = 0x20 + (hadFpFrame ? 72u : 0) + padBit;
        var newSp = frameSp + frameSize;
        if (returnToPsp)
        {
            regs.Psp = newSp;
        }
        else
        {
            regs.Msp = newSp;
        }

        // Restore xPSR: force T-bit (always Thumb), strip alignment pad (bit 9)
        // and IT bits [26:25,15:10] (IT state lives in the separate itState field).
        const uint IT_MASK = 0x0600fc00;
        regs.Xpsr = (psr | 0x01000000) & ~(1u << 9) & ~IT_MASK;
        // Decode IT state from the stacked xPSR: bits [26:25] ← IT[7:6], [15:10] ← IT[5:0].
        regs.ItState = (((psr >> 19) & 0xc0) | ((psr >> 10) & 0x3f)) & 0xff;
        regs.Pc = newPc & ~1u;

        if (returnToHandler)
        {
            CurrentMode = ExecutionModeM33.Handler;
            regs.Control &= ~0x2;
        }
        else
        {
            CurrentMode = ExecutionModeM33.Thread;
            if (returnToPsp)
            {
                regs.Control |= 0x2;
            }
            else
            {
                regs.Control &= ~0x2;
            }
        }

        regs.SyncSpFromBanked();

        // kept from rp2350js: IPSR is read after the stacked xPSR is restored, so the active bit cleared is that of the
        // exception returned to (none for Thread mode), not of the one returning; the silicon clears the returning
        // exception's
        var wasActiveVector = regs.Ipsr;
        if (wasActiveVector >= EXC_EXTERNAL)
        {
            var irq = wasActiveVector - EXC_EXTERNAL;
            var bank = irq < 32 ? 0 : 1;
            var bit = irq < 32 ? irq : irq - 32;
            st.NvicActive[bank] &= ~(1u << bit);
        }

        if (!returnToHandler)
        {
            regs.Xpsr &= ~0x1ffu;
        }

        // CONTROL.FPCA = NOT EXC_RETURN[4] = hadFpFrame, in ALL cases (both Thread
        // and Handler return). FPCA=1 iff an FP frame was stacked on entry.
        if (hadFpFrame)
        {
            regs.Control |= CONTROL_FPCA;
        }
        else
        {
            regs.Control &= ~CONTROL_FPCA;
        }

        InterruptsUpdated = true;
        EventRegistered = true;
    }

    /// <summary>Flush lazy FP state to the reserved frame.</summary>
    public void FlushLazyFp()
    {
        var regs = Regs;
        var st = Ppb();
        if ((st.Fpccr & FPCCR_LSPACT) == 0)
        {
            return;
        }

        var fpRegionSp = st.Fpcar;
        for (var i = 0; i < 16; i++)
        {
            Chip.WriteUint32(fpRegionSp + (uint)(i * 4), Js.ToUint32(regs.S[i]));
        }

        Chip.WriteUint32(fpRegionSp + 64, regs.Fpscr);
        st.Fpccr &= ~FPCCR_LSPACT;
        regs.Control |= CONTROL_FPCA;
    }

    /// <summary>Deliver a synchronous fault, escalating to HardFault if handler disabled.</summary>
    public void DeliverFault(Fault fault)
    {
        var st = Ppb();
        int excNum;
        switch (fault)
        {
            case Fault.UsageFault:
                if ((st.Shcsr & SHCSR_USGFAULTENA) != 0)
                {
                    excNum = EXC_USAGEFAULT;
                }
                else
                {
                    st.Hfsr |= HFSR_FORCED;
                    excNum = EXC_HARDFAULT;
                }

                break;
            case Fault.MemManage:
                if ((st.Shcsr & SHCSR_MEMFAULTENA) != 0)
                {
                    excNum = EXC_MEMMANAGE;
                }
                else
                {
                    st.Hfsr |= HFSR_FORCED;
                    excNum = EXC_HARDFAULT;
                }

                break;
            case Fault.BusFault:
                if ((st.Shcsr & SHCSR_BUSFAULTENA) != 0)
                {
                    excNum = EXC_BUSFAULT;
                }
                else
                {
                    st.Hfsr |= HFSR_FORCED;
                    excNum = EXC_HARDFAULT;
                }

                break;
            case Fault.Nmi:
                excNum = EXC_NMI;
                break;
            default:
                throw new InvalidOperationException(
                    $"no fault numbered {((int)fault).ToString(CultureInfo.InvariantCulture)}");
        }

        ExceptionEntry(excNum);
    }

    /// <summary>
    /// BX/POP-PC write to PC: detect EXC_RETURN magic and trigger exception
    /// return when in Handler mode. Per ARMv8-M §B1.5.2, EXC_RETURN bits
    /// [31:24]=0xff.
    /// </summary>
    public void BxWritePC(uint address)
    {
        if (armV7)
        {
            BxWritePCArmV7(address);
            return;
        }

        if (Regs.InHandlerMode() && address >> 24 == 0xff)
        {
            ExceptionReturn(address & 0x0fffffff);
        }
        else
        {
            Regs.Pc = address & ~1u;
        }
    }

    /// <summary>
    /// Byte-composed unaligned memory access helpers. Only LDR/STR (single
    /// register), LDRH/STRH, and TBH may access unaligned addresses in Normal
    /// memory (ARMv8-M ARM §B8.3 / RP2350 datasheet) — LDM/STM, LDRD/STRD, and
    /// the exclusive/acquire-release family require natural alignment and fault
    /// otherwise (the chip's ReadUint32/WriteUint32/ReadUint16/WriteUint16 throw
    /// on misalignment; callers executing those opcodes must keep calling them
    /// directly instead of these helpers).
    /// </summary>
    public uint ReadUint32Unaligned(uint address)
    {
        if ((address & 0x3) == 0)
        {
            return Chip.ReadUint32(address);
        }

        return Chip.ReadUint8(address) |
            (Chip.ReadUint8(address + 1) << 8) |
            (Chip.ReadUint8(address + 2) << 16) |
            (Chip.ReadUint8(address + 3) << 24);
    }

    public void WriteUint32Unaligned(uint address, uint value)
    {
        if ((address & 0x3) == 0)
        {
            Chip.WriteUint32(address, value);
            return;
        }

        Chip.WriteUint8(address, value & 0xff);
        Chip.WriteUint8(address + 1, (value >> 8) & 0xff);
        Chip.WriteUint8(address + 2, (value >> 16) & 0xff);
        Chip.WriteUint8(address + 3, (value >> 24) & 0xff);
    }

    public uint ReadUint16Unaligned(uint address)
    {
        if ((address & 0x1) == 0)
        {
            return Chip.ReadUint16(address);
        }

        return Chip.ReadUint8(address) | (Chip.ReadUint8(address + 1) << 8);
    }

    public void WriteUint16Unaligned(uint address, uint value)
    {
        if ((address & 0x1) == 0)
        {
            Chip.WriteUint16(address, value);
            return;
        }

        Chip.WriteUint8(address, value & 0xff);
        Chip.WriteUint8(address + 1, (value >> 8) & 0xff);
    }

    public void ExecuteInstructionsUpTo(double cycle)
    {
        if (armV7)
        {
            while (Cycles < cycle)
            {
                ExecuteInstructionArmV7();
            }

            return;
        }

        // Parked in WFI/WFE: executeInstruction() would just tick `cycles` by one per
        // call, and nothing in this window can wake us — the other core isn't executing,
        // and peripherals/the clock only advance after the caller's catch-up loop
        // returns. So landing on `cycle` directly is exactly what the loop would have
        // produced, in O(1) instead of O(cycle - cycles).
        if (Waiting)
        {
            if (Cycles < cycle)
            {
                Cycles = cycle;
            }

            return;
        }

        while (Cycles < cycle)
        {
            ExecuteInstruction();
        }
    }

    /// <summary>
    /// Execute one instruction: Thumb-16 / Thumb-32 dispatch, IT-block handling,
    /// and exception entry on pending IRQs.
    /// </summary>
    public int ExecuteInstruction()
    {
        if (armV7)
        {
            return ExecuteInstructionArmV7();
        }

        if (Waiting)
        {
            Cycles++;
            return 1;
        }

        if (InterruptsUpdated)
        {
            if (CheckForInterrupts())
            {
                if (PendingFault != NO_PENDING_FAULT)
                {
                    var pending = PendingFault;
                    PendingFault = NO_PENDING_FAULT;
                    DeliverFault((Fault)pending);
                }

                Cycles += 12;
                return 12;
            }
        }

        var regs = Regs;
        var opcodePC = regs.Pc & ~1u;
        CurrentInstrAddr = opcodePC;
        var opcode = Chip.ReadUint16(opcodePC);

        // Detect 32-bit Thumb instruction (prefix 0b11101 / 0b11110 / 0b11111
        // in bits [15:11] per ARMv7-M §A5.1). Fetch the second halfword upfront.
        var wide = ExecuteThumb32.IsThumb32(opcode);
        var opcode2 = wide ? Chip.ReadUint16(opcodePC + 2) : 0;

        // IT-block evaluation: if we're inside an IT block, gate execution on
        // the current instruction's cond.
        var inItBlock = regs.ItState != 0;
        var pass = true;
        if (inItBlock)
        {
            // ITSTATE[7:4] already holds the effective condition for this instruction
            // (advanceItState shifts the then/else bit into cond[0] each step), so no
            // manual inversion is needed here.
            pass = Conditions.ConditionPassed(regs, (regs.ItState >> 4) & 0xf);
        }

        // Rebase on `opcodePC` (already masked even), not raw `regs.pc`.
        regs.Pc = opcodePC + 2;
        if (wide)
        {
            regs.Pc = opcodePC + 4;
        }

        int deltaCycles;
        if (pass)
        {
            if (wide)
            {
                // Thumb-32 dispatch.
                var result = ExecuteThumb32.Execute(this, opcodePC, opcode, opcode2);
                deltaCycles = result < 0 ? 1 : result;
                if (result < 0)
                {
                    // An unimplemented opcode is almost certainly an emulator bug.
                    // Skip the throw when a fault is already pending (e.g. NOCP from a
                    // disabled CP10/11).
                    if (PendingFault == NO_PENDING_FAULT)
                    {
                        throw new InvalidOperationException(
                            $"Unimplemented Thumb-32 instruction at 0x{JsHex(unchecked((int)opcodePC))} " +
                            $"(0x{JsHex(opcode)} 0x{JsHex(opcode2)})");
                    }
                }
            }
            else
            {
                var result = ExecuteThumb16.Execute(this, opcodePC, opcode);
                if (result == -1)
                {
                    // Should have been caught by isThumb32 — treat as unimplemented.
                    // kept from rp2350js: an encoding it does not decode throws (an Error); the silicon takes a
                    // UsageFault (UNDEFINSTR)
                    if (PendingFault == NO_PENDING_FAULT)
                    {
                        throw new InvalidOperationException(
                            $"Unimplemented Thumb-16 instruction at 0x{JsHex(unchecked((int)opcodePC))} (0x{JsHex(opcode)})");
                    }

                    deltaCycles = 1;
                }
                else
                {
                    deltaCycles = result;
                }
            }
        }
        else
        {
            // IT-block condition failed: skip.
            deltaCycles = 1;
        }

        if (inItBlock)
        {
            ExecuteThumb16.AdvanceItState(this);
        }

        // Deliver pending synchronous fault.
        if (PendingFault != NO_PENDING_FAULT)
        {
            var pending = PendingFault;
            PendingFault = NO_PENDING_FAULT;
            DeliverFault((Fault)pending);
            // kept from rp2350js: the faulting instruction's own cycles are returned but not added to cycles
            Cycles += 12;
            return 12 + deltaCycles;
        }

        Cycles += deltaCycles;
        return deltaCycles;
    }

    /// <summary>JavaScript's value.toString(16) of an integer: lowercase digits, a minus sign before a negative one's.</summary>
    private static string JsHex(long value) => value < 0
        ? "-" + (-value).ToString("x", CultureInfo.InvariantCulture)
        : value.ToString("x", CultureInfo.InvariantCulture);
}

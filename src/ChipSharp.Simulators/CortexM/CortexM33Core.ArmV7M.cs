// ChipSharp's own (not a port): the ARMv7-M profiles of the shared Cortex-M core (CortexMProfile.CortexM3 and
// CortexM4F, docs/contributing/chipsim-arm.md). The architecture is the ARMv7-M Architecture Reference Manual (Arm DDI
// 0403E), whose section numbers the comments give; where Renode 1.17.1's CPU behaves otherwise, its behaviour is kept,
// marked "Kept from Renode" and listed in tools/chipsim-diff/armv7m-core/README.md, which also says how each was seen
// (Renode's behaviour is taken from running Renode, never from its CPU's source). The exceptions are Renode's NVIC's
// (src/ChipSharp.Simulators/Renode/Cores/Arm-M/NVIC.cs, ported): the core implements ICortexM, the members of Renode's
// CortexM the NVIC asks for, and drives the NVIC through INVIC as Renode's CortexM.cs does (FindPendingIRQ,
// AcknowledgeIRQ, CompleteIRQ, OnBASEPRIWrite, SetPendingSynchronousFault).
using ChipSharp.Simulators.Renode.Peripherals;
using ChipSharp.Simulators.Renode.Peripherals.CPU;
using ChipSharp.Simulators.Renode.Peripherals.IRQControllers;

namespace ChipSharp.Simulators.CortexM;

public sealed partial class CortexM33Core : ICortexM
{
    // UFSR's bits in the CFSR (DDI 0403E, B3.2.15)
    internal const uint CfsrUndefinstr = 1u << 16;
    internal const uint CfsrInvstate = 1u << 17;
    internal const uint CfsrInvpc = 1u << 18;
    internal const uint CfsrNocp = 1u << 19;
    internal const uint CfsrDivbyzero = 1u << 25;

    private const uint CcrDiv0Trp = 1u << 4;

    // FPCCR's bits (DDI 0403E, B3.2.38)
    private const uint FpccrUser = 1u << 1;
    private const uint FpccrThread = 1u << 3;
    private const uint FpccrReadyBits = 0xf0; // HFRDY, MMRDY, BFRDY, SFRDY (ARMv8-M's): bits 4 to 7
    private const uint FpccrUfrdy = 1u << 10; // ARMv8-M's UFRDY, which Renode's NVIC gives
    private const uint FpccrAspen = 1u << 31;

    private readonly bool armV7;
    private readonly INVIC? v7Nvic;
    private readonly CortexMCoreState? v7State;
    private readonly List<Action<bool>> wfiHooks = [];
    private readonly uint[] savedRegisters = new uint[16];
    private readonly uint[] mpuBase = new uint[8];
    private readonly uint[] mpuAttributes = new uint[8];
    private uint savedXpsr;
    private bool waitingForEvent; // asleep in WFE (else WFI)
    private bool parked; // stopped after a branch to itself, until an exception is taken (Renode's)
    private bool pendingDebugMonitor; // BKPT: the DebugMonitor exception, taken as a fault
    private bool blxImmediate; // the instruction was a BLX (immediate), which leaves Thumb for the next one to fault
    private bool lockedUp;
    private bool itStateWritten; // the instruction took or returned from an exception, which set the IT state
    private bool faultKeepsRegisters; // the instruction's fault comes after its work, which stays (Renode's)
    private bool exclusiveOpen; // the local exclusive monitor (DDI 0403E, A3.4)
    private uint exclusiveAddress;
    private uint exclusiveValue;
    private uint mpuRegion;
    private uint mpuControl;

    /// <summary>
    /// The instructions the core has executed, counted as Renode's CPU counts them (its ExecutedInstructions): not the
    /// steps it spent asleep in WFI or WFE, in Lockup, or stopped after a branch to itself (ARMv7-M profiles).
    /// </summary>
    public ulong ExecutedInstructions { get; private set; }

    /// <summary>The vector table's address after a reset (Renode's InitVectorTableOffset; ARMv7-M profiles).</summary>
    public uint InitVectorTableOffset { get; set; }

    /// <summary>Whether the core is in Lockup (DDI 0403E, B1.5.15; ARMv7-M profiles).</summary>
    public bool LockedUp => lockedUp;

    internal bool IsArmV7 => armV7;

    private INVIC Nvic => v7Nvic!;

    private CortexMCoreState State => v7State!;

    // Kept from Renode: the exception model stacks and restores the FP state on a core with no FPU too (the M3),
    // when CONTROL.FPCA is set, which MSR can set there (its S registers stay 0)
    private static bool HasFpu => true;

    // ---- the step ----

    // One step of an ARMv7-M profile, which is one step of Renode's CPU (cpu.Step 1) and 10 ns of its time whatever the
    // step does: the exception the NVIC holds ready is taken at the instruction boundary, then one instruction runs,
    // then whatever exception that instruction made ready (an SVCall, a fault, an interrupt it unmasked or pended, a
    // tail-chained one) is taken. Asleep (WFI, WFE), stopped after a branch to itself, or in Lockup, a step runs nothing.
    private int ExecuteInstructionArmV7()
    {
        Cycles++;
        if (lockedUp)
        {
            return 1;
        }

        if (Waiting)
        {
            // WFI wakes for an exception that would preempt, PRIMASK aside (the NVIC's MaskedInterruptPresent); WFE for
            // the event register or an exception the NVIC holds ready (kept from Renode: not one PRIMASK masks, which
            // the architecture's WFE wakes for too; DDI 0403E, B1.5.18, B1.5.19)
            var wake = waitingForEvent ? EventRegistered || Nvic.IRQ.IsSet : Nvic.MaskedInterruptPresent;
            if (!wake)
            {
                return 1;
            }

            if (waitingForEvent && EventRegistered)
            {
                EventRegistered = false;
            }

            Waiting = false;
            waitingForEvent = false;
            NotifyWfi(false);
        }

        if (parked)
        {
            // kept from Renode: after a branch to itself the CPU sleeps as in WFI, counting no instruction, until an
            // exception would preempt (PRIMASK aside); it then runs the branch again
            if (!Nvic.MaskedInterruptPresent)
            {
                return 1;
            }

            parked = false;
        }

        TakeReadyExceptionArmV7();
        if (!lockedUp)
        {
            ExecuteOneArmV7();
            TakeReadyExceptionArmV7();
        }

        return 1;
    }

    // Takes the exception the NVIC says can be taken now (its IRQ line set): acknowledged, stacked, entered.
    private void TakeReadyExceptionArmV7()
    {
        if (!Nvic.IRQ.IsSet)
        {
            return;
        }

        if (Nvic.AcknowledgeIRQ() is int number)
        {
            parked = false;
            PushStackArmV7(number);
            ExceptionTakenArmV7(number);
        }
    }

    // After an exception is taken, Renode's CPU asks the NVIC again (FindPendingIRQ), which updates its IRQ line and the
    // wake-up state (MaskedInterruptPresent) for the handler's priority.
    private void AfterExceptionTakenArmV7() => Nvic.FindPendingInterrupt();

    // One instruction: fetch, the IT block's condition, execute; a fault leaves the registers as they were before it
    // (ARMv7-M's faults are precise) and is pended on the NVIC.
    private void ExecuteOneArmV7()
    {
        var regs = Regs;
        var opcodePC = regs.Pc & ~1u;
        CurrentInstrAddr = opcodePC;
        ExecutedInstructions++;
        itStateWritten = false;
        if ((regs.Xpsr & M33Registers.XPSR_T) == 0)
        {
            // EPSR.T clear: the instruction is not executed, a UsageFault (INVSTATE) is (DDI 0403E, B1.4.2)
            RaiseFaultArmV7(EXC_USAGEFAULT, CfsrInvstate);
            return;
        }

        var opcode = Chip.ReadUint16(opcodePC);
        var wide = ExecuteThumb32.IsThumb32(opcode);
        var opcode2 = wide ? Chip.ReadUint16(opcodePC + 2) : 0;
        var itState = regs.ItState;
        // kept from Renode: an IT, CBZ or CBNZ in an IT block runs whatever the block's condition (UNPREDICTABLE)
        var unconditional = !wide && ((opcode & 0xff00) == 0xbf00 || (opcode & 0xf500) == 0xb100);
        // in an IT block when IT[3:0] is not 0 (A7.3.3: MSR can leave IT[7:4] set without it)
        var pass = (itState & 0xf) == 0 || unconditional || Conditions.ConditionPassed(regs, (itState >> 4) & 0xf);
        Array.Copy(regs.R, savedRegisters, 16);
        savedXpsr = regs.Xpsr;
        regs.Pc = opcodePC + (wide ? 4u : 2u);
        PendingFault = NO_PENDING_FAULT;
        blxImmediate = false;
        if (pass)
        {
            var result = wide
                ? ArmV7MInstructions.ExecuteThumb32(this, opcodePC, opcode, opcode2)
                : ArmV7MInstructions.ExecuteThumb16(this, opcodePC, opcode);
            if (result < 0 && PendingFault == NO_PENDING_FAULT)
            {
                // an UNDEFINED encoding (DDI 0403E, A5.1): a UsageFault, UNDEFINSTR
                State.Cfsr |= CfsrUndefinstr;
                PendingFault = (int)Fault.UsageFault;
            }
        }

        // kept from Renode: a fault the instruction raises (UNDEFINED, NOCP, BKPT's DebugMonitor, ...) stacks the IT
        // state of the next instruction, as if the faulting one had run; the architecture stacks its own
        var nextItState = (itState & 0x7) == 0 ? 0 : (itState & 0xe0) | ((itState << 1) & 0x1f);
        if (pendingDebugMonitor)
        {
            pendingDebugMonitor = false;
            Array.Copy(savedRegisters, regs.R, 16);
            regs.Xpsr = savedXpsr;
            regs.ItState = nextItState;
            PendFaultArmV7(EXC_DEBUGMON);
            return;
        }

        if (PendingFault != NO_PENDING_FAULT)
        {
            var fault = (Fault)PendingFault;
            PendingFault = NO_PENDING_FAULT;
            if (faultKeepsRegisters)
            {
                faultKeepsRegisters = false;
                regs.Pc = savedRegisters[15];
            }
            else
            {
                Array.Copy(savedRegisters, regs.R, 16);
            }

            regs.Xpsr = savedXpsr;
            regs.ItState = nextItState;

            PendFaultArmV7(fault switch
            {
                Fault.MemManage => EXC_MEMMANAGE,
                Fault.BusFault => EXC_BUSFAULT,
                Fault.Nmi => EXC_NMI,
                _ => EXC_USAGEFAULT,
            });
            return;
        }

        var isIt = !wide && (opcode & 0xff00) == 0xbf00 && (opcode & 0xf) != 0;
        if (itState != 0 && !itStateWritten && !(pass && isIt))
        {
            // ITAdvance (A7.3.3), from the IT state the instruction began with: kept from Renode, it also overrides
            // what an MSR wrote to the IT bits, an IT instruction in an IT block sets its own, and a branch taken in an
            // IT block (UNPREDICTABLE but as its last instruction) ends the block
            var branched = pass && regs.Pc != opcodePC + (wide ? 4u : 2u);
            var advanced = branched || (itState & 0x7) == 0 ? 0 : (itState & 0xe0) | ((itState << 1) & 0x1f);
            regs.ItState = advanced;
        }

        if ((regs.Xpsr & M33Registers.XPSR_T) == 0 && !blxImmediate && !itStateWritten)
        {
            // kept from Renode: a branch that clears the Thumb bit (BX, BLX, a load to the PC; not an exception return)
            // is itself the UsageFault (INVSTATE), its own address the return address; the architecture runs the branch
            // and faults on the instruction at its target (B1.4.2). What else an LDM or POP wrote stays (the other
            // registers, the base's writeback); an LDR's writeback is undone.
            if (wide && (opcode & 0xff70) == 0xf850)
            {
                Array.Copy(savedRegisters, regs.R, 16);
            }

            regs.Xpsr = savedXpsr;
            regs.Pc = opcodePC;
            RaiseFaultArmV7(EXC_USAGEFAULT, CfsrInvstate);
            return;
        }

        // SP's bits 1 and 0 are always 0: a write to them is ignored (DDI 0403E, B1.4.1)
        regs.R[13] &= ~3u;
        if (PendingSVCall)
        {
            // SVC is a synchronous exception: taken at once, or escalated to HardFault when it cannot be (DDI 0403E,
            // B1.5.6)
            PendingSVCall = false;
            PendFaultArmV7(EXC_SVCALL);
        }

        if (InterruptsUpdated)
        {
            // PRIMASK or FAULTMASK changed: the NVIC's IRQ follows (tlib asks it at each check)
            InterruptsUpdated = false;
            Nvic.FindPendingInterrupt();
        }
    }

    /// <summary>
    /// BKPT: kept from Renode, the DebugMonitor exception is pended (synchronous, its return address the BKPT), whatever
    /// DEMCR.MON_EN holds; the silicon without a debugger takes a HardFault, DEBUGEVT (DDI 0403E, C1.6.1).
    /// </summary>
    internal int BreakpointArmV7()
    {
        pendingDebugMonitor = true;
        return 1;
    }

    /// <summary>
    /// BLX (immediate), which ARMv7-M does not have (A5.3.4): kept from Renode, it branches to the word-aligned target in
    /// Arm state, LR the next instruction's address with bit 0 set, and the instruction there is a UsageFault (INVSTATE).
    /// </summary>
    internal void BlxImmediateArmV7(uint target)
    {
        Regs.Lr = Regs.Pc | 1;
        Regs.Pc = target & ~3u;
        Regs.Xpsr &= ~M33Registers.XPSR_T;
        blxImmediate = true;
    }

    /// <summary>BLXWritePC (DDI 0403E, A2.3.1): the PC takes the address, its bit 0 the Thumb bit; no exception return.</summary>
    internal void BlxWritePCArmV7(uint address)
    {
        Regs.Pc = address & ~1u;
        Regs.Xpsr = (Regs.Xpsr & ~M33Registers.XPSR_T) | ((address & 1) << 24);
    }

    /// <summary>MSR BASEPRI (DDI 0403E, B5.2.3): the core's copy, and the NVIC's, which masks it to its priority bits.</summary>
    internal void WriteBasepriArmV7(uint value)
    {
        Regs.Basepri = (int)value;
        Nvic.BASEPRI_NS = (byte)value;
    }

    // Raises a fault on the instruction at CurrentInstrAddr, which did nothing: its UFSR bit, then the NVIC.
    private void RaiseFaultArmV7(int exception, uint cfsrBits)
    {
        State.Cfsr |= cfsrBits;
        PendFaultArmV7(exception);
    }

    // Pends a synchronous exception on the NVIC, which escalates it to HardFault when it cannot be taken; Lockup when
    // even that cannot be (DDI 0403E, B1.5.15).
    private void PendFaultArmV7(int exception)
    {
        if (Nvic.SetPendingSynchronousFault(exception) == NVIC.SynchronousFaultResult.Lockup)
        {
            EnterLockupArmV7();
        }
    }

    // Lockup (DDI 0403E, B1.5.15): the PC reads 0xEFFFFFFE and nothing runs until a reset (or an NMI, not modelled).
    private void EnterLockupArmV7()
    {
        lockedUp = true;
        Regs.Pc = 0xeffffffe;
        Nvic.SetLockupState(true);
    }

    // Raises a fault from an instruction's own checks (the executors call it): its UFSR bits, and the fault the step
    // pends once the instruction's registers are put back. Returns true, so that the caller can return at once.
    internal bool FaultArmV7(uint cfsrBits)
    {
        State.Cfsr |= cfsrBits;
        PendingFault = (int)Fault.UsageFault;
        return true;
    }

    /// <summary>NOCP from CPACR (B3.2.20).</summary>
    internal void NoCoprocessorArmV7() => FaultArmV7(CfsrNocp);

    /// <summary>UNDEFINED after the instruction's work (kept from Renode): the registers it wrote stay, but the PC.</summary>
    internal void UndefinedKeepingRegistersArmV7()
    {
        FaultArmV7(CfsrUndefinstr);
        faultKeepsRegisters = true;
    }

    // Kept from Renode: no access is an alignment fault. An LDM, STM, PUSH, POP, LDRD, STRD, exclusive or FP load or
    // store at an unaligned address, which the architecture makes a UsageFault (UNALIGNED), and an unaligned LDR, STR,
    // LDRH, STRH or LDRSH with CCR.UNALIGN_TRP set (DDI 0403E, A3.2.1), are done as unaligned accesses, so the chip's bus
    // takes word and halfword accesses at any address.

    /// <summary>CCR.DIV_0_TRP set: SDIV and UDIV by 0 are a UsageFault, DIVBYZERO (DDI 0403E, B3.2.8).</summary>
    internal bool DivideByZeroFault() => armV7 && (State.Ccr & CcrDiv0Trp) != 0 && FaultArmV7(CfsrDivbyzero);

    // ---- the exception model ----

    // PushStack (DDI 0403E, B1.5.6): the frame on the stack in use, 8-aligned (its xPSR's bit 9 saying whether that took
    // 4 more bytes); an FP frame's S0 to S15 and FPSCR, or the lazy state's FPCAR and FPCCR (B1.5.7).
    private void PushStackArmV7(int exception)
    {
        var regs = Regs;
        regs.SyncSpToBanked();
        var fpFrame = HasFpu && (regs.Control & CONTROL_FPCA) != 0;
        var frameSize = fpFrame ? 0x68u : 0x20u;
        var usePsp = regs.ActiveSpIsPsp();
        var sp = unchecked((uint)(usePsp ? regs.Psp : regs.Msp));
        // kept from Renode: the frame is 8-aligned whatever CCR.STKALIGN holds (the architecture aligns an integer
        // frame only with STKALIGN set, B1.5.7)
        var frameAlign = (sp >> 2) & 1;
        var frame = (sp - frameSize) & ~4u;
        if (usePsp)
        {
            regs.Psp = frame;
        }
        else
        {
            regs.Msp = frame;
        }

        Chip.WriteUint32(frame, regs.R[0]);
        Chip.WriteUint32(frame + 4, regs.R[1]);
        Chip.WriteUint32(frame + 8, regs.R[2]);
        Chip.WriteUint32(frame + 12, regs.R[3]);
        Chip.WriteUint32(frame + 16, regs.R[12]);
        Chip.WriteUint32(frame + 20, regs.Lr);
        Chip.WriteUint32(frame + 24, regs.Pc & ~1u);
        Chip.WriteUint32(frame + 28, (regs.Xpsr & ~(1u << 9)) | (frameAlign << 9));
        if (fpFrame)
        {
            if ((State.Fpccr & FPCCR_LSPEN) == 0)
            {
                for (var i = 0; i < 16; i++)
                {
                    Chip.WriteUint32(frame + 0x20 + (uint)(i * 4), BitConverter.SingleToUInt32Bits(regs.S[i]));
                }

                Chip.WriteUint32(frame + 0x60, regs.Fpscr);
                // kept from Renode: the reserved word after the FPSCR is written, with this marker
                Chip.WriteUint32(frame + 0x64, 0xbadcafee);
            }
            else
            {
                // UpdateFPCCR (B1.5.7): the space is kept for a later PreserveFPState. Kept from Renode: neither THREAD
                // (taken from Thread mode) nor USER (from unprivileged code) is set
                State.Fpcar = frame + 0x20;
                var fpccr = State.Fpccr & ~(FPCCR_LSPACT | FpccrUser | FpccrThread | FpccrReadyBits | FpccrUfrdy);
                fpccr |= FPCCR_LSPACT;

                // the ready bits as Renode's NVIC gives them (kept from Renode: UFRDY, bit 10, too)
                State.Fpccr = fpccr | Nvic.GetFpccrReadyBits(exception, false);
            }
        }

        // EXC_RETURN (B1.5.8): Handler, Thread on the main stack or on the process stack; bit 4 clear for an FP frame
        var excReturn = fpFrame ? 0xffffffe1u : 0xfffffff1u;
        if (CurrentMode == ExecutionModeM33.Thread)
        {
            excReturn |= usePsp ? 0xcu : 0x8u;
        }

        regs.Lr = excReturn;
    }

    // ExceptionTaken (DDI 0403E, B1.5.6): to the handler, its vector's bit 0 the Thumb bit; IPSR, IT cleared;
    // CONTROL.FPCA cleared; Handler mode; the event register set.
    private void ExceptionTakenArmV7(int exception)
    {
        var regs = Regs;
        var vector = Chip.ReadUint32(State.Vtor + (uint)exception * 4);
        regs.Pc = vector & ~1u;
        regs.Xpsr = (regs.Xpsr & ~(0x1ffu | M33Registers.XPSR_T)) | (uint)exception | ((vector & 1) << 24);
        regs.ItState = 0;
        // kept from Renode: CONTROL.SPSEL keeps its Thread mode value (the architecture clears it); Handler mode uses
        // the main stack whatever it holds
        regs.Control &= ~CONTROL_FPCA;
        CurrentMode = ExecutionModeM33.Handler;
        regs.SyncSpFromBanked();
        EventRegistered = true;
        itStateWritten = true;
        AfterExceptionTakenArmV7();
    }

    // BXWritePC and LoadWritePC (DDI 0403E, A2.3.1): in Handler mode an address from 0xF0000000 up is an exception
    // return (B1.5.8); else the PC takes the address, bit 0 the Thumb bit (clear: the next instruction is a UsageFault).
    private void BxWritePCArmV7(uint address)
    {
        if (address >> 28 == 0xf && CurrentMode == ExecutionModeM33.Handler)
        {
            ExceptionReturnArmV7(address);
            return;
        }

        if (address >> 8 == 0xffffff)
        {
            // kept from Renode: in Thread mode the PC keeps an address from FFFFFF00 (hexadecimal) up whole, bit 0
            // included (which still sets the T bit)
            Regs.Pc = address;
            Regs.Xpsr = (Regs.Xpsr & ~M33Registers.XPSR_T) | ((address & 1) << 24);
            return;
        }

        Regs.Pc = address & ~1u;
        Regs.Xpsr = (Regs.Xpsr & ~M33Registers.XPSR_T) | ((address & 1) << 24);
    }

    // ExceptionReturn (DDI 0403E, B1.5.8). The NVIC deactivates the returning exception (CompleteIRQ); FAULTMASK is
    // cleared unless it was the NMI. Kept from Renode: when the NVIC then has an exception ready, it is taken at once
    // with the frame still on the stack (a tail-chain: R0 to R3, R12 and LR keep the handler's values), not after the
    // frame is popped.
    private void ExceptionReturnArmV7(uint excReturn)
    {
        var regs = Regs;
        regs.SyncSpToBanked();
        var returning = regs.Ipsr;
        if (returning != EXC_NMI)
        {
            regs.Faultmask = 0;
        }

        var wasActive = Nvic.CompleteIRQ(returning);
        var mode = excReturn & 0xf;
        if (!wasActive)
        {
            // an inactive exception: a UsageFault (INVPC), taken with the frame where it is and LR the EXC_RETURN
            TailChainedFaultArmV7(excReturn, CfsrInvpc);
            return;
        }

        // CONTROL.SPSEL as EXC_RETURN's bit 2 says, a return to Handler mode clearing it (kept from Renode: only here,
        // the entry kept it; and before the EXC_RETURN is checked)
        regs.Control = (excReturn & 0x4) != 0 ? regs.Control | 0x2 : regs.Control & ~0x2;
        if (Nvic.IRQ.IsSet)
        {
            regs.Lr = excReturn;
            TakeTailChainedArmV7();
            return;
        }

        // kept from Renode: bits 3:0 of 0x5, Handler mode with bit 2 set (reserved, B1.5.8), return to Handler mode on
        // the main stack, CONTROL.SPSEL set as above
        if (mode != 0x1 && mode != 0x5 && mode != 0x9 && mode != 0xd)
        {
            // an EXC_RETURN with no return to it: INVPC, the same way (kept from Renode: after a tail-chain, which
            // does not check it)
            TailChainedFaultArmV7(excReturn, CfsrInvpc);
            return;
        }

        var toHandler = (excReturn & 0x8) == 0;
        var frame = unchecked((uint)(mode == 0xd ? regs.Psp : regs.Msp));
        var framedIpsr = Chip.ReadUint32(frame + 28) & 0x1ff;
        if (toHandler ? framedIpsr == 0 : framedIpsr != 0)
        {
            // the frame's IPSR does not fit the mode returned to: a UsageFault (INVPC). Kept from Renode: taken as a
            // tail-chain, nothing popped (the registers as they were, LR the EXC_RETURN), where the architecture pops
            // the frame and pushes it again (B1.5.8)
            TailChainedFaultArmV7(excReturn, CfsrInvpc);
            return;
        }

        if ((excReturn & 0x10) == 0 && (State.Fpccr & FPCCR_LSPACT) == 0 && !FpuAccessAllowed())
        {
            // FP registers to restore from the frame (no lazy state pending) with the FPU's access denied by CPACR: a
            // UsageFault (NOCP), the same way (kept from Renode: taken as a tail-chain)
            TailChainedFaultArmV7(excReturn, CfsrNocp);
            return;
        }

        PopStackArmV7(excReturn);
        exclusiveOpen = false;
        EventRegistered = true;

        if (CurrentMode == ExecutionModeM33.Thread && SleepOnExceptionExit)
        {
            // SLEEPONEXIT: back in Thread mode, the core sleeps as in WFI (B1.5.19)
            Waiting = true;
            waitingForEvent = false;
            NotifyWfi(true);
        }

        Nvic.FindPendingInterrupt();
    }

    // A UsageFault an exception return raises (its UFSR bit), taken as a tail-chain: the frame where it is, the
    // registers as they were, LR the EXC_RETURN.
    private void TailChainedFaultArmV7(uint excReturn, uint cfsrBits)
    {
        State.Cfsr |= cfsrBits;
        Regs.Lr = excReturn;
        PendFaultArmV7(EXC_USAGEFAULT);
        TakeTailChainedArmV7();
    }

    // The exception the NVIC holds ready, taken without pushing a frame: the one on the stack is the returning
    // exception's, LR is already its EXC_RETURN.
    private void TakeTailChainedArmV7()
    {
        if (Nvic.IRQ.IsSet && Nvic.AcknowledgeIRQ() is int number)
        {
            ExceptionTakenArmV7(number);
        }
    }

    // PopStack (DDI 0403E, B1.5.8): the frame from the stack EXC_RETURN names; an FP frame's state from it, or kept
    // where it is when its lazy preservation never happened (LSPACT); the stack pointer past it, 4 more when its xPSR's
    // bit 9 says so; APSR, GE (DSP), IPSR and EPSR from its xPSR.
    private void PopStackArmV7(uint excReturn)
    {
        var regs = Regs;
        var toPsp = (excReturn & 0xf) == 0xd;
        var toThread = (excReturn & 0x8) != 0;
        CurrentMode = toThread ? ExecutionModeM33.Thread : ExecutionModeM33.Handler;
        var fpFrame = HasFpu && (excReturn & 0x10) == 0;
        var frameSize = fpFrame ? 0x68u : 0x20u;
        var frame = unchecked((uint)(toPsp ? regs.Psp : regs.Msp));
        regs.R[0] = Chip.ReadUint32(frame);
        regs.R[1] = Chip.ReadUint32(frame + 4);
        regs.R[2] = Chip.ReadUint32(frame + 8);
        regs.R[3] = Chip.ReadUint32(frame + 12);
        regs.R[12] = Chip.ReadUint32(frame + 16);
        regs.Lr = Chip.ReadUint32(frame + 20);
        var pc = Chip.ReadUint32(frame + 24);
        var psr = Chip.ReadUint32(frame + 28);
        if (HasFpu)
        {
            if (fpFrame)
            {
                if ((State.Fpccr & FPCCR_LSPACT) != 0)
                {
                    State.Fpccr &= ~FPCCR_LSPACT;
                }
                else
                {
                    for (var i = 0; i < 16; i++)
                    {
                        regs.S[i] = BitConverter.UInt32BitsToSingle(Chip.ReadUint32(frame + 0x20 + (uint)(i * 4)));
                    }

                    regs.Fpscr = Chip.ReadUint32(frame + 0x60);
                }
            }

            regs.Control = fpFrame ? regs.Control | CONTROL_FPCA : regs.Control & ~CONTROL_FPCA;
        }

        var newSp = (frame + frameSize) | ((psr >> 9) & 1u) << 2;
        if (toPsp)
        {
            regs.Psp = newSp;
        }
        else
        {
            regs.Msp = newSp;
        }

        // APSR, IPSR and EPSR from the frame; kept from Renode: not the GE bits (xPSR holds none, B1.5.8 restores them)
        const uint Popped = 0xf8000000 | 0x1ff | 0x0700fc00;
        regs.Xpsr = (psr & Popped) | (regs.Xpsr & ~Popped);
        regs.Pc = pc & ~1u;
        regs.SyncSpFromBanked();
        itStateWritten = true;
    }

    // ---- the floating-point context (DDI 0403E, B1.5.7) ----

    /// <summary>
    /// ExecuteFPCheck (DDI 0403E, A2.5.4) before a floating-point instruction: the lazily kept state is stored
    /// (PreserveFPState), and with FPCCR.ASPEN a new context starts (CONTROL.FPCA set, FPSCR's defaults from FPDSCR).
    /// </summary>
    internal void FpCheckArmV7()
    {
        var regs = Regs;
        if ((State.Fpccr & FPCCR_LSPACT) != 0)
        {
            var address = State.Fpcar;
            for (var i = 0; i < 16; i++)
            {
                Chip.WriteUint32(address + (uint)(i * 4), BitConverter.SingleToUInt32Bits(regs.S[i]));
            }

            Chip.WriteUint32(address + 0x40, regs.Fpscr);
            State.Fpccr &= ~FPCCR_LSPACT;
        }

        if ((State.Fpccr & FpccrAspen) != 0 && (regs.Control & CONTROL_FPCA) == 0)
        {
            // kept from Renode: the whole FPSCR from FPDSCR (its flags and NZCV cleared), where the architecture takes
            // AHP, DN, FZ and RMode alone
            regs.Fpscr = State.Fpdscr & 0x07c00000u;
            regs.Control |= CONTROL_FPCA;
        }
    }

    /// <summary>
    /// Whether CPACR lets the code that runs now use the FPU (DDI 0403E, B3.2.20): full access, or privileged access
    /// when privileged. Not: a UsageFault, NOCP. Kept from Renode: CP10's field decides for CP11's instructions too
    /// (CP11's field is not read).
    /// </summary>
    internal bool FpuAccessAllowed()
    {
        var cp10 = (State.Cpacr >> 20) & 3;
        return cp10 == 3 || (cp10 == 1 && IsPrivilegedArmV7());
    }

    internal bool IsPrivilegedArmV7() => CurrentMode == ExecutionModeM33.Handler || (Regs.Control & 1) == 0;

    // ---- the exclusive monitor (DDI 0403E, A3.4) ----

    /// <summary>LDREX: the local monitor opened for the address, with the value it read.</summary>
    internal void MarkExclusive(uint address, uint value)
    {
        exclusiveOpen = true;
        exclusiveAddress = address;
        exclusiveValue = value;
    }

    /// <summary>
    /// STREX's check: whether the store may go ahead (the monitor open for this address; kept from Renode: and the
    /// location still holding the value LDREX read), and the monitor closed either way.
    /// </summary>
    internal bool CheckExclusive(uint address, uint current)
    {
        var ok = exclusiveOpen && exclusiveAddress == address && exclusiveValue == current;
        exclusiveOpen = false;
        return ok;
    }

    /// <summary>CLREX: the monitor closed.</summary>
    internal void ClearExclusive() => exclusiveOpen = false;

    // ---- sleep ----

    /// <summary>WFI (DDI 0403E, B1.5.19): asleep until an exception would preempt, PRIMASK aside.</summary>
    internal void WaitForInterruptArmV7()
    {
        Waiting = true;
        waitingForEvent = false;
        NotifyWfi(true);
    }

    /// <summary>WFE (DDI 0403E, B1.5.18): the event register cleared if set, else asleep until an event.</summary>
    internal void WaitForEventArmV7()
    {
        if (EventRegistered)
        {
            EventRegistered = false;
            return;
        }

        Waiting = true;
        waitingForEvent = true;
        NotifyWfi(true);
    }

    /// <summary>A branch to itself: kept from Renode, the CPU sleeps as in WFI, counting no instructions.</summary>
    internal void ParkArmV7() => parked = true;

    private void NotifyWfi(bool entered)
    {
        foreach (var hook in wfiHooks)
        {
            hook(entered);
        }
    }

    // ---- reset ----

    // Reset (DDI 0403E, B1.5.5): the registers cleared, MSP and the PC (its bit 0 the Thumb bit) from the vector table
    // at InitVectorTableOffset; FPCCR reads ASPEN and LSPEN set, their reset values (B3.2.38), as Renode's do. Kept from
    // Renode: xPSR's Z reads set after the reset (APSR is UNKNOWN on the silicon), CCR reads 0 (STKALIGN clear; a
    // Cortex-M3 r2p0 or M4 resets it set).
    private void ResetArmV7()
    {
        var regs = Regs;
        regs.Reset();
        Cycles = 0;
        ExecutedInstructions = 0;
        Waiting = false;
        waitingForEvent = false;
        parked = false;
        lockedUp = false;
        pendingDebugMonitor = false;
        EventRegistered = false;
        InterruptsUpdated = false;
        PendingSVCall = false;
        PendingFault = NO_PENDING_FAULT;
        CurrentMode = ExecutionModeM33.Thread;
        Secure = false;
        exclusiveOpen = false;
        var st = State;
        st.Vtor = InitVectorTableOffset;
        st.Ccr = 0;
        st.Cfsr = 0;
        st.Cpacr = 0;
        st.Fpccr = FpccrAspen | FPCCR_LSPEN;
        st.Fpcar = 0;
        st.Fpdscr = 0;
        mpuControl = 0;
        mpuRegion = 0;
        Array.Clear(mpuBase);
        Array.Clear(mpuAttributes);
        var sp = Chip.ReadUint32(st.Vtor);
        var reset = Chip.ReadUint32(st.Vtor + 4);
        regs.Msp = sp;
        regs.Sp = sp;
        regs.Pc = reset & ~1u;
        regs.Xpsr = M33Registers.XPSR_Z | ((reset & 1) << 24);
    }

    // ---- ICortexM: what the NVIC asks of the core (Renode's CortexM's members) ----

    string ICPU.Model => Profile.Model;

    void ICPU.SyncTime() => Chip.SyncTime();

    void IPeripheral.Reset() => Reset();

    uint ICortexM.ModelID => Profile.CpuId;

    uint ICortexM.ArchitectureVersion => 7;

    bool ICortexM.IsV8 => false;

    bool ICortexM.TrustZoneEnabled => false;

    bool ICortexM.SecureState => false;

    uint ICortexM.XProgramStatusRegister => Regs.Xpsr;

    uint ICortexM.Control => unchecked((uint)Regs.Control);

    uint ICortexM.GetPrimask(bool secure) => unchecked((uint)Regs.Primask);

    uint ICortexM.GetFaultmask(bool secure) => unchecked((uint)Regs.Faultmask);

    uint ICortexM.VectorTableOffset
    {
        get => State.Vtor;
        set => State.Vtor = value;
    }

    uint ICortexM.VectorTableOffsetNonSecure
    {
        get => 0;
        set { }
    }

    uint ICortexM.ConfigurationAndControlRegister
    {
        get => State.Ccr;
        set => State.Ccr = value;
    }

    uint ICortexM.ConfigurationAndControlRegisterNonSecure
    {
        get => 0;
        set { }
    }

    uint ICortexM.FaultStatus
    {
        get => State.Cfsr;
        set => State.Cfsr = value;
    }

    uint ICortexM.FaultStatusNonSecure
    {
        get => 0;
        set { }
    }

    uint ICortexM.MemoryFaultAddress => 0;

    uint ICortexM.MemoryFaultAddressNonSecure => 0;

    uint ICortexM.BusFaultAddress => 0;

    uint ICortexM.SecureFaultStatus
    {
        get => 0;
        set { }
    }

    uint ICortexM.SecureFaultAddress => 0;

    uint ICortexM.CPACR
    {
        get => State.Cpacr;
        set => State.Cpacr = value;
    }

    uint ICortexM.CPACR_NS
    {
        get => 0;
        set { }
    }

    bool ICortexM.FpuEnabled { get; set; }

    uint ICortexM.NSACR
    {
        get => 0;
        set { }
    }

    uint ICortexM.FPCCR
    {
        get => State.Fpccr;
        set => State.Fpccr = value;
    }

    uint ICortexM.FPCCR_NS
    {
        get => 0;
        set { }
    }

    uint ICortexM.FPCAR
    {
        get => State.Fpcar;
        set => State.Fpcar = value;
    }

    uint ICortexM.FPCAR_NS
    {
        get => 0;
        set { }
    }

    uint ICortexM.FPDSCR
    {
        get => State.Fpdscr;
        set => State.Fpdscr = value;
    }

    uint ICortexM.FPDSCR_NS
    {
        get => 0;
        set { }
    }

    // PMSAv7 (DDI 0403E, B3.5): the registers kept, the regions not enforced. Kept from Renode: 8 regions (its
    // numberOfMPURegions default; MPU_TYPE reads 0x800).
    uint ICortexM.NumberOfMPURegions => 8;

    bool ICortexM.MPUEnabled
    {
        get => (mpuControl & 1) != 0;
        set => mpuControl = value ? mpuControl | 1 : mpuControl & ~1u;
    }

    bool ICortexM.MPUPrivdefena
    {
        get => (mpuControl & 4) != 0;
        set => mpuControl = value ? mpuControl | 4 : mpuControl & ~4u;
    }

    uint ICortexM.MPURegionNumber
    {
        get => mpuRegion;
        set => mpuRegion = value & 7;
    }

    uint ICortexM.MPURegionBaseAddress
    {
        get => mpuBase[mpuRegion] | mpuRegion;
        set
        {
            if ((value & 0x10) != 0)
            {
                mpuRegion = value & 7;
            }

            mpuBase[mpuRegion] = value & ~0x1fu;
        }
    }

    uint ICortexM.MPURegionAttributeAndSize
    {
        get => mpuAttributes[mpuRegion];
        set => mpuAttributes[mpuRegion] = value;
    }

    // PMSAv8 and the SAU: ARMv8-M's, which the NVIC never asks of an ARMv7-M core (IsV8 false, no TrustZone)
    uint ICortexM.PmsaV8Ctrl { get => 0; set { } }

    uint ICortexM.PmsaV8Ctrl_NS { get => 0; set { } }

    uint ICortexM.PmsaV8Rnr { get => 0; set { } }

    uint ICortexM.PmsaV8Rnr_NS { get => 0; set { } }

    uint ICortexM.PmsaV8Rbar { get => 0; set { } }

    uint ICortexM.PmsaV8Rbar_NS { get => 0; set { } }

    uint ICortexM.PmsaV8RbarAlias1 { get => 0; set { } }

    uint ICortexM.PmsaV8RbarAlias1_NS { get => 0; set { } }

    uint ICortexM.PmsaV8RbarAlias2 { get => 0; set { } }

    uint ICortexM.PmsaV8RbarAlias2_NS { get => 0; set { } }

    uint ICortexM.PmsaV8RbarAlias3 { get => 0; set { } }

    uint ICortexM.PmsaV8RbarAlias3_NS { get => 0; set { } }

    uint ICortexM.PmsaV8Rlar { get => 0; set { } }

    uint ICortexM.PmsaV8Rlar_NS { get => 0; set { } }

    uint ICortexM.PmsaV8RlarAlias1 { get => 0; set { } }

    uint ICortexM.PmsaV8RlarAlias1_NS { get => 0; set { } }

    uint ICortexM.PmsaV8RlarAlias2 { get => 0; set { } }

    uint ICortexM.PmsaV8RlarAlias2_NS { get => 0; set { } }

    uint ICortexM.PmsaV8RlarAlias3 { get => 0; set { } }

    uint ICortexM.PmsaV8RlarAlias3_NS { get => 0; set { } }

    uint ICortexM.PmsaV8Mair0 { get => 0; set { } }

    uint ICortexM.PmsaV8Mair0_NS { get => 0; set { } }

    uint ICortexM.PmsaV8Mair1 { get => 0; set { } }

    uint ICortexM.PmsaV8Mair1_NS { get => 0; set { } }

    uint ICortexM.NumberOfSAURegions => 0;

    uint ICortexM.SAUControl { get => 0; set { } }

    uint ICortexM.SAURegionNumber { get => 0; set { } }

    uint ICortexM.SAURegionBaseAddress { get => 0; set { } }

    uint ICortexM.SAURegionLimitAddress { get => 0; set { } }

    /// <summary>SCR.SLEEPONEXIT, as the NVIC writes it (ARMv7-M profiles).</summary>
    public bool SleepOnExceptionExit { get; set; }

    /// <summary>SCR.SEVONPEND, as the NVIC writes it: the NVIC itself signals the event (ARMv7-M profiles).</summary>
    public bool SevOnPending { get; set; }

    void ICortexM.SignalEvent() => EventRegistered = true;

    void ICortexM.AddHookAtWfiStateChange(Action<bool> hook) => wfiHooks.Add(hook);
}

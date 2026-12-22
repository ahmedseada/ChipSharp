using ChipSharp.Simulators.Renode.Core;

namespace ChipSharp.Simulators.Renode.Peripherals.IRQControllers;

/// <summary>
/// ChipSharp's own (not a port): what a Cortex-M core asks of its NVIC, as Renode's tlib asks it through CortexM's exports
/// (CortexM.cs at renode-infrastructure 137582ff: FindPendingIRQ, PendingMaskedIRQ, AcknowledgeIRQ, CompleteIRQ,
/// OnBASEPRIWrite). The NVIC (NVIC.cs) implements it with Renode's member names.
/// <list type="bullet">
/// <item>The core watches <see cref="IRQ"/> (Renode connects it to the CPU's input 0): it is set while an exception can
/// be taken now, its priority above the execution priority (the active exceptions, BASEPRI, PRIMASK, FAULTMASK).</item>
/// <item>At an instruction boundary with <see cref="IRQ"/> set, the core takes the exception: <see cref="AcknowledgeIRQ"/>
/// ("entered") returns its number, now active and no longer pending, and clears <see cref="IRQ"/>; the core stacks its
/// frame and jumps to the vector of that number.</item>
/// <item>On the exception return the core calls <see cref="CompleteIRQ"/> ("returned") with the number it returns from
/// (IPSR's); the NVIC deactivates it, makes it pending again if its line is still high, and sets <see cref="IRQ"/> for
/// whatever can be taken next. False: the number was not the last one entered (the NVIC then deactivates the active
/// fixed-priority exception, as Renode's does for corrupted return state).</item>
/// <item><see cref="FindPendingInterrupt"/> is the exception that would be taken (null for none) and updates
/// <see cref="IRQ"/>; <see cref="MaskedInterruptPresent"/> says whether a pending exception would wake the core from WFI
/// (PRIMASK aside, as WFI ignores it).</item>
/// <item>The core writes BASEPRI through <see cref="BASEPRI_NS"/> (and <see cref="BASEPRI_S"/> with TrustZone); the NVIC
/// reads PRIMASK and FAULTMASK from the core (<see cref="CPU.ICortexM"/>), and the core attaches itself once with
/// <see cref="AttachCPU"/>. When PRIMASK, FAULTMASK or the core's state changes, the core calls
/// <see cref="FindPendingInterrupt"/> again for <see cref="IRQ"/> to follow (tlib asks it at each check).</item>
/// </list>
/// The core also pends what it raises (<see cref="SetPendingIRQ"/>, <see cref="SetPendingSynchronousFault"/>), reads
/// FPCCR's ready bits for lazy FP stacking (<see cref="GetFpccrReadyBits"/>) and enters or leaves Lockup
/// (<see cref="SetLockupState"/>): Renode's NVIC methods with Renode's names, so the ported NVIC implements them as they
/// are. Its other public methods are Renode's too, for the same core: SetPendingStackingFault, SetPendingVectorFault,
/// SetPendingLazyFpFault, EnterResetLockup and GetTargetInterruptSecurityState.
/// </summary>
public interface INVIC
{
    /// <summary>Set while an exception can be taken now.</summary>
    GPIO IRQ { get; }

    /// <summary>Whether a pending exception would wake the core from WFI.</summary>
    bool MaskedInterruptPresent { get; }

    /// <summary>The exception that would be taken now, or null; updates <see cref="IRQ"/>.</summary>
    int? FindPendingInterrupt();

    /// <summary>"Entered": the core takes the exception that can be taken; returns its number (null for none).</summary>
    int? AcknowledgeIRQ();

    /// <summary>"Returned": the core returns from exception <paramref name="number"/>.</summary>
    bool CompleteIRQ(int number);

    /// <summary>BASEPRI (the Non-secure bank's, the only one without TrustZone), as the core writes it.</summary>
    byte BASEPRI_NS { get; set; }

    /// <summary>BASEPRI of the Secure bank (TrustZone only).</summary>
    byte BASEPRI_S { get; set; }

    /// <summary>Attaches the core, once: the NVIC reads its masks and passes its registers through.</summary>
    void AttachCPU(CPU.ICortexM cpu);

    /// <summary>Pends an exception the core raises that is not synchronous (Renode's tlib: SetPendingIRQ).</summary>
    void SetPendingIRQ(int number);

    /// <summary>
    /// Pends a synchronous exception the core raises (SVCall, UsageFault, BusFault, MemManage), escalated to HardFault
    /// when it cannot be taken, and to Lockup when even that cannot be.
    /// </summary>
    NVIC.SynchronousFaultResult SetPendingSynchronousFault(int number);

    /// <summary>
    /// FPCCR's HFRDY, MMRDY, BFRDY, MONRDY and UFRDY for lazy FP stacking, while entering
    /// <paramref name="originalException"/>.
    /// </summary>
    uint GetFpccrReadyBits(int originalException, bool secure);

    /// <summary>The core enters (true) or leaves (false) Lockup.</summary>
    void SetLockupState(bool value);
}

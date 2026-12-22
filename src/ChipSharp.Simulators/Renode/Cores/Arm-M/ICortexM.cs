namespace ChipSharp.Simulators.Renode.Peripherals.CPU;

/// <summary>
/// ChipSharp's own (not a port): what the NVIC asks of its Cortex-M core, the members of Renode's CortexM (CortexM.cs at
/// renode-infrastructure 137582ff) that NVIC.cs uses, with their names and meanings. In Renode they read and write tlib's
/// CPU state; here the core (the shared ARMv7-M/ARMv8-M core of phase 2) keeps them. The registers the NVIC only passes
/// through (VTOR, CCR, CPACR, the fault status and address registers, the FP context registers, the MPU's and the SAU's)
/// are the core's: the NVIC reads and writes them on the bus, the core acts on them. Each "_NS" or "NonSecure" member is
/// the Non-secure bank of a core with TrustZone, never used without it. Three of CortexM's methods are named here without
/// their "Set": SetSleepOnExceptionExit is <see cref="SleepOnExceptionExit"/>, SetSevOnPending is
/// <see cref="SevOnPending"/>, SetEventFlag is <see cref="SignalEvent"/>.
/// </summary>
public interface ICortexM : ICPU
{
    /// <summary>The core's CPUID value (Renode: its model's, e.g. 0x410FC231 for "cortex-m3").</summary>
    uint ModelID { get; }

    /// <summary>The ARM architecture's version: 6 (v6-M), 7 (v7-M) or 8 (v8-M); STIR exists from 7.</summary>
    uint ArchitectureVersion { get; }

    /// <summary>Whether the core is ARMv8-M (its MPU is PMSAv8, else PMSAv7).</summary>
    bool IsV8 { get; }

    /// <summary>Whether the core has the Security Extension.</summary>
    bool TrustZoneEnabled { get; }

    /// <summary>Whether the core runs in Secure state now (with TrustZone only).</summary>
    bool SecureState { get; }

    /// <summary>The program counter, for the NVIC's message about an MPU write on a core with no MPU.</summary>
    uint PC { get; }

    /// <summary>xPSR: the NVIC takes IPSR (bits 8:0) from it, to tell handler mode.</summary>
    uint XProgramStatusRegister { get; }

    /// <summary>CONTROL: the NVIC takes nPRIV (bit 0) from it.</summary>
    uint Control { get; }

    /// <summary>PRIMASK of the Secure (true) or the Non-secure bank: non-zero masks every configurable exception.</summary>
    uint GetPrimask(bool secure);

    /// <summary>FAULTMASK of the Secure (true) or the Non-secure bank.</summary>
    uint GetFaultmask(bool secure);

    uint VectorTableOffset { get; set; }

    uint VectorTableOffsetNonSecure { get; set; }

    uint ConfigurationAndControlRegister { get; set; }

    uint ConfigurationAndControlRegisterNonSecure { get; set; }

    /// <summary>CFSR (MMFSR, BFSR, UFSR).</summary>
    uint FaultStatus { get; set; }

    uint FaultStatusNonSecure { get; set; }

    uint MemoryFaultAddress { get; }

    uint MemoryFaultAddressNonSecure { get; }

    uint BusFaultAddress { get; }

    uint SecureFaultStatus { get; set; }

    uint SecureFaultAddress { get; }

    uint CPACR { get; set; }

    uint CPACR_NS { get; set; }

    /// <summary>Whether the FPU may be used: the NVIC sets it from CPACR's CP10 (bit 20).</summary>
    bool FpuEnabled { get; set; }

    uint NSACR { get; set; }

    uint FPCCR { get; set; }

    uint FPCCR_NS { get; set; }

    uint FPCAR { get; set; }

    uint FPCAR_NS { get; set; }

    uint FPDSCR { get; set; }

    uint FPDSCR_NS { get; set; }

    uint NumberOfMPURegions { get; }

    // PMSAv7 (ARMv7-M)
    bool MPUEnabled { get; set; }

    bool MPUPrivdefena { get; set; }

    uint MPURegionNumber { get; set; }

    uint MPURegionBaseAddress { get; set; }

    uint MPURegionAttributeAndSize { get; set; }

    // PMSAv8 (ARMv8-M)
    uint PmsaV8Ctrl { get; set; }

    uint PmsaV8Ctrl_NS { get; set; }

    uint PmsaV8Rnr { get; set; }

    uint PmsaV8Rnr_NS { get; set; }

    uint PmsaV8Rbar { get; set; }

    uint PmsaV8Rbar_NS { get; set; }

    uint PmsaV8RbarAlias1 { get; set; }

    uint PmsaV8RbarAlias1_NS { get; set; }

    uint PmsaV8RbarAlias2 { get; set; }

    uint PmsaV8RbarAlias2_NS { get; set; }

    uint PmsaV8RbarAlias3 { get; set; }

    uint PmsaV8RbarAlias3_NS { get; set; }

    uint PmsaV8Rlar { get; set; }

    uint PmsaV8Rlar_NS { get; set; }

    uint PmsaV8RlarAlias1 { get; set; }

    uint PmsaV8RlarAlias1_NS { get; set; }

    uint PmsaV8RlarAlias2 { get; set; }

    uint PmsaV8RlarAlias2_NS { get; set; }

    uint PmsaV8RlarAlias3 { get; set; }

    uint PmsaV8RlarAlias3_NS { get; set; }

    uint PmsaV8Mair0 { get; set; }

    uint PmsaV8Mair0_NS { get; set; }

    uint PmsaV8Mair1 { get; set; }

    uint PmsaV8Mair1_NS { get; set; }

    // the SAU (TrustZone only)
    uint NumberOfSAURegions { get; }

    uint SAUControl { get; set; }

    uint SAURegionNumber { get; set; }

    uint SAURegionBaseAddress { get; set; }

    uint SAURegionLimitAddress { get; set; }

    /// <summary>SCR.SLEEPONEXIT as the NVIC last wrote it: sleep on the return from the last active exception.</summary>
    bool SleepOnExceptionExit { get; set; }

    /// <summary>SCR.SEVONPEND as the NVIC last wrote it: a newly pending exception sets the event register.</summary>
    bool SevOnPending { get; set; }

    /// <summary>Sets the core's event register (what wakes WFE): the NVIC does it for a newly pending exception under SEVONPEND.</summary>
    void SignalEvent();

    /// <summary>The NVIC's hook, called with true when the core enters WFI (sleep) and false when it leaves it.</summary>
    void AddHookAtWfiStateChange(Action<bool> hook);
}

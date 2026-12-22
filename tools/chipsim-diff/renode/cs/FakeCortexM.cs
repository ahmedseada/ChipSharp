using ChipSharp.Simulators.Renode.Peripherals.CPU;

// The core's side of the NVIC, as plain registers with the reset values Renode's tlib core shows when halted (read in
// Renode: CCR 0, VTOR 0, FPCCR 0xC0000000, an MPU of 8 regions), for the differential only.
sealed class FakeCortexM : ICortexM
{
    public FakeCortexM(string model)
    {
        Model = model;
        ModelID = model == "cortex-m3" ? 0x410FC231u : 0x410FC240u;
    }

    public string Model { get; }
    public uint ModelID { get; }
    public uint ArchitectureVersion => 7;
    public bool IsV8 => false;
    public bool TrustZoneEnabled => false;
    public bool SecureState => false;
    public uint PC => 0;
    public uint XProgramStatusRegister => 0x01000000;
    public uint Control => 0;
    public uint Primask { get; set; }
    public uint Faultmask { get; set; }
    public uint GetPrimask(bool secure) => Primask;
    public uint GetFaultmask(bool secure) => Faultmask;
    public uint VectorTableOffset { get; set; }
    public uint VectorTableOffsetNonSecure { get; set; }
    public uint ConfigurationAndControlRegister { get; set; }
    public uint ConfigurationAndControlRegisterNonSecure { get; set; }
    public uint FaultStatus { get; set; }
    public uint FaultStatusNonSecure { get; set; }
    public uint MemoryFaultAddress => 0;
    public uint MemoryFaultAddressNonSecure => 0;
    public uint BusFaultAddress => 0;
    public uint SecureFaultStatus { get; set; }
    public uint SecureFaultAddress => 0;
    public uint CPACR { get; set; }
    public uint CPACR_NS { get; set; }
    public bool FpuEnabled { get; set; }
    public uint NSACR { get; set; }
    public uint FPCCR { get; set; } = 0xC0000000;
    public uint FPCCR_NS { get; set; }
    public uint FPCAR { get; set; }
    public uint FPCAR_NS { get; set; }
    public uint FPDSCR { get; set; }
    public uint FPDSCR_NS { get; set; }
    public uint NumberOfMPURegions => 8;
    public bool MPUEnabled { get; set; }
    public bool MPUPrivdefena { get; set; }
    public uint MPURegionNumber { get; set; }
    public uint MPURegionBaseAddress { get; set; }
    public uint MPURegionAttributeAndSize { get; set; }
    public uint PmsaV8Ctrl { get; set; }
    public uint PmsaV8Ctrl_NS { get; set; }
    public uint PmsaV8Rnr { get; set; }
    public uint PmsaV8Rnr_NS { get; set; }
    public uint PmsaV8Rbar { get; set; }
    public uint PmsaV8Rbar_NS { get; set; }
    public uint PmsaV8RbarAlias1 { get; set; }
    public uint PmsaV8RbarAlias1_NS { get; set; }
    public uint PmsaV8RbarAlias2 { get; set; }
    public uint PmsaV8RbarAlias2_NS { get; set; }
    public uint PmsaV8RbarAlias3 { get; set; }
    public uint PmsaV8RbarAlias3_NS { get; set; }
    public uint PmsaV8Rlar { get; set; }
    public uint PmsaV8Rlar_NS { get; set; }
    public uint PmsaV8RlarAlias1 { get; set; }
    public uint PmsaV8RlarAlias1_NS { get; set; }
    public uint PmsaV8RlarAlias2 { get; set; }
    public uint PmsaV8RlarAlias2_NS { get; set; }
    public uint PmsaV8RlarAlias3 { get; set; }
    public uint PmsaV8RlarAlias3_NS { get; set; }
    public uint PmsaV8Mair0 { get; set; }
    public uint PmsaV8Mair0_NS { get; set; }
    public uint PmsaV8Mair1 { get; set; }
    public uint PmsaV8Mair1_NS { get; set; }
    public uint NumberOfSAURegions => 0;
    public uint SAUControl { get; set; }
    public uint SAURegionNumber { get; set; }
    public uint SAURegionBaseAddress { get; set; }
    public uint SAURegionLimitAddress { get; set; }
    public bool SleepOnExceptionExit { get; set; }
    public bool SevOnPending { get; set; }
    public void SignalEvent() { }
    public void AddHookAtWfiStateChange(Action<bool> hook) { }
    public void SyncTime() { }
    public void Reset() { }
}

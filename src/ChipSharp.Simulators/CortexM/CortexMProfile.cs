namespace ChipSharp.Simulators.CortexM;

/// <summary>The architecture a <see cref="CortexMProfile"/> runs.</summary>
public enum CortexMArchitecture
{
    /// <summary>ARMv8-M Mainline with the Security Extension (the RP2350's Cortex-M33).</summary>
    ArmV8MMainline,

    /// <summary>
    /// ARMv7-M (the Cortex-M3), or ARMv7E-M with <see cref="CortexMProfile.Dsp"/> (the Cortex-M4): no Secure state, no
    /// SAU, TT, SG, BXNS or BLXNS, no stack limits, no banked Non-secure registers, no LDA or STL (ARMv7-M Architecture
    /// Reference Manual, Arm DDI 0403E).
    /// </summary>
    ArmV7M,
}

/// <summary>The floating-point unit a <see cref="CortexMProfile"/> has.</summary>
public enum CortexMFpu
{
    /// <summary>
    /// None, as on the Cortex-M3: an FPU instruction is a UsageFault (the architecture's NOCP; kept from Renode, the
    /// ARMv7-M profiles make it UNDEFINSTR).
    /// </summary>
    None,

    /// <summary>Single precision: the RP2350's FPv5-SP, the Cortex-M4F's FPv4-SP (DDI 0403E, A2.5).</summary>
    SinglePrecision,

    /// <summary>Double precision, as the Cortex-M7's FPv5-D16 (not yet supported).</summary>
    DoublePrecision,
}

/// <summary>Where a <see cref="CortexMProfile"/> sends coprocessor instructions.</summary>
public enum CortexMCoprocessors
{
    /// <summary>CP10 and CP11 to the FPU, any other the chip has to the chip (the RP2350's GPIOC, DCP and RCP).</summary>
    FpuAndChip,

    /// <summary>
    /// CP10 and CP11 to the FPU; any other coprocessor is a UsageFault (the architecture's NOCP, DDI 0403E B3.2.20; kept
    /// from Renode, UNDEFINSTR).
    /// </summary>
    FpuOnly,
}

/// <summary>Where a <see cref="CortexMProfile"/>'s exceptions come from and go.</summary>
public enum CortexMExceptionModel
{
    /// <summary>rp2350js's own exception logic, over the chip's <see cref="CortexMCoreState"/> (the RP2350's PPB).</summary>
    Rp2350js,

    /// <summary>
    /// Renode's NVIC (src/ChipSharp.Simulators/Renode/Cores/Arm-M/NVIC.cs, ported) through its INVIC seam: the core takes
    /// what the NVIC says can be taken, and pends SVCall, PendSV and its faults on it.
    /// </summary>
    RenodeNvic,
}

/// <summary>How a <see cref="CortexMProfile"/> counts the time its instructions take.</summary>
public enum CortexMTiming
{
    /// <summary>rp2350js's cycle table: each instruction its cycles, 12 for an exception taken.</summary>
    Rp2350jsCycles,

    /// <summary>
    /// Renode's: one unit for each instruction, which Renode's machines (100 MIPS) count as 10 ns, whatever the clock
    /// (docs/contributing/chipsim-arm.md, Renode's time model).
    /// </summary>
    RenodeInstructions,
}

/// <summary>
/// What a <see cref="CortexM33Core"/> is: its architecture, the rp2350js quirks it keeps, its FPU, its coprocessors, its
/// NVIC's size, where its exceptions come from, and how its time is counted. The core is given one when it is made and
/// keeps it. ChipSharp's own (docs/contributing/chipsim-arm.md, the core paragraph): <see cref="Rp2350"/> is the
/// RP2350's, which does exactly what rp2350js does; <see cref="CortexM3"/> and <see cref="CortexM4F"/> are the
/// ARMv7-M chips', which behave as Renode 1.17.1's CPU does (tools/chipsim-diff/armv7m-core).
/// </summary>
public sealed class CortexMProfile
{
    /// <summary>The RP2350's Cortex-M33, as rp2350js runs it: its quirks kept, its PPB, its cycle table.</summary>
    public static CortexMProfile Rp2350 { get; } = new()
    {
        Model = "cortex-m33",
        CpuId = 0x410FD213,
        Architecture = CortexMArchitecture.ArmV8MMainline,
        Dsp = true,
        Rp2350jsQuirks = true,
        Fpu = CortexMFpu.SinglePrecision,
        Coprocessors = CortexMCoprocessors.FpuAndChip,
        InterruptLines = 52,
        PriorityBits = 4,
        Exceptions = CortexMExceptionModel.Rp2350js,
        Timing = CortexMTiming.Rp2350jsCycles,
    };

    /// <summary>
    /// The Cortex-M3 (the STM32F103's): ARMv7-M without an FPU, as Renode's "cortex-m3" CPU, its NVIC Renode's with 4
    /// priority bits (Renode 1.17.1's platforms/cpus/stm32f103.repl: priorityMask 0xF0). Kept from Renode: the DSP
    /// extension's instructions run (Renode's Cortex-M3 runs them; the silicon's are UNDEFINED, DDI 0403E A4.4).
    /// </summary>
    public static CortexMProfile CortexM3 { get; } = new()
    {
        Model = "cortex-m3",
        CpuId = 0x410FC231,
        Architecture = CortexMArchitecture.ArmV7M,
        Dsp = true,
        Rp2350jsQuirks = false,
        Fpu = CortexMFpu.None,
        Coprocessors = CortexMCoprocessors.FpuOnly,
        InterruptLines = 496,
        PriorityBits = 4,
        Exceptions = CortexMExceptionModel.RenodeNvic,
        Timing = CortexMTiming.RenodeInstructions,
    };

    /// <summary>
    /// The Cortex-M4F (the STM32F411's): ARMv7E-M with the DSP extension and FPv4-SP, as Renode's "cortex-m4f" CPU, its
    /// NVIC Renode's with 4 priority bits (Renode 1.17.1's platforms/cpus/stm32f4.repl, which stm32f412.repl includes: priorityMask 0xF0).
    /// </summary>
    public static CortexMProfile CortexM4F { get; } = new()
    {
        Model = "cortex-m4f",
        CpuId = 0x411FC272,
        Architecture = CortexMArchitecture.ArmV7M,
        Dsp = true,
        Rp2350jsQuirks = false,
        Fpu = CortexMFpu.SinglePrecision,
        Coprocessors = CortexMCoprocessors.FpuOnly,
        InterruptLines = 496,
        PriorityBits = 4,
        Exceptions = CortexMExceptionModel.RenodeNvic,
        Timing = CortexMTiming.RenodeInstructions,
    };

    /// <summary>The core's name, as Renode's cpuType ("cortex-m3", "cortex-m4f"; "cortex-m33" for the RP2350).</summary>
    public required string Model { get; init; }

    /// <summary>
    /// The SCB's CPUID value: the RP2350's M33 r0p3 (RP2350 datasheet 3.7.5; rp2350js's PPB answers it itself), and
    /// for the ARMv7-M profiles what Renode 1.17.1's CPU of that model reads (the NVIC takes it from the core):
    /// 0x410FC231 for "cortex-m3"; 0x411FC272 for "cortex-m4f", which is a Cortex-M7's (kept from Renode: a Cortex-M4
    /// r0p1 reads 0x410FC241, Cortex-M4 Technical Reference Manual 4.3.1).
    /// </summary>
    public required uint CpuId { get; init; }

    public required CortexMArchitecture Architecture { get; init; }

    /// <summary>Whether the core has the DSP extension (ARMv7E-M's, DDI 0403E A4.1): the SIMD, saturating and packing instructions.</summary>
    public required bool Dsp { get; init; }

    /// <summary>
    /// Whether the core keeps rp2350js's quirks, each marked "kept from rp2350js" in the code (the list:
    /// docs/contributing/chipsim-rp2.md). Off, each behaves as the architecture does.
    /// </summary>
    public required bool Rp2350jsQuirks { get; init; }

    public required CortexMFpu Fpu { get; init; }

    public required CortexMCoprocessors Coprocessors { get; init; }

    /// <summary>
    /// The NVIC's external interrupt lines: rp2350js's 52 for the RP2350; for the ARMv7-M profiles the 496 of Renode's
    /// NVIC (src/ChipSharp.Simulators/Renode/Cores/Arm-M/NVIC.cs, whose ICTR reads 7), whatever the chip wires.
    /// </summary>
    public required int InterruptLines { get; init; }

    /// <summary>The priority bits the NVIC implements (the top bits of each priority byte).</summary>
    public required int PriorityBits { get; init; }

    public required CortexMExceptionModel Exceptions { get; init; }

    public required CortexMTiming Timing { get; init; }

    /// <summary>The mask of the priority bits the NVIC keeps, as Renode's NVIC takes it (priorityMask: 0xF0 for 4 bits).</summary>
    public byte PriorityMask => (byte)(0xff << (8 - PriorityBits));

    /// <summary>Whether the profile is ARMv7-M's.</summary>
    public bool IsArmV7M => Architecture == CortexMArchitecture.ArmV7M;

    /// <summary>
    /// Throws for a profile the core cannot run: rp2350js's exception logic goes with ARMv8-M, its quirks, its cycle
    /// table and the RP2350's coprocessors; Renode's NVIC with ARMv7-M, no quirks, Renode's timing and the FPU alone;
    /// no double-precision FPU yet.
    /// </summary>
    public void Validate()
    {
        var rp2350 = Exceptions == CortexMExceptionModel.Rp2350js;
        var consistent = rp2350
            ? Architecture == CortexMArchitecture.ArmV8MMainline && Rp2350jsQuirks && Timing == CortexMTiming.Rp2350jsCycles
              && Coprocessors == CortexMCoprocessors.FpuAndChip && Fpu == CortexMFpu.SinglePrecision
            : Architecture == CortexMArchitecture.ArmV7M && !Rp2350jsQuirks && Timing == CortexMTiming.RenodeInstructions
              && Coprocessors == CortexMCoprocessors.FpuOnly && Fpu != CortexMFpu.DoublePrecision;
        if (!consistent || PriorityBits is < 2 or > 8 || InterruptLines is < 1 or > 496)
        {
            throw new ArgumentException($"The core cannot run the profile {Model}: {Architecture}, quirks {Rp2350jsQuirks}, " +
                $"{Fpu}, {Coprocessors}, {Exceptions}, {Timing}, {PriorityBits} priority bits, {InterruptLines} lines.");
        }
    }
}

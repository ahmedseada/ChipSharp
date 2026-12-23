namespace ChipSharp.Simulators.CortexM;

/// <summary>
/// The architecture a <see cref="CortexMProfile"/> runs, which picks the core's decoder, its step and how the step's
/// time is counted, and where its coprocessor instructions go.
/// </summary>
public enum CortexMArchitecture
{
    /// <summary>
    /// ARMv8-M Mainline with the Security Extension (the RP2350's Cortex-M33), as rp2350js runs it: rp2350js's cycle
    /// table (each instruction its cycles, 12 for an exception taken); CP10 and CP11 to the FPU, any other coprocessor
    /// the chip has to the chip (the RP2350's GPIOC, DCP and RCP).
    /// </summary>
    ArmV8MMainline,

    /// <summary>
    /// ARMv7-M (the Cortex-M3), or ARMv7E-M with <see cref="CortexMProfile.Dsp"/> (the Cortex-M4): no Secure state, no
    /// SAU, TT, SG, BXNS or BLXNS, no stack limits, no banked Non-secure registers, no LDA or STL (ARMv7-M Architecture
    /// Reference Manual, Arm DDI 0403E). Its time is Renode's: one unit a step, which Renode's machines (100 MIPS)
    /// count as 10 ns whatever the clock (docs/contributing/chipsim-arm.md, Renode's time model). CP10 and CP11 go to
    /// the FPU; any other coprocessor is a UsageFault (the architecture's NOCP, DDI 0403E B3.2.20; kept from Renode,
    /// UNDEFINSTR).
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

/// <summary>
/// What a <see cref="CortexM33Core"/> is: its architecture (which also decides how its time is counted and where its
/// coprocessor instructions go), the rp2350js quirks it keeps, its FPU, its NVIC's lines and priority bits, and where
/// its exceptions come from. The core is given one when it is made and keeps it. ChipSharp's own
/// (docs/contributing/chipsim-arm.md, the core paragraph): <see cref="Rp2350"/> is the RP2350's, which does exactly
/// what rp2350js does; <see cref="CortexM3"/> and <see cref="CortexM4F"/> are the ARMv7-M chips', which behave as
/// Renode 1.17.1's CPU does (tools/chipsim-diff/armv7m-core).
/// </summary>
public sealed class CortexMProfile
{
    /// <summary>
    /// The RP2350's Cortex-M33, as rp2350js runs it: its quirks kept, its PPB, its cycle table, its 52 interrupt lines,
    /// and the 3 priority bits it compares (kept from rp2350js: the RP2350's M33 has 4, RP2350 datasheet 3.7;
    /// docs/contributing/chipsim-rp2.md).
    /// </summary>
    public static CortexMProfile Rp2350 { get; } = new()
    {
        Model = "cortex-m33",
        CpuId = 0x410FD213,
        Architecture = CortexMArchitecture.ArmV8MMainline,
        Dsp = true,
        Rp2350jsQuirks = true,
        Fpu = CortexMFpu.SinglePrecision,
        InterruptLines = 52,
        PriorityBits = 3,
        Exceptions = CortexMExceptionModel.Rp2350js,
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
        InterruptLines = 496,
        PriorityBits = 4,
        Exceptions = CortexMExceptionModel.RenodeNvic,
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
        InterruptLines = 496,
        PriorityBits = 4,
        Exceptions = CortexMExceptionModel.RenodeNvic,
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

    /// <summary>
    /// The architecture, which picks the core's decoder, its step, its time and its coprocessors
    /// (<see cref="CortexMArchitecture"/>).
    /// </summary>
    public required CortexMArchitecture Architecture { get; init; }

    /// <summary>Whether the core has the DSP extension (ARMv7E-M's, DDI 0403E A4.1): the SIMD, saturating and packing instructions.</summary>
    public required bool Dsp { get; init; }

    /// <summary>
    /// Whether the core keeps rp2350js's quirks, each marked "kept from rp2350js" in the code (the list:
    /// docs/contributing/chipsim-rp2.md). Off, each behaves as the architecture does.
    /// </summary>
    public required bool Rp2350jsQuirks { get; init; }

    public required CortexMFpu Fpu { get; init; }

    /// <summary>
    /// The NVIC's external interrupt lines: rp2350js's 52 for the RP2350, which its exceptions take (the core's
    /// rp2350js logic reads them); for the ARMv7-M profiles the 496 of Renode's NVIC
    /// (src/ChipSharp.Simulators/Renode/Cores/Arm-M/NVIC.cs, whose ICTR reads 7), whatever the chip wires.
    /// </summary>
    public required int InterruptLines { get; init; }

    /// <summary>
    /// The priority bits compared (the top bits of each priority byte): for the RP2350 the 3 rp2350js compares, which
    /// the core's rp2350js logic reads (<see cref="PriorityMask"/>); for the ARMv7-M profiles the 4 of their chips'
    /// NVIC, which the chip gives Renode's NVIC as its priorityMask.
    /// </summary>
    public required int PriorityBits { get; init; }

    public required CortexMExceptionModel Exceptions { get; init; }

    /// <summary>
    /// The mask of the priority bits, as Renode's NVIC takes it (priorityMask: 0xF0 for 4 bits) and the core's rp2350js
    /// logic compares with it (0xE0 for 3).
    /// </summary>
    public byte PriorityMask => (byte)(0xff << (8 - PriorityBits));

    /// <summary>Whether the profile is ARMv7-M's.</summary>
    public bool IsArmV7M => Architecture == CortexMArchitecture.ArmV7M;

    /// <summary>
    /// Throws for a profile the core cannot run: rp2350js's exception logic goes with ARMv8-M, its quirks and its
    /// single-precision FPU, and keeps 64 interrupt lines at most (two banks of 32); Renode's NVIC with ARMv7-M and no
    /// quirks; no double-precision FPU yet.
    /// </summary>
    public void Validate()
    {
        var rp2350 = Exceptions == CortexMExceptionModel.Rp2350js;
        var consistent = rp2350
            ? Architecture == CortexMArchitecture.ArmV8MMainline && Rp2350jsQuirks && Fpu == CortexMFpu.SinglePrecision
            : Architecture == CortexMArchitecture.ArmV7M && !Rp2350jsQuirks && Fpu != CortexMFpu.DoublePrecision;
        if (!consistent || PriorityBits is < 2 or > 8 || InterruptLines < 1 || InterruptLines > (rp2350 ? 64 : 496))
        {
            throw new ArgumentException($"The core cannot run the profile {Model}: {Architecture}, quirks {Rp2350jsQuirks}, " +
                $"{Fpu}, {Exceptions}, {PriorityBits} priority bits, {InterruptLines} lines.");
        }
    }
}

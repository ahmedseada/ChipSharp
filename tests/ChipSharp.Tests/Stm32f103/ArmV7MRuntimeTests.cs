using ChipSharp.Abstractions;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The ARMv7-M base (the runtime "armv7m") as data: what a later chip's file says (another core, an FPU and its float ABI,
/// its interrupts and bits of priority) is all it takes. The Cortex-M3's soft float, a Cortex-M4F's fpv4-sp-d16 with the
/// hard-float ABI (floats in the FPU, doubles still compiler-rt's), a Cortex-M7's fpv5-d16 (doubles too): clang's flags,
/// the compiler-rt the runtime builds for each, the FPU turned on at reset, and a program built for each; and the
/// configuration and vector table the runtime writes from a target.
/// </summary>
public sealed class ArmV7MRuntimeTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>What an STM32F411's or nRF52840's file says of its Cortex-M4F (the Blue Pill's chip, for the build alone).</summary>
    private const string CortexM4F =
        """{ "triple": "thumbv7em-none-eabihf", "cpu": "cortex-m4", "mfpu": "fpv4-sp-d16", "mfloatAbi": "hard" }""";

    /// <summary>What an STM32H743's file says of its Cortex-M7 with the double-precision FPU.</summary>
    private const string CortexM7 =
        """{ "triple": "thumbv7em-none-eabihf", "cpu": "cortex-m7", "mfpu": "fpv5-d16", "mfloatAbi": "hard" }""";

    public ArmV7MRuntimeTests()
    {
        Directory.CreateDirectory(_scratch);
    }

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void Each_FPU_is_data_clangs_flags_and_the_compiler_rt_the_runtime_builds()
    {
        var m3 = Targets.Load("bluepill");
        var m4f = Stm32f103Build.With(_scratch, "m4f-pill", CortexM4F);
        var m7 = Stm32f103Build.With(_scratch, "m7-pill", CortexM7);

        Assert.Equal(["-mcpu=cortex-m4", "-mfpu=fpv4-sp-d16", "-mfloat-abi=hard"],
            ChipSettings.Read(m4f).ProcessorFlags(ClangDriver.Clang));
        Assert.Equal((FloatHardware.None, FloatHardware.Single, FloatHardware.Double),
            (ArmV7MRuntime.FloatHardwareOf(m3), ArmV7MRuntime.FloatHardwareOf(m4f), ArmV7MRuntime.FloatHardwareOf(m7)));

        // the M3: all of compiler-rt's float arithmetic, as ARMv6-M has it
        string Units(TargetDescription target) => string.Join(" ", new ArmV7MRuntime().Startup(target).Files
            .Where(f => f.FileName.StartsWith("compiler_rt_", StringComparison.Ordinal)).Select(f => f.FileName));
        Assert.Equal(CompilerRt.Sources().Select(f => f.Content),
            CompilerRt.Sources(FloatHardware.None, hardFloatAbi: false).Select(f => f.Content));
        Assert.Equal("compiler_rt_float32.c compiler_rt_float64.c compiler_rt_float32_int64.c compiler_rt_float64_int64.c " +
            "compiler_rt_extend.c compiler_rt_trunc.c", Units(m3));

        // the M4F: no float operation but the conversion from a long; the doubles and every conversion to and from them;
        // the run-time ABI's calls in the integer registers (COMPILER_RT_ARMHF_TARGET)
        var m4fUnits = CompilerRt.Sources(FloatHardware.Single, hardFloatAbi: true);
        var float32 = m4fUnits.Single(f => f.FileName == "compiler_rt_float32.c").Content;
        Assert.Contains("#line 1 \"floatdisf.c\"", float32);
        Assert.DoesNotContain("#line 1 \"addsf3.c\"", float32);
        Assert.Contains("#line 1 \"adddf3.c\"", m4fUnits.Single(f => f.FileName == "compiler_rt_float64.c").Content);
        Assert.All(m4fUnits.Where(f => f.FileName.StartsWith("compiler_rt_", StringComparison.Ordinal)),
            unit => Assert.Contains("\n#define COMPILER_RT_ARMHF_TARGET 1\n", unit.Content));
        Assert.Equal("compiler_rt_float32.c compiler_rt_float64.c compiler_rt_float32_int64.c compiler_rt_float64_int64.c " +
            "compiler_rt_extend.c compiler_rt_trunc.c", Units(m4f));

        // the M7 with doubles: only the conversions to and from 64-bit integers
        Assert.Equal("compiler_rt_float32.c compiler_rt_float64.c compiler_rt_float32_int64.c compiler_rt_float64_int64.c",
            Units(m7));
        Assert.DoesNotContain("adddf3.c", new ArmV7MRuntime().Startup(m7).Files.Single(f => f.FileName == "compiler_rt_float64.c").Content);
    }

    [Fact]
    public void An_FPU_or_float_ABI_the_runtime_does_not_know_is_refused_naming_those_it_does()
    {
        var neon = Stm32f103Build.With(_scratch, "neon-pill", """{ "mfpu": "neon" }""");
        var odd = Stm32f103Build.With(_scratch, "odd-pill", """{ "mfloatAbi": "maybe" }""");

        Assert.StartsWith("Target 'neon-pill': 'mfpu' is \"neon\", which the armv7m runtime does not know: it is \"none\" " +
            "(Cortex-M3), \"fpv4-sp-d16\" (Cortex-M4F)",
            Assert.Throws<ChipSharpException>(() => new ArmV7MRuntime().Startup(neon)).Message);
        Assert.StartsWith("Target 'odd-pill': 'mfloatAbi' is \"maybe\"",
            Assert.Throws<ChipSharpException>(() => new ArmV7MRuntime().Startup(odd)).Message);
    }

    [Fact]
    public void The_configuration_and_the_vector_table_are_written_from_the_targets_interrupts_and_priority_bits()
    {
        var board = Targets.Load("bluepill");
        var config = ArmV7MRuntime.ConfigHeader(board);

        Assert.Contains("#define CHIPSHARP_ARMV7M_VECTORS 43u\n", config);
        Assert.Contains("#define CHIPSHARP_ARMV7M_PRIORITY_BITS 4u\n", config);
        Assert.Contains("#define CHIPSHARP_ARMV7M_TIMER_EVENT chipsharp_isr_irq43\n", config);

        var vectors = new ArmV7MRuntime().InterruptEntry(board).Files.Single().Content;
        Assert.Contains("const chipsharp_vector chipsharp_vectors[59] = {", vectors);
        Assert.Contains("CHIPSHARP_HANDLER(chipsharp_isr_irq42);\n", vectors);
        Assert.DoesNotContain("chipsharp_isr_irq43", vectors);
        Assert.Contains("    chipsharp_isr_irq0, // 16\n", vectors);
        Assert.Contains("    chipsharp_isr_systick,                   // 15\n", vectors);
        Assert.Equal(Frontend.TargetInterrupt.HandlerSymbol(30), ArmV7MRuntime.Handler(30));

        // an nRF52840's 48 interrupts and 3 bits of priority; a chip that says neither is told what to write
        var nrf = Stm32f103Build.With(_scratch, "nrf-pill", """{ "vectors": 48, "nvicPriorityBits": 3 }""");
        Assert.Contains("#define CHIPSHARP_ARMV7M_PRIORITY_BITS 3u\n", ArmV7MRuntime.ConfigHeader(nrf));
        Assert.Contains("chipsharp_vectors[64]", new ArmV7MRuntime().InterruptEntry(nrf).Files.Single().Content);
        var none = Stm32f103Build.With(_scratch, "bare-pill", """{ "vectors": null }""");
        Assert.StartsWith("Target 'bare-pill': 'vectors' is missing: the chip's interrupts",
            Assert.Throws<ChipSharpException>(() => ArmV7MRuntime.ConfigHeader(none)).Message);
    }

    [PicoFact]
    public void A_Cortex_M4F_build_turns_its_FPU_on_at_reset_computes_floats_in_it_and_doubles_in_compiler_rt()
    {
        var program = Stm32f103Build.Build(Stm32f103LinkTests.Computes, "Computes", _scratch,
            Stm32f103Build.With(_scratch, "m4f-pill", CortexM4F));

        var attributes = Stm32f103Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        Assert.Matches(@"TagName: CPU_arch\s+Description: ARM v7E-M", attributes);
        Assert.Matches(@"TagName: ABI_VFP_args\s+Description: AAPCS VFP", attributes);

        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        // CPACR (0xE000ED88): CP10 and CP11 on, then DSB and ISB, before the start
        var reset = Stm32f103Build.Function(code, "chipsharp_reset");
        Assert.Contains("0xed88", reset);
        Assert.Contains("0xf00000", reset);
        Assert.Contains("isb", reset);
        Assert.Contains("<chipsharp_start>", reset);
        Assert.Matches(@"\tv(div|mul|add|sub)\.f32\t", code);
        Assert.Contains("__aeabi_ddiv", program.File.Symbols.Keys);
        Assert.DoesNotContain("__aeabi_fdiv", program.File.Symbols.Keys);
    }

    [PicoFact]
    public void A_Cortex_M7_build_with_doubles_in_its_FPU_calls_no_float_arithmetic_of_compiler_rts()
    {
        var program = Stm32f103Build.Build(Stm32f103LinkTests.Computes, "Computes", _scratch,
            Stm32f103Build.With(_scratch, "m7-pill", CortexM7));

        // (llvm-objdump decodes the M7's FPU, FPv5, only when told the CPU)
        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", "--mcpu=cortex-m7", program.Elf);
        Assert.Matches(@"\tvdiv\.f64\t", code);
        Assert.All((string[])["__aeabi_ddiv", "__aeabi_dadd", "__aeabi_fdiv", "__aeabi_d2f"],
            helper => Assert.DoesNotContain(helper, program.File.Symbols.Keys));
    }
}

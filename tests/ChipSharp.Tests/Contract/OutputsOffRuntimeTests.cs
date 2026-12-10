using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Analysis;

namespace ChipSharp.Tests.Contract;

/// <summary>
/// The sign that a program drives PWM or DAC outputs (OutputsOffRuntime's chipsharp_outputs_off.h): the code generators
/// add it to a program that calls Pwm.Output or Dac.Output, and to no other, so that only such a program's failure stop
/// turns its outputs off and every other program is built as before. (The stop itself runs in the simulators: the
/// conformance suite's A_program_that_fails_stops_its_PWM_outputs_low and ..._takes_its_DAC_outputs_to_0_V_and_off.)
/// </summary>
public sealed class OutputsOffRuntimeTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void A_program_that_makes_a_PWM_or_DAC_output_is_built_with_the_sign_and_one_that_does_not_without()
    {
        var esp32 = Targets.Load("esp32-devkitc").WithoutHeap();
        var pwm = Lower("""
            using ChipSharp.Hardware;

            Pwm.Output(23, 1000);
            Pwm.Duty(23, 0.5);
            """, esp32);
        var dac = Lower("""
            using ChipSharp.Hardware;

            Dac.Output(25);
            Dac.Write(25, 100);
            """, esp32);
        var pins = Lower("""
            using ChipSharp.Hardware;

            Pin.Output(23);
            Pin.Write(23, true);
            """, esp32);

        Assert.True(OutputsOffRuntime.UsedBy(pwm));
        Assert.True(OutputsOffRuntime.UsedBy(dac));
        Assert.False(OutputsOffRuntime.UsedBy(pins));
        var llvm = new Backend.Llvm.LlvmCodeGenerator();
        var header = Assert.Single(llvm.Generate(pwm, esp32).Files, file => file.FileName == OutputsOffRuntime.HeaderFileName);
        Assert.Contains("#define CHIPSHARP_OUTPUTS_OFF_H", header.Content, StringComparison.Ordinal); // a sign, no more
        Assert.Contains(llvm.Generate(dac, esp32).Files, file => file.FileName == OutputsOffRuntime.HeaderFileName);
        Assert.DoesNotContain(llvm.Generate(pins, esp32).Files, file => file.FileName == OutputsOffRuntime.HeaderFileName);

        // the C code generator (SDCC's chips) too
        var stm8 = Targets.Load("stm8s103-board");
        Assert.Contains(new Backend.C.CCodeGenerator().Generate(Lower("""
                using ChipSharp.Hardware;

                Pwm.Output(28, 1000);
                """, stm8), stm8).Files,
            file => file.FileName == OutputsOffRuntime.HeaderFileName);
    }

    private static Ir.TirModule Lower(string source, TargetDescription target) =>
        IlToTir.Lower(WholeProgramPass.Analyze(InterruptCheckTests.Load(source), target));
}

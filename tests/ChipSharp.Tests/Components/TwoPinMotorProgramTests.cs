using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' TwoPinMotor in a program, as chipsharp check and build see it, without building: it passes the
/// check for the Uno, the CH32V003 and the Pico (two PWM pins of one timer or slice, their pins given as constants) and
/// lowers with no heap and no floating-point code; and it and Motor stay apart, as the two structs are meant to: a
/// program of TwoPinMotor has none of Motor's members but the shared Pulse, and a program of Motor has nothing of
/// TwoPinMotor, so its image is the one it was before TwoPinMotor. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class TwoPinMotorProgramTests
{
    private const string Program = """
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static volatile int speed = 60;

            static void Main()
            {
                var motor = new TwoPinMotor(IN1, IN2, standby: SB, frequency: 977);
                var free = default(TwoPinMotor);
                while (true)
                {
                    motor.Speed(speed);
                    Timing.DelayMilliseconds(500);
                    motor.Speed(-speed);
                    Timing.DelayMilliseconds(500);
                    motor.Brake();
                    motor.Coast();
                    free.Speed(speed);
                    TwoPinMotor.Drive(speed, speed > 90, out var in1, out var in2);
                    Pin.Write(LED, TwoPinMotor.Pulse(in1, 1000) > TwoPinMotor.Pulse(in2, 1000));
                }
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData("uno", "5", "6", "7", "13")]                // D5 and D6: Timer0's two outputs
    [InlineData("ch32v003-evt", "28", "27", "16", "24")]    // PD4 and PD3: TIM2's channels 1 and 2
    [InlineData("pico", "2", "3", "4", "25")]               // GPIO 2 and 3: PWM slice 1, A and B
    public void It_passes_the_check_and_lowers_with_no_heap_and_no_floating_point(string board, string in1, string in2,
        string standby, string led)
    {
        var target = Shipped.Load(board);
        var assembly = Load(Program.Replace("IN1", in1, StringComparison.Ordinal).Replace("IN2", in2, StringComparison.Ordinal)
            .Replace("SB", standby, StringComparison.Ordinal).Replace("LED", led, StringComparison.Ordinal));

        var check = WholeProgramPass.Check(assembly, target);
        Assert.True(check.Problems.Count == 0, string.Join("\n", check.Problems));
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);
        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);

        // the runtime's PWM and pin functions: none of the part's own
        var externals = module.Functions.Where(f => f.Kind == TirFunctionKind.External).Select(f => f.Name).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "ChipSharp.Runtime.PwmOutput", "ChipSharp.Runtime.PwmPulse", "ChipSharp.Runtime.PinOutput", "ChipSharp.Runtime.PinWrite",
        }, externals);
        Assert.DoesNotContain(externals, name => name.Contains("Motor", StringComparison.Ordinal));
    }

    [Fact]
    public void It_and_Motor_stay_apart_a_program_of_one_has_nothing_of_the_others_own_members()
    {
        var two = Parts("""
            using ChipSharp.Components;

            var motor = new TwoPinMotor(in1: 5, in2: 6);
            motor.Speed(60);
            motor.Brake();
            motor.Coast();
            """);
        Assert.Superset(new HashSet<string> { "TwoPinMotor..ctor", "TwoPinMotor.Speed", "TwoPinMotor.Brake", "TwoPinMotor.Coast",
            "TwoPinMotor.Drive", "TwoPinMotor.Set", "TwoPinMotor.Pulse", "TwoPinMotor.Stored" }, two);
        Assert.Equal(["Motor.Pulse"], two.Where(name => name.StartsWith("Motor.", StringComparison.Ordinal)));

        var one = Parts("""
            using ChipSharp.Components;

            var motor = new Motor(pwm: 9, in1: 7, in2: 8, standby: 10);
            motor.Speed(60);
            motor.Brake();
            motor.Coast();
            """);
        Assert.Superset(new HashSet<string> { "Motor..ctor", "Motor.Speed", "Motor.Brake", "Motor.Coast", "Motor.Drive", "Motor.Set",
            "Motor.Pulse", "Motor.Stored" }, one);
        Assert.All(one, name => Assert.StartsWith("Motor.", name));
    }

    /// <summary>The ChipSharp.Components methods a program for the Uno is compiled with, as "Type.Method".</summary>
    private static HashSet<string> Parts(string source) =>
    [
        .. WholeProgramPass.Analyze(Load(source), Shipped.Load("uno")).Methods
            .Where(m => m.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal))
            .Select(m => $"{m.DeclaringType.Name}.{m.Name}"),
    ];

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "TwoPinMotor");
        return IlAssembly.Load(bytes, "TwoPinMotor.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}

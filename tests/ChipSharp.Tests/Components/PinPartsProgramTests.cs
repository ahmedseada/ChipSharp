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
/// ChipSharp.Components' pin, PWM, stepper and GPS parts in a program, as chipsharp check and build see it, without
/// building: all nine at once pass the check for the Uno and the CH32V003 (no heap, their pins given as constants),
/// lower with no heap and no floating-point code (whole numbers only: Servo's angles, Motor's duty cycles, Gps's
/// fields), their tables constant data; a double comes only with the members that give one; a program that uses none
/// of them has nothing of them; and an encoder kept in a static field its pin event's handler alone uses passes the
/// check, where one shared with Main is refused. On the PC only: no chip build, no simulator.
/// </summary>
public sealed class PinPartsProgramTests
{
    /// <summary>Every part, through its whole-number members; the pins are put in for each board.</summary>
    private const string AllParts = """
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                Uart.Open(0, tx: TX, rx: RX, baud: 9600);
                var button = new Button(P1);
                var knob = new Encoder(P2, P3);
                var relay = new Relay(P4);
                var buzzer = new Buzzer(PWM1);
                var servo = new Servo(PWM2, 544, 2400);
                var motor = new Motor(PWM3, P5, P6, standby: P7);
                var stepper = new Stepper(P1, P2, P3, P4, halfStep: false);
                var axis = new StepDir(P5, P6, P7);
                var gps = new Gps();
                StepDir.Microsteps(P1, P2, P3, StepDir.A4988Mode(16) | StepDir.Drv8825Mode(32));
                while (true)
                {
                    if (button.Update() && button.Pressed)
                    {
                        relay.Toggle();
                        buzzer.Play(Note.A4, 100);
                    }

                    knob.Update();
                    servo.Angle(knob.Position);
                    motor.Speed(knob.Position);
                    if (button.Released)
                    {
                        motor.Brake();
                        servo.Stop();
                        stepper.Step(Stepper.HalfStepsPerTurn / 8);
                        stepper.Release();
                        axis.Step(200, 1000, 4000);
                        axis.Enable(false);
                    }

                    if (gps.Update(0) > 0 && gps.Fix)
                    {
                        servo.Pulse(gps.Latitude / 1000000 + gps.Longitude / 1000000 + gps.Satellites + gps.Time + gps.Date
                            + gps.Hdop100 + gps.AltitudeCentimeters + gps.SpeedKnots100 + gps.Course100 + gps.Sentences);
                    }
                }
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData("uno", "1", "0", "2", "3", "4", "5", "6", "7", "8", "3", "9", "5")]
    [InlineData("ch32v003-evt", "29", "30", "16", "17", "18", "21", "22", "23", "24", "28", "20", "26")]
    public void Every_part_passes_the_check_and_lowers_with_no_heap_and_no_floating_point(string board, string tx,
        string rx, string p1, string p2, string p3, string p4, string p5, string p6, string p7, string pwm1, string pwm2,
        string pwm3)
    {
        var target = Shipped.Load(board);
        var source = AllParts.Replace("TX", tx, StringComparison.Ordinal).Replace("RX", rx, StringComparison.Ordinal)
            .Replace("PWM1", pwm1, StringComparison.Ordinal).Replace("PWM2", pwm2, StringComparison.Ordinal)
            .Replace("PWM3", pwm3, StringComparison.Ordinal).Replace("P1", p1, StringComparison.Ordinal)
            .Replace("P2", p2, StringComparison.Ordinal).Replace("P3", p3, StringComparison.Ordinal)
            .Replace("P4", p4, StringComparison.Ordinal).Replace("P5", p5, StringComparison.Ordinal)
            .Replace("P6", p6, StringComparison.Ordinal).Replace("P7", p7, StringComparison.Ordinal);
        var assembly = Load(source);

        Assert.Empty(WholeProgramPass.Check(assembly, target).Problems);
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);
        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);

        // Encoder's state table (28 bytes) and Stepper's sequence (8), constant data
        Assert.Contains(module.Globals, global => global is { IsConstant: true, Elements.Count: 28 });
        Assert.Contains(module.Globals, global => global is { IsConstant: true, Elements.Count: 8 });
        var parts = program.Methods.Select(method => method.DeclaringType.FullName)
            .Where(name => name.StartsWith("ChipSharp.Components.", StringComparison.Ordinal)).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "ChipSharp.Components.Button", "ChipSharp.Components.Encoder", "ChipSharp.Components.Relay",
            "ChipSharp.Components.Buzzer", "ChipSharp.Components.Servo", "ChipSharp.Components.Motor",
            "ChipSharp.Components.Stepper", "ChipSharp.Components.StepDir", "ChipSharp.Components.Gps",
        }, parts);
    }

    [Fact]
    public void A_double_comes_only_with_the_members_that_give_one_and_a_program_that_uses_none_has_nothing_of_them()
    {
        var degrees = Lower("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 1, rx: 0, baud: 9600);
            var gps = new Gps();
            gps.Update(0);
            Pin.Output(13);
            Pin.Write(13, gps.LatitudeDegrees > 45.5);
            """);
        Assert.Contains("double", degrees.Llvm, StringComparison.Ordinal);

        var none = Lower("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Pin.Output(13);
            Pin.Input(2, Pull.Up);
            Pin.Write(13, Pin.Read(2));
            Pwm.Output(9, 50);
            Pwm.PulseMicroseconds(9, 1500);
            """);
        Assert.DoesNotContain(none.Program.Methods,
            method => method.DeclaringType.FullName.StartsWith("ChipSharp.Components.", StringComparison.Ordinal));
        Assert.Empty(none.Module.Globals);
    }

    [Fact]
    public void An_encoder_in_a_static_field_its_handler_alone_uses_passes_the_check_and_one_shared_with_Main_does_not()
    {
        const string Handler = """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            partial class Program
            {
                static Encoder knob = new Encoder(a: 2, b: 3);
                static volatile int position;

                static void Main()
                {
                    Pin.Watch(2);
                    Pin.Watch(3);
                    Pin.Output(25);
                    while (true)
                    {
                        Pin.Write(25, position > 0);
                        SHARED
                    }
                }

                [Interrupt(Event.Pin)]
                static void Turned() => position += knob.Update();
            }
            """;
        var pico = Shipped.Load("pico");

        // made before Main (the type's initializer), used by the handler alone: shared through the volatile int
        Assert.Empty(WholeProgramPass.Check(Load(Handler.Replace("SHARED", "", StringComparison.Ordinal)), pico).Problems);

        // Main reading the struct too: refused, a struct cannot be volatile
        var shared = WholeProgramPass.Check(Load(Handler.Replace("SHARED", "Pin.Write(25, knob.Position > 0);",
            StringComparison.Ordinal)), pico);
        Assert.Contains(shared.Problems, problem => problem.Line.Contains(
            "the static field Program.knob is shared by an interrupt handler and the rest of the program", StringComparison.Ordinal));
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Parts");
        return IlAssembly.Load(bytes, "Parts.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }

    /// <summary>The program in <paramref name="source"/> lowered for the Uno, and its LLVM IR.</summary>
    private static (IlProgram Program, TirModule Module, string Llvm) Lower(string source)
    {
        var uno = Shipped.Load("uno");
        var program = WholeProgramPass.Analyze(Load(source), uno);
        var module = IlToTir.Lower(program);
        return (program, module,
            string.Concat(new LlvmCodeGenerator().Generate(module, uno.WithoutHeap()).Files.Select(f => f.Content)));
    }
}

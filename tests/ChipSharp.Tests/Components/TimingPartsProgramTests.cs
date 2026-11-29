using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Components;

/// <summary>
/// ChipSharp.Components' timing-protocol parts in a program, as chipsharp check and build see it, without building: all
/// of them at once (the HC-SR04, the DHT, the 1-Wire bus and its search, the DS18B20, the HX711, the IR receiver polled
/// and through the program's pin event, the keypad) pass the check for the Uno and the CH32V003, and lower with no heap
/// and no floating-point code, their tables constant data, their timing on ChipSharp.Hardware's Pin.PulseIn,
/// Pin.Low/Release and Interrupts.Off/Restore. And what the check holds them to: the IR receiver's pin event needs the
/// program's handler, a handler cannot time a pulse, and the PFS154 times none. On the PC only: no chip build, no
/// simulator.
/// </summary>
public sealed class TimingPartsProgramTests
{
    /// <summary>Every part, through its whole-number members; the pins are put in for each board.</summary>
    private const string AllParts = """
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        partial class Program
        {
            static void Main()
            {
                var sonar = new Ultrasonic(trigger: P1, echo: P2);
                var air = new Dht(P3);
                var bus = new OneWire(P4);
                var water = new Ds18b20(bus);
                var scale = new Hx711(clock: P5, data: P6, gain: 64);
                var ir = new IrNec(P7);
                var keys = new Keypad(P1, P2, P3, P4, P5, P6, P7, P8);
                Pin.Output(P8);
                IrNec.Watch(P7);
                scale.CountsPerUnit = 420;

                var search = default(OneWireSearch);
                var families = 0;
                while (bus.Search(ref search, out var rom))
                {
                    families += OneWire.Family(rom);
                }

                water.Resolution(10);
                while (true)
                {
                    var total = sonar.Centimeters() + sonar.Millimeters(25) + families;
                    if (air.Read())
                    {
                        total += air.CelsiusTenths + air.HumidityTenths;
                    }

                    if (water.ConvertAndWait() && water.Read())
                    {
                        total += water.CelsiusHundredths;
                    }

                    if (scale.Tare() && scale.Units(out var grams))
                    {
                        total += grams;
                    }

                    if (ir.Receive(out var address, out var command, out var repeat) && !repeat)
                    {
                        total += address + command;
                    }

                    if (IrNec.TryRead(out address, out command, out repeat))
                    {
                        total += command;
                    }

                    total += keys.Read();
                    Pin.Write(P8, total > 100);
                }
            }

            [Interrupt(Event.Pin)]
            static void PinChanged() => IrNec.OnPinChanged();
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData("uno", "2", "3", "4", "5", "6", "7", "8", "9")]
    [InlineData("ch32v003-evt", "16", "17", "18", "19", "20", "21", "22", "23")]
    public void Every_part_passes_the_check_and_lowers_with_no_heap_and_no_floating_point(string board, string p1,
        string p2, string p3, string p4, string p5, string p6, string p7, string p8)
    {
        var target = Shipped.Load(board);
        var source = AllParts.Replace("P1", p1, StringComparison.Ordinal).Replace("P2", p2, StringComparison.Ordinal)
            .Replace("P3", p3, StringComparison.Ordinal).Replace("P4", p4, StringComparison.Ordinal)
            .Replace("P5", p5, StringComparison.Ordinal).Replace("P6", p6, StringComparison.Ordinal)
            .Replace("P7", p7, StringComparison.Ordinal).Replace("P8", p8, StringComparison.Ordinal);
        var assembly = Load(source);

        Assert.Empty(WholeProgramPass.Check(assembly, target).Problems);
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);
        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);

        // the timing on ChipSharp.Hardware's calls for it
        foreach (var call in new[] { "PinPulseIn", "PinLow", "PinRelease", "InterruptsOff", "InterruptsRestore", "PinWatch" })
        {
            Assert.Contains("ChipSharp_Runtime_" + call, llvm, StringComparison.Ordinal);
        }

        // the 1-Wire CRC's table and the keypad's layout, 16 bytes each, constant data
        Assert.True(module.Globals.Count(global => global is { IsConstant: true, Elements.Count: 16 }) >= 2);
        var parts = program.Methods.Select(method => method.DeclaringType.FullName)
            .Where(name => name.StartsWith("ChipSharp.Components.", StringComparison.Ordinal)).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "ChipSharp.Components.Ultrasonic", "ChipSharp.Components.Dht", "ChipSharp.Components.OneWire",
            "ChipSharp.Components.Ds18b20", "ChipSharp.Components.Hx711", "ChipSharp.Components.IrNec",
            "ChipSharp.Components.NecDecoder", "ChipSharp.Components.Keypad", "ChipSharp.Components.Crc8",
        }, parts);
    }

    [Fact]
    public void The_IR_receivers_pin_event_needs_the_programs_handler()
    {
        var problems = WholeProgramPass.Check(Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            IrNec.Watch(15);
            Pin.Output(25);
            while (true)
            {
                Pin.Write(25, IrNec.TryRead(out _, out var command, out _) && command == 162);
            }
            """), Shipped.Load("pico")).Problems;
        Assert.Contains(problems, problem => problem.Line.Contains(
            "the program starts the pin event, which no [Interrupt(Event.Pin)] method handles", StringComparison.Ordinal));
    }

    [Fact]
    public void A_handler_cannot_time_a_pulse_and_the_PFS154_times_none()
    {
        const string Sonar = """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            partial class Program
            {
                static volatile int cm;

                static void Main()
                {
                    Pin.Output(PIN);
                    while (true)
                    {
                        MAIN
                    }
                }

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    HANDLER
                }
            }
            """;

        // an HC-SR04 measured in the timer's handler: refused, it times a pulse
        var inHandler = WholeProgramPass.Check(Load(Sonar.Replace("PIN", "25", StringComparison.Ordinal)
            .Replace("MAIN", "Pin.Write(25, cm > 10);", StringComparison.Ordinal)
            .Replace("HANDLER", "cm = new Ultrasonic(14, 15).Centimeters();", StringComparison.Ordinal)), Shipped.Load("pico"));
        Assert.Contains(inHandler.Problems, problem => problem.Line.Contains(
            "an interrupt handler cannot time a pulse (Pin.PulseIn)", StringComparison.Ordinal));

        // and on the PFS154, anywhere
        var pfs154 = WholeProgramPass.Check(Load(Sonar.Replace("PIN", "4", StringComparison.Ordinal)
            .Replace("MAIN", "Pin.Write(4, new Ultrasonic(5, 6).Centimeters() > 10);", StringComparison.Ordinal)
            .Replace("HANDLER", "", StringComparison.Ordinal)), Shipped.Load("pfs154-bare"));
        Assert.Contains(pfs154.Problems, problem => problem.Line.Contains(
            "Pin.PulseIn needs the runtime's timing of a pulse", StringComparison.Ordinal));
    }

    /// <summary>
    /// The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.
    /// </summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Timing");
        return IlAssembly.Load(bytes, "Timing.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}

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
/// The starter kits' parts in a program, as chipsharp check and build see it, without building: <see
/// cref="ChipSharp.Components.Ds1302"/>, <see cref="ChipSharp.Components.SevenSegmentDigits"/> and <see
/// cref="ChipSharp.Components.LedMatrix"/> (on pins given as spans and as runs, and through a 74HC595 chain) pass the
/// check for the Uno and the CH32V003 and lower with no heap and no floating-point code, SevSeg's letters constant data;
/// a program of <see cref="ChipSharp.Components.SevenSegment"/> and <see cref="ChipSharp.Components.Max7219"/> has
/// nothing of them; and a display refreshed from the timer event passes the check when the handler alone uses it (the
/// number shared through a volatile int), where one shared with Main is refused. On the PC only: no chip build.
/// </summary>
public sealed class KitPartsProgramTests
{
    private const string AllParts = """
        using System;
        using ChipSharp.Components;
        using ChipSharp.Hardware;

        class Program
        {
            static void Main()
            {
                var display = new SevenSegmentDigits(segments: [P1, P2, P3, P4, P5, P6, P7, P8], digits: [P9, P10, P11, P12]);
                var run = new SevenSegmentDigits(firstSegment: P1, firstDigit: P9, digits: 4, commonAnode: true);
                var matrix = new LedMatrix(firstRow: P1, firstColumn: P9);
                var bare = new LedMatrix(rows: [P1, P2, P3, P4, P5, P6, P7, P8], columns: [P9, P10, P11, P12, P13, -1, -1, -1]);
                var chain = Hc595.Pins(data: P1, clock: P2, latch: P3, count: 2);
                var shifted = LedMatrix.Shifted(commonAnode: true);
                var digits = SevenSegmentDigits.Shifted(digits: 4);
                var clock = Ds1302.Open(clk: P11, dat: P12, rst: P13);
                Span<byte> ram = stackalloc byte[4];
                if (clock && !Ds1302.Running)
                {
                    Ds1302.Write(new DateTime(2026, 12, 20, 18, 0, 0));
                    Ds1302.Run(true);
                    Ds1302.Protect(Ds1302.WriteProtected);
                    Ds1302.WriteRam(0, ram);
                    Ds1302.TrickleCharge(0, 0);
                }

                Ds1302.ReadRam(2, ram);
                matrix.Char('A');
                bare.Pixel(1, 2, true);
                shifted.Row(3, bare.Row(2));
                run.Text("HELLO");
                digits.Time(12, 34);
                display.Digit(3, 9, point: true);
                while (true)
                {
                    var now = Ds1302.Read();
                    display.Number(now.Minute * 100 + now.Second);
                    display.Refresh();
                    run.Refresh();
                    matrix.Refresh();
                    bare.Refresh();
                    shifted.Refresh(ref chain);
                    digits.Refresh(ref chain);
                    Timing.DelayMicroseconds(1000);
                }
            }
        }
        """;

    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Theory]
    [InlineData("uno", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12", "13", "14")]
    [InlineData("ch32v003-evt", "16", "17", "18", "19", "20", "21", "22", "23", "24", "25", "26", "27", "28")]
    public void Every_kit_part_passes_the_check_and_lowers_with_no_heap_and_no_floating_point(string board,
        params string[] pins)
    {
        var target = Shipped.Load(board);
        var source = AllParts;
        for (var i = pins.Length; i >= 1; i--)
        {
            source = source.Replace($"P{i}", pins[i - 1], StringComparison.Ordinal);
        }

        var assembly = Load(source);

        Assert.Empty(WholeProgramPass.Check(assembly, target).Problems);
        var program = WholeProgramPass.Analyze(assembly, target);
        var module = IlToTir.Lower(program);
        Assert.False(module.UsesHeap);
        var llvm = string.Concat(new LlvmCodeGenerator().Generate(module, target.WithoutHeap()).Files.Select(f => f.Content));
        Assert.DoesNotContain("double", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("float", llvm, StringComparison.Ordinal);
        Assert.DoesNotContain("chipsharp_new_object", llvm, StringComparison.Ordinal);

        // SevSeg's 26 letters, constant data
        Assert.Contains(module.Globals, global => global is { IsConstant: true, Elements.Count: 26 });
        var parts = program.Methods.Select(method => method.DeclaringType.FullName)
            .Where(name => name.StartsWith("ChipSharp.Components.", StringComparison.Ordinal)).ToHashSet();
        Assert.Superset(new HashSet<string>
        {
            "ChipSharp.Components.Ds1302", "ChipSharp.Components.SevenSegmentDigits", "ChipSharp.Components.LedMatrix",
            "ChipSharp.Components.LedScan",
        }, parts);
    }

    [Fact]
    public void A_program_of_SevenSegment_and_Max7219_has_nothing_of_the_kit_parts()
    {
        var program = WholeProgramPass.Analyze(Load("""
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            var digit = new SevenSegment(firstPin: 2);
            digit.Show(7);
            Spi.Open(0, sck: 13, tx: 11, rx: -1, frequency: 1_000_000, mode: 0);
            var matrix = new Max7219(bus: 0, cs: 10);
            matrix.Open();
            matrix.Number(42);
            """), Shipped.Load("uno"));

        var types = program.Methods.Select(method => method.DeclaringType.FullName).ToHashSet();
        Assert.Contains("ChipSharp.Components.SevenSegment", types);
        Assert.DoesNotContain(types, name => name is "ChipSharp.Components.SevenSegmentDigits" or "ChipSharp.Components.LedScan"
            or "ChipSharp.Components.LedMatrix" or "ChipSharp.Components.BoardPins" or "ChipSharp.Components.Ds1302");
    }

    [Fact]
    public void A_display_the_timer_handler_alone_refreshes_passes_the_check_and_one_shared_with_Main_does_not()
    {
        const string Handler = """
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            partial class Program
            {
                static SevenSegmentDigits display = new SevenSegmentDigits(firstSegment: 2, firstDigit: 10, digits: 4);
                static volatile int count;
                static int shown = -1;

                static void Main()
                {
                    Timing.EveryMicroseconds(2000);
                    while (true)
                    {
                        count++;
                        SHARED
                        Timing.DelayMilliseconds(1000);
                    }
                }

                [Interrupt(Event.Timer)]
                static void Scan()
                {
                    var now = count;
                    if (now != shown)
                    {
                        display.Number(now);
                        shown = now;
                    }

                    display.Refresh();
                }
            }
            """;
        var uno = Shipped.Load("uno");

        Assert.Empty(WholeProgramPass.Check(Load(Handler.Replace("SHARED", "", StringComparison.Ordinal)), uno).Problems);

        var shared = WholeProgramPass.Check(Load(Handler.Replace("SHARED", "display.Blank();", StringComparison.Ordinal)), uno);
        Assert.Contains(shared.Problems, problem => problem.Line.Contains(
            "the static field Program.display is shared by an interrupt handler and the rest of the program",
            StringComparison.Ordinal));
    }

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Kit");
        return IlAssembly.Load(bytes, "Kit.dll", [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
    }
}

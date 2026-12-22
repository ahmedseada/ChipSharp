using System.Text.RegularExpressions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// chipsharp check for wave 2's Wi-Fi gaps: Memory (a heap's numbers) needs a heap, and a program that reads them is a
/// heap program; Console.KeyAvailable needs a console that reads; on the PC Pin and Registers are refused (a PC has no
/// chip's pins or registers); in an interrupt handler printing an IpAddress, a number or a date makes no object and
/// passes, while text kept or built by a ToString is refused as an object; an IpAddress written as text has no culture
/// note, however it is written (a date and a double still have theirs); and the interpreter's refusal of params spans and
/// the other inline arrays. The runs are GapsProgramTests'.
/// </summary>
public sealed partial class GapsCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    [Fact]
    public void Memory_needs_a_heap_and_on_the_Uno_says_there_is_none_to_measure()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Memory.HeapFree);
            Console.WriteLine(Memory.HeapSize);
            Console.WriteLine(Memory.SystemFree);
            """), Targets.Load("uno"));

        Assert.False(analysis.IsSupported);
        Assert.Equal("ChipSharp.Hardware.Memory (HeapFree, HeapSize, SystemFree) needs a heap, and the target 'uno' (2 KB RAM) has no " +
            "heap: 3 places in the top-level statements (IL_0000, IL_000a and IL_0014). Without a heap there is none to measure: " +
            "chipsharp build reports the RAM the program's variables and its stack take.", Assert.Single(analysis.Groups).Line);
    }

    /// <summary>Reading Memory's numbers makes a program a heap program (they work on the heap): it is built with one.</summary>
    [Fact]
    public void Reading_Memory_makes_a_heap_program()
    {
        var reads = ChipSharp.Frontend.Lowering.IlToTir.Lower(WholeProgramPass.Analyze(Load("""
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine(Memory.HeapFree);
            """), Targets.Load("pico")));
        var plain = ChipSharp.Frontend.Lowering.IlToTir.Lower(WholeProgramPass.Analyze(Load("""
            using System;

            Console.WriteLine(42);
            """), Targets.Load("pico")));

        Assert.True(reads.UsesHeap);
        Assert.False(plain.UsesHeap);
    }

    [Fact]
    public void Console_KeyAvailable_needs_a_console_that_reads_and_on_the_PC_says_where_one_is()
    {
        var host = WholeProgramPass.Check(Load("""
            using System;

            Console.WriteLine(Console.KeyAvailable);
            """), Targets.Load("host"));
        var pico = WholeProgramPass.Check(Load("""
            using System;

            Console.WriteLine(Console.KeyAvailable);
            """), Targets.Load("pico"));

        Assert.Equal("Console.KeyAvailable needs a console that reads, and the target 'host' has none: 1 place in the top-level " +
            "statements (IL_0000). On a chip the console reads a serial port (on the Pico, UART0's RX: GPIO 1, at 115200 baud): " +
            "build the program for one, e.g. with -t pico.", Assert.Single(host.Groups).Line);
        Assert.True(pico.IsSupported, pico.Summary);
    }

    [Fact]
    public void On_the_PC_Pin_and_Registers_are_refused_as_a_chips_and_a_chip_keeps_them()
    {
        const string Pins = """
            using ChipSharp.Hardware;

            Pin.Output(25);
            Pin.Toggle(25);
            """;
        const string Registers = """
            using ChipSharp.Hardware;

            Registers.Write(4, Registers.Read(8));
            """;

        Assert.Equal("ChipSharp.Hardware.Pin needs a chip's pins, and the target 'host' has none: 2 places in the top-level statements " +
            "(IL_0002 and IL_0009). Pins are a chip's, not a PC's: build the program for a chip, e.g. with -t pico.",
            Assert.Single(WholeProgramPass.Check(Load(Pins), Targets.Load("host")).Groups).Line);
        Assert.Equal("ChipSharp.Hardware.Registers needs a chip's registers, and the target 'host' has none: 2 places in the top-level " +
            "statements (IL_0002 and IL_0007). Registers are a chip's, not a PC's: build the program for a chip, e.g. with -t pico.",
            Assert.Single(WholeProgramPass.Check(Load(Registers), Targets.Load("host")).Groups).Line);
        Assert.True(WholeProgramPass.Check(Load(Pins), Targets.Load("pico")).IsSupported);
        Assert.True(WholeProgramPass.Check(Load(Registers), Targets.Load("pico")).IsSupported);
        Assert.True(WholeProgramPass.Check(Load(Pins)).IsSupported);
    }

    /// <summary>
    /// A handler may print an IpAddress (Wifi.Address's type), several with a format's alignment, a date, and read Memory
    /// and Console.KeyAvailable: none of it makes an object (only the date's culture note is said).
    /// </summary>
    [Fact]
    public void A_handler_may_print_an_IpAddress_a_number_or_a_date_and_read_Memory_and_KeyAvailable()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMilliseconds(10);
            while (true) { }

            partial class Program
            {
                static int n;

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Console.WriteLine(new IpAddress(192, 168, 1, 40));
                    Console.WriteLine("{0} [{1,16}] [{2,-16}]", n, new IpAddress(10, 0, 2, 15), IpAddress.None);
                    Console.WriteLine(new DateTime(2026, 12, 22, 18, 5, 0));
                    Console.WriteLine(Memory.HeapFree);
                    Console.WriteLine(Console.KeyAvailable);
                }
            }
            """), Targets.Load("pico"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Empty(analysis.Problems);
        Assert.Contains("a date or time written as text", Assert.Single(analysis.Notes).Line, StringComparison.Ordinal);
    }

    /// <summary>
    /// Text a handler keeps (an interpolated string stored in a field) and a ToString that builds text are objects: refused,
    /// each at its place; a ToString that returns a literal is no object; a struct given to Console.WriteLine is boxed, refused.
    /// </summary>
    [Fact]
    public void A_handler_cannot_keep_text_or_call_a_ToString_that_builds_it_and_one_that_returns_a_literal_passes()
    {
        var kept = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMilliseconds(10);
            while (true) { }

            partial class Program
            {
                static int Count;
                static string Text = "";

                [Interrupt(Event.Timer)]
                static void Tick() => Text = $"n {Count}";
            }
            """), Targets.Load("pico"));
        var built = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMilliseconds(10);
            while (true) { }

            struct Shape
            {
                public int Sides;
                public override string ToString() => $"{Sides} sides";
            }

            struct Plain
            {
                public override string ToString() => "plain";
            }

            partial class Program
            {
                static Shape S;
                static Plain P;

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    Console.WriteLine(S.ToString());
                    Console.WriteLine(P.ToString());
                    Console.WriteLine(S);
                }
            }
            """), Targets.Load("pico"));

        const string Hint = " The heap may be in the middle of an allocation or a collection when the interrupt comes: create what " +
            "the handler needs before, e.g. in a static field.";
        // the text it makes, and the field it keeps it in: one line each
        Assert.False(kept.IsSupported);
        var line = Assert.Single(kept.Groups, group => group.Line.StartsWith("an interrupt handler cannot create objects",
            StringComparison.Ordinal)).Line;
        Assert.StartsWith("an interrupt handler cannot create objects (new ...): 1 place in Program.Tick()", line, StringComparison.Ordinal);
        Assert.EndsWith(Hint, line, StringComparison.Ordinal);
        Assert.Single(kept.Groups, group => group.Line.StartsWith("an interrupt handler cannot store an object (a reference other " +
            "than null) in a static field, an object or an array: 1 place in Program.Tick()", StringComparison.Ordinal));
        Assert.Equal(2, kept.Groups.Count);
        Assert.False(built.IsSupported);
        Assert.Equal("an interrupt handler cannot create objects (new ...): 2 places in Program.Tick() (IL_002f) and Shape.ToString() " +
            "(IL_0024)." + Hint, Assert.Single(built.Groups).Line);
    }

    /// <summary>An IpAddress written as text, seven ways: no culture note (its text is the same in every culture).</summary>
    [Fact]
    public void An_IpAddress_written_as_text_has_no_culture_note_and_a_date_and_a_double_keep_theirs()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Hardware;

            var a = new IpAddress(10, 0, 2, 15);
            Console.WriteLine(a);
            Console.WriteLine($"at {a}");
            Console.WriteLine($"[{a,16}]");
            Console.WriteLine(a.ToString());
            Console.WriteLine("at " + a);
            Span<char> chars = stackalloc char[16];
            Console.WriteLine(a.TryFormat(chars, out var written) ? written : 0);
            Console.WriteLine(Wifi.Address);
            Console.WriteLine(new DateTime(2026, 12, 22));
            Console.WriteLine(1.5);
            """));

        Assert.True(analysis.IsSupported, analysis.Summary);
        Assert.Equal(2, analysis.Notes.Count);
        Assert.Contains("a date or time written as text", analysis.Notes[0].Line, StringComparison.Ordinal);
        Assert.Contains("a float or double written as text", analysis.Notes[1].Line, StringComparison.Ordinal);
    }

    /// <summary>
    /// The bytes themselves (params) are an inline array, the native code's only: a build for the interpreter refuses each
    /// call that gives them (here 7), with the way to native code and stackalloc.
    /// </summary>
    [Fact]
    public void For_the_interpreter_params_bytes_are_refused_as_inline_arrays_at_each_place()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Uart.Open(0, tx: 0, rx: 1, baud: 115200);
            byte h = 72;
            Uart.Write(0, h, 105, 33, 13, 10);
            Uart.Write(0, "ok\r\n"u8);
            Console.WriteLine(Crc8.Sensirion(190, 239));
            Console.WriteLine(Crc8.Maxim(1, 2, 3));
            Console.WriteLine(Rc522.Bcc(1, 2, 4));
            Console.WriteLine(SdCard.Crc7(64, 0, 0, 0, 0));
            """), Targets.Load("pico"), "interpreter");

        Assert.False(analysis.IsSupported);
        var line = IlOffset().Replace(Assert.Single(analysis.Groups).Line, "IL_*");
        Assert.Equal("inline arrays (a collection expression as a span, Span<byte> data = [1, 2, count];, the arguments of a params " +
            "span, Bytes16 and the other buffers of ChipSharp.Hardware, a struct marked [InlineArray]) are the native code's only, and " +
            "this build of the target 'pico' is for the interpreter: 7 places in the top-level statements (IL_*, IL_*, IL_* and 4 " +
            "more). Build the program to native code (--engine native): the interpreter keeps the C# it had. There, use stackalloc " +
            "(Span<byte> data = stackalloc byte[] { 1, 2, count };) or an array.", line);
    }

    [GeneratedRegex("IL_[0-9a-f]{4}")]
    private static partial Regex IlOffset();

    /// <summary>The program in <paramref name="source"/>, with ChipSharp.Components, loaded for the whole-program pass.</summary>
    private static IlAssembly Load(string source) =>
        IlAssembly.Load(CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Test"), "Test.dll",
            [IlAssembly.Load(PicoBuild.ComponentsAssembly)]);
}

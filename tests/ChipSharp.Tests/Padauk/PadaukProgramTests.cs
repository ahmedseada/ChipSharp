using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Padauk;
using ChipSharp.Ir;
using ChipSharp.Isa.Padauk;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Targets;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Padauk;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The own Padauk code generator on C# programs as a build translates them, run in chipsim against .NET's own output:
/// calls and frames (values that live across calls, in frames the overlay shares), structs, fields and their starting
/// values, constant tables read at a worked-out index, spans of them passed on (a generic pointer into program memory),
/// arrays on the stack, strings; the interrupt handler and Main both using the arithmetic helpers, and a function both
/// call; what it refuses, and its assembly read by ChipSharp's own assembler on each core.
/// </summary>
public sealed class PadaukProgramTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>Values that live across calls, in frames the overlay shares; parameters narrowed; structs; longs.</summary>
    private const string Calls = """
        using System;

        int a = 5;
        int r = Twice(a);
        Console.WriteLine(r);
        Console.WriteLine(a);
        Console.WriteLine(Add3(r, a, -7));
        Console.WriteLine(Add3(Twice(1), Twice(2), Twice(3)));
        byte b = 250;
        for (int i = 0; i < 8; i++)
        {
            b = Narrow(b);
            Console.Write(b);
            Console.Write(' ');
        }

        Console.WriteLine();
        var p = new Point { X = 100000, Y = -3 };
        p = Move(p, 12345);
        Console.WriteLine(p.X);
        Console.WriteLine(p.Y);
        long big = Mix(123456789012, 77);
        Console.WriteLine((uint)big);
        Console.WriteLine((uint)(big >> 32));
        Console.WriteLine(Choose(true, 3, 4) + Choose(false, 3, 4) * 10);
        Console.WriteLine(Sum(10));

        static int Add3(int x, int y, int z) => x + y + z;
        static int Twice(int v) { int t = v; t += Add3(v, 1, 2); return t * 2; }
        static byte Narrow(byte value) => (byte)(value + 1);
        static Point Move(Point point, int dx) { point.X += dx; point.Y--; return point; }
        static long Mix(long x, int y) { long m = x * 3; m += Twice(y); return m - y; }
        static int Choose(bool which, int x, int y) => which ? x : y;
        static int Sum(int n) { int s = 0; for (int i = 1; i <= n; i++) { s += Twice(i) - i; } return s; }

        struct Point { public int X; public short Y; }
        """;

    /// <summary>Fields with starting values, constant tables at a worked-out index, spans of them, stack arrays, strings.</summary>
    private const string Data = """
        using System;

        Console.WriteLine(counter);
        counter += 40;
        Console.WriteLine(counter);
        Console.WriteLine(flag);
        int total = 0;
        for (int i = 0; i < Primes.Length; i++)
        {
            total += Primes[i] * Weights[i];
        }

        Console.WriteLine(total);
        Console.WriteLine(Sum(Primes));
        Console.WriteLine(SumWide(Words));
        Span<byte> buffer = stackalloc byte[6];
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = (byte)(i * 7 + 1);
        }

        buffer[2] += buffer[5];
        Console.WriteLine(Sum(buffer));
        var squares = new int[5];
        for (int i = 0; i < squares.Length; i++)
        {
            squares[i] = i * i;
        }

        Console.WriteLine(squares[4] + squares[3]);
        string text = "Padauk!";
        Console.WriteLine(text);
        Console.WriteLine(text.Length);
        Console.WriteLine(text.Length > 5);

        static int Sum(ReadOnlySpan<byte> values) { int s = 0; foreach (var v in values) { s += v; } return s; }
        static int SumWide(ReadOnlySpan<ushort> values) { int s = 0; for (int i = 0; i < values.Length; i++) { s += values[i]; } return s; }

        static partial class Program
        {
            static int counter = 1234;
            static bool flag = true;
            static ReadOnlySpan<byte> Primes => [2, 3, 5, 7, 11, 13, 17, 19, 23, 29];
            static ReadOnlySpan<byte> Weights => [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
            static ReadOnlySpan<ushort> Words => [1000, 2000, 65535, 7];
        }
        """;

    /// <summary>
    /// The console's text as .NET's, on the PFS173: these programs take more than the PFS154's 128 bytes of RAM, as their
    /// structs and spans do, and SDCC's build of each does not fit even the PFS173's 256.
    /// </summary>
    /// <summary>A Main that returns an int (its result through the startup's address), spans filled and copied (memset, memcpy).</summary>
    private const string Spans = """
        using System;

        Span<byte> a = stackalloc byte[5];
        Span<byte> b = stackalloc byte[5];
        a.Fill(7);
        a[1] = 9;
        a.CopyTo(b);
        b[4] = 1;
        int sum = 0;
        foreach (var v in b)
        {
            sum = sum * 3 + v;
        }

        Console.WriteLine(sum);
        a.Clear();
        Console.WriteLine(a[1] + b[1]);
        return sum & 0x7f;
        """;

    [SdccTheory]
    [InlineData("Calls", "pfs173-bare")]
    [InlineData("Data", "pfs173-bare")]
    [InlineData("Spans", "pfs173-bare")]
    public async Task A_program_writes_what_dotnet_writes(string program, string board)
    {
        var source = program switch { "Calls" => Calls, "Data" => Data, _ => Spans };
        var target = Targets.Load(board);
        var module = PadaukOwnBuild.Translate(source, program, target, _scratch);
        var linked = PadaukOwnBuild.Link(module, target, _scratch, program);
        output.WriteLine(linked.ToString());

        // SDCC's build of the same program does not fit the PFS173 (324, 588 and 373 bytes of RAM)
        var sdcc = Record.Exception(() => PadaukOwnBuild.LinkSdcc(
            PadaukOwnBuild.Translate(source, program, target, Path.Combine(_scratch, "sdcc")), target,
            Path.Combine(_scratch, "sdcc"), program));
        Assert.Contains("does not fit", (sdcc?.InnerException ?? sdcc)?.Message + sdcc?.Message, StringComparison.Ordinal);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = linked.Ihx, Milliseconds = 300,
            Console = new PinConsoleOption("PA7", PadaukRuntime.ConsoleOf(target).Baud),
        });

        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile([source], program), program,
            Path.Combine(_scratch, "dotnet"), failing: program == "Spans");
        Assert.True(run.ExitCode == 0, run.ToString());
        // .NET here ends a line with \n, the chips' console with \r\n as .NET on Windows
        Assert.Equal(dotnet.Text.Replace("\n", "\r\n", StringComparison.Ordinal),
            Encoding.UTF8.GetString(run.SerialOf(PinConsole.Name)));
    }

    /// <summary>
    /// The timer event's handler and Main both multiply (the helper __cs_mul32) and both call Scale: the handler saves
    /// the helpers' cells, Scale is two functions with frames of their own, so Main's sums come out as .NET's while the
    /// handler runs every 2 ms.
    /// </summary>
    [SdccFact]
    public void The_interrupt_handler_and_Main_both_use_the_helpers_and_a_function_and_neither_spoils_the_other()
    {
        var target = Targets.Load("pfs173-bare");
        var module = PadaukOwnBuild.Translate("""
            using System;
            using ChipSharp.Hardware;

            Timing.EveryMicroseconds(2000);
            uint x = 1;
            for (int round = 0; round < 6; round++)
            {
                for (int i = 0; i < 40; i++)
                {
                    x = x * 2654435761u + (uint)Scale(i);
                }

                Console.WriteLine(x);
            }

            Timing.Stop();
            Console.WriteLine(ticks > 20 ? "ticked" : "no ticks");

            static partial class Program
            {
                static volatile uint ticks;
                static uint mixed = 7;

                static int Scale(int v) => v * 5 + 3;

                [Interrupt(Event.Timer)]
                static void Tick()
                {
                    mixed = mixed * 1103515245u + (uint)Scale((int)mixed);
                    ticks++;
                }
            }
            """, "Shared", target, _scratch);
        var linked = PadaukOwnBuild.Link(module, target, _scratch, "Shared");
        output.WriteLine(linked.ToString());

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = "pfs173", Image = linked.Ihx, Milliseconds = 600,
            Console = new PinConsoleOption("PA7", PadaukRuntime.ConsoleOf(target).Baud),
        });

        var expected = new StringBuilder();
        uint x = 1;
        for (var round = 0; round < 6; round++)
        {
            for (var i = 0; i < 40; i++)
            {
                x = unchecked((x * 2654435761u) + (uint)((i * 5) + 3));
            }

            expected.Append(x).Append("\r\n");
        }

        expected.Append("ticked\r\n");
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.True(expected.ToString() == Encoding.UTF8.GetString(run.SerialOf(PinConsole.Name)),
            $"expected:\n{expected}\n{run}");
        // the handler saved the helpers' cells, and Scale is there twice, once for each
        Assert.Contains("the helpers' cells, which Main may be using", linked.Assembly, StringComparison.Ordinal);
        Assert.Contains("f_Program_Scale_i:", linked.Assembly, StringComparison.Ordinal);
    }

    [Fact]
    public void Recursion_a_functions_address_and_float_are_refused_naming_backend_sdcc()
    {
        var target = Targets.Load("pfs154-bare");

        var recursive = new TirModule("Recursive");
        var main = recursive.AddFunction("Program.Main", TirType.Void);
        var f = recursive.AddFunction("Program.Down", TirType.Void, ("n", TirType.I8));
        recursive.EntryPoint = main;
        var entry = main.AddBlock("entry");
        entry.Append(new TirCall(f, [entry.Append(new TirConst(TirType.I8, 3))]));
        entry.Append(new TirReturn());
        var body = f.AddBlock("entry");
        body.Append(new TirCall(f, [f.Parameters[0]]));
        body.Append(new TirReturn());
        var error = Assert.Throws<ChipSharpException>(() => new PadaukCodeGenerator().Generate(recursive, target)).Message;
        Assert.Contains("Program.Down may call itself", error, StringComparison.Ordinal);
        Assert.Contains("--backend sdcc", error, StringComparison.Ordinal);

        var addressed = new TirModule("Addressed");
        var main2 = addressed.AddFunction("Program.Main", TirType.Void);
        var g = addressed.AddFunction("Program.G", TirType.Void);
        addressed.EntryPoint = main2;
        var block = main2.AddBlock("entry");
        var address = block.Append(new TirFunctionAddress(g));
        block.Append(new TirCallIndirect(TirType.Void, address, []));
        block.Append(new TirReturn());
        g.AddBlock("entry").Append(new TirReturn());
        error = Assert.Throws<ChipSharpException>(() => new PadaukCodeGenerator().Generate(addressed, target)).Message;
        Assert.Contains("calls through an address", error, StringComparison.Ordinal);
        Assert.Contains("--backend sdcc", error, StringComparison.Ordinal);

        var floats = new TirModule("Floats");
        var main3 = floats.AddFunction("Program.Main", TirType.Void);
        floats.EntryPoint = main3;
        var slot = main3.AddSlot("x", TirType.F32);
        var b3 = main3.AddBlock("entry");
        b3.Append(new TirStore(slot, b3.Append(new TirConst(TirType.F32, 1.5))));
        b3.Append(new TirReturn());
        error = Assert.Throws<ChipSharpException>(() => new PadaukCodeGenerator().Generate(floats, target)).Message;
        Assert.Contains("uses float", error, StringComparison.Ordinal);
        Assert.Contains("--backend sdcc", error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The generated assembly of programs that use every kind of instruction the generator writes, read by ChipSharp's own
    /// assembler (the toolchain padauk's) for the PDK13, PDK14 and PDK15, as by sdaspdk above.
    /// </summary>
    [Fact]
    public void Its_assembly_is_read_by_the_own_assembler_on_each_core()
    {
        foreach (var (board, core) in new[] { ("pms150c-bare", PdkCore.Pdk13), ("pfs154-bare", PdkCore.Pdk14), ("pfs173-bare", PdkCore.Pdk15) })
        {
            var target = Targets.Load(board);
            foreach (var (name, source) in new[] { ("Calls", Calls), ("Data", Data) })
            {
                var module = PadaukOwnBuild.Translate(source, name, target, Path.Combine(_scratch, board));
                var text = new PadaukCodeGenerator().Generate(module, target.WithoutHeap()).Files[0].Content;
                var assembled = new PdkAssembler(core).Assemble(name + ".s", text);
                Assert.NotNull(assembled);
            }
        }
    }
}

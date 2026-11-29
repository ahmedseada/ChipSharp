using ChipSharp.Tests.Backends;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Strings;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The independent check of the corpus run in chipsim (<see cref="BackendConformanceTests"/>' esp32-devkitc and
/// esp32s3-devkitc): a slice of the corpora, the programs of the paths a simulator could get wrong (floats in the FPU,
/// doubles and 64-bit division in software, text of both, try/finally, deep recursion through the register windows,
/// strings, the heap and the collector's scan after the windows' spill, a jump table), built once for each board with
/// the console on UART0 (<see cref="XtensaBuild.QemuSink"/>) and run, the same .elf, in Espressif's QEMU and in chipsim:
/// both print what .NET prints. And the failure paths, which .NET would stop with an exception: an index out of range,
/// a stack that runs out, an exception nothing catches, each stopping at the failure stop in both, after the same text.
/// </summary>
public sealed class XtensaQemuCorpusTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>The slice: by what it runs through.</summary>
    private static readonly string[] Slice =
    [
        "samples/FloatMath", "Structs/Floats",                          // float: the FPU, and its text
        "PrintedText/AlignmentsAndFormats", "samples/MathFunctions",   // double: compiler-rt, the text and Math's functions
        "samples/FactorialLong", "Chips/Longs", "Narrowing/Edges",     // 64 bits: four MULs a product, __udivdi3 and friends
        "Collections/Exceptions", "Collections/Finally",               // exceptions as values, try/finally, throw's text
        "samples/Fibonacci", "StaticFields/Counters",                  // recursion: the windows' overflow and underflow
        "Strings/Methods", "Strings/NotAscii",                         // strings on the heap, UTF-8
        "Collections/Garbage", "GenericClasses/Garbage", "Classes/Survivors", // the collector, after the windows' spill
        "DateTime/Text",                                               // a jump table (jx through a table in DRAM)
    ];

    public static TheoryData<string, string> BoardsAndSlice()
    {
        var data = new TheoryData<string, string>();
        foreach (var board in XtensaBuild.Boards)
        {
            foreach (var name in Slice)
            {
                data.Add(board, name);
            }
        }

        return data;
    }

    [QemuReferenceTheory]
    [MemberData(nameof(BoardsAndSlice))]
    public async Task A_program_of_the_corpus_prints_what_dotnet_prints_in_QEMU_and_in_chipsim_alike(string board, string name)
    {
        var file = name.Replace('/', '_');
        var source = ConformancePrograms.Source(name);
        var dotnet = await HostRun.RunOnDotnetAsync(StringPrograms.ForDotnet(source, file), file, Path.Combine(_scratch, "dotnet"));

        var (qemu, sim) = await RunBothAsync(board, source, file);

        var expected = dotnet.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.True(qemu.ExitCode == 0, $"QEMU: exit code {qemu.ExitCode}\n{qemu.Uart}");
        Assert.Equal(expected, qemu.Uart.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.True(sim.Ended, sim.ToString());
        Assert.Equal(expected, sim.Text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>A failure's program: what it prints first, and the failure's function it stops in.</summary>
    public static TheoryData<string, string> BoardsAndFailures()
    {
        var data = new TheoryData<string, string>();
        foreach (var board in XtensaBuild.Boards)
        {
            foreach (var failure in Failures.Keys)
            {
                data.Add(board, failure);
            }
        }

        return data;
    }

    private static readonly Dictionary<string, (string Source, string Printed, string[] Called)> Failures = new(StringComparer.Ordinal)
    {
        ["index"] = ("""
            using System;
            class Program
            {
                static int[] values = { 1, 2, 3 };
                static int At(int i) => values[i];
                static void Main()
                {
                    Console.WriteLine("before");
                    Console.WriteLine(At(2));
                    Console.WriteLine(At(3));
                    Console.WriteLine("after");
                }
            }
            """, "before\n3\n", ["ChipSharp_Runtime_IndexOutOfRange"]),
        // the stack check of a function that calls itself (LlvmStackChecks): the register windows overflow again and again
        // on the way down, until the stack pointer passes the limit (r * r keeps LLVM from making the calls a loop)
        ["stack"] = ("""
            using System;
            class Program
            {
                static int Down(int n)
                {
                    if (n == 0) return 0;
                    int r = Down(n - 1);
                    return r * r % 7 + n;
                }

                static void Main()
                {
                    Console.WriteLine("before");
                    Console.WriteLine(Down(10));
                    Console.WriteLine(Down(1_000_000_000));
                    Console.WriteLine("after");
                }
            }
            """, "before\n12\n", ["chipsharp_stack_overflow", "ChipSharp_Runtime_StackOverflow"]),
        // the same with an object a frame, and so with the heap below the 16 KB stack: the check stops it before the
        // stack's spills reach the heap
        ["stack with objects"] = ("""
            using System;
            class Node
            {
                public int Value;
                public Node Next;
            }

            class Program
            {
                static int Down(int n, Node next)
                {
                    if (n == 0) return next == null ? 0 : next.Value - 1;
                    var node = new Node { Value = n, Next = next };
                    int r = Down(n - 1, node);
                    return r * r % 7 + node.Value;
                }

                static void Main()
                {
                    Console.WriteLine("before");
                    Console.WriteLine(Down(10, null));
                    Console.WriteLine(Down(1_000_000_000, null));
                    Console.WriteLine("after");
                }
            }
            """, "before\n12\n", ["chipsharp_stack_overflow", "ChipSharp_Runtime_StackOverflow"]),
        ["throw"] = ("""
            using System;
            class Program
            {
                static void Check(int value)
                {
                    if (value > 2) throw new InvalidOperationException("too big: " + value);
                    Console.WriteLine(value);
                }

                static void Main()
                {
                    for (int i = 0; i < 5; i++) Check(i);
                    Console.WriteLine("after");
                }
            }
            """, "0\n1\n2\n", ["ChipSharp_Runtime_Unhandled"]),
    };

    [QemuReferenceTheory]
    [MemberData(nameof(BoardsAndFailures))]
    public async Task A_failure_stops_the_program_at_the_failure_stop_in_QEMU_and_in_chipsim_after_the_same_text(string board,
        string failure)
    {
        var (source, printed, called) = Failures[failure];

        var (qemu, sim) = await RunBothAsync(board, source, failure.Replace(' ', '_'));

        Assert.True(qemu.ExitCode == 3, $"QEMU: exit code {qemu.ExitCode}\n{qemu.Uart}");
        Assert.Equal(printed, qemu.Uart.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Equal(called, sim.Called);
        Assert.Contains("the program hit a breakpoint (BREAK 1, 15)", sim.Simulation.Stopped, StringComparison.Ordinal);
        Assert.Equal(printed, sim.Text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// Builds <paramref name="source"/> for <paramref name="board"/> with the console on UART0 (a heap of
    /// <see cref="XtensaBuild.Heap"/> if it makes objects) and runs the .elf in QEMU and in chipsim.
    /// </summary>
    private async Task<((int ExitCode, string Uart) Qemu, XtensaRun Sim)> RunBothAsync(string board, string source, string file)
    {
        var assembly = CSharpCompiler.Compile(source, file);
        var target = XtensaBuild.WithConsole(board, XtensaBuild.Heap(board), XtensaBuild.QemuLinkFlags);
        var program = XtensaBuild.Build(assembly, file, Path.Combine(_scratch, board), target, XtensaBuild.QemuSink(board));
        var qemu = await Simulators.XtensaProgram.RunQemuAsync(XtensaBuild.Chip(board), program.Elf);
        var sim = XtensaBuild.Run(program, board, 60_000);
        return (qemu, sim);
    }
}

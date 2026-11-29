using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The failure paths of the Xtensa boards, which .NET would stop with an exception and which the corpus, all of whose
/// programs end, does not take (the corpus itself runs in chipsim and in Espressif's QEMU in the backend suite,
/// <see cref="Backends.BackendConformanceTests"/>): an index out of range, a stack that runs out (the register windows
/// overflowing on the way down until the stack check stops it, with and without objects on the heap below the stack),
/// an exception nothing catches. Each program is built once for each board with the tests' console on UART0
/// (<see cref="XtensaBuild.QemuSink"/>), and the same .elf stops at the failure stop (chipsharp_halt_failure's BREAK)
/// in QEMU and in chipsim, after the same text, chipsim having seen the failure's own function called.
/// </summary>
public sealed class XtensaFailureTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// Each failure's program, what it prints first, what a runtime with a console then says (.NET's words, on standard
    /// error), and the failure's functions chipsim sees it call first.
    /// </summary>
    private static readonly Dictionary<string, (string Source, string Printed, string Message, string[] Called)> Failures =
        new(StringComparer.Ordinal)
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
            """, "before\n3\n", "Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array.",
            ["ChipSharp_Runtime_IndexOutOfRange"]),
        // the stack check of a function that calls itself (LlvmStackChecks): the register windows overflow again and again
        // on the way down, until the stack pointer passes the limit (r * r keeps LLVM from making the calls a loop); with
        // no heap the stack has the DRAM the variables leave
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
            """, "before\n12\n", "Stack overflow.", ["chipsharp_stack_overflow", "ChipSharp_Runtime_StackOverflow"]),
        // the same with an object a frame, and so with the heap right below the 16 KB stack: the check stops it before
        // the windows' spills reach the heap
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
            """, "before\n12\n", "Stack overflow.", ["chipsharp_stack_overflow", "ChipSharp_Runtime_StackOverflow"]),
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
            """, "0\n1\n2\n", "Unhandled exception. System.InvalidOperationException: too big: 3", ["ChipSharp_Runtime_Unhandled"]),
    };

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

    [QemuTheory]
    [MemberData(nameof(BoardsAndFailures))]
    public async Task A_failure_stops_the_program_at_the_failure_stop_in_QEMU_and_in_chipsim_after_the_same_text(string board,
        string failure)
    {
        var (source, printed, message, called) = Failures[failure];
        var file = failure.Replace(' ', '_');
        // the runtime's console (the ESP32's, which says what failed), or the tests' on UART0
        var own = XtensaBuild.RuntimeHasConsole(board);
        var target = own
            ? XtensaBuild.WithConsole(board)
            : XtensaBuild.WithConsole(board, XtensaBuild.Heap(board), XtensaBuild.QemuLinkFlags);
        var program = XtensaBuild.Build(CSharpCompiler.Compile(source, file), file, Path.Combine(_scratch, board), target,
            own ? null : XtensaBuild.QemuSink(board));

        var qemu = await XtensaQemu.RunAsync(XtensaQemu.OptionsFor(QemuMachine.Get(XtensaBuild.Chip(board)), program.Elf) with
        {
            Milliseconds = 60_000,
        });
        var sim = XtensaBuild.Run(program, board, 60_000);

        Assert.True(qemu.Stop == QemuStop.Failed, qemu.ToString());
        Assert.Equal(called, sim.Called.Take(called.Length));
        Assert.Contains("the program hit a breakpoint (BREAK 1, 15)", sim.Simulation.Stopped, StringComparison.Ordinal);
        foreach (var text in (string[])[qemu.Text, sim.Text])
        {
            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            if (own)
            {
                Assert.StartsWith(printed + message, lines, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(printed, lines);
            }
        }
    }
}

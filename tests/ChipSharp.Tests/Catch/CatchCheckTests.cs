using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Ir;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Catch;

/// <summary>
/// What the whole-program pass and the translation make of a catch: a program with one is translated with handler frames
/// (the runtime's chipsharp_try_enter, volatile slots, the catch runtime's files), a program without one exactly as
/// before; a chip without a heap refuses a catch, saying it needs one; the interpreter's bytecode still says a catch
/// arrives later.
/// </summary>
public sealed class CatchCheckTests
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private const string Catching = """
        using System;

        class Program
        {
            static int[] Values = new int[3];

            static void Main()
            {
                var count = 0;
                for (var i = 0; i < 5; i++)
                {
                    try
                    {
                        count++;
                        Values[i] = i;
                    }
                    catch (IndexOutOfRangeException)
                    {
                        Console.WriteLine(count);
                    }
                }
            }
        }
        """;

    /// <summary>The boards without a heap: the AVRs, the CH32V003 and the SDCC chips.</summary>
    public static TheoryData<string> WithoutHeap => new() { "uno", "nano", "promicro", "digispark", "ch32v003-evt",
        "pfs154-bare", "stm8s103-board" };

    [Fact]
    public void A_program_with_a_catch_gets_frames_volatile_slots_and_the_catch_runtime()
    {
        var module = IlToTir.Lower(WholeProgramPass.Analyze(Load(Catching)));
        var main = Assert.Single(module.Functions, function => function.Name == "Program.Main");
        var text = TirPrinter.Print(module);

        Assert.True(module.CatchesExceptions);
        Assert.Contains(module.Functions, function => function is { Name: "chipsharp_try_enter", ReturnsTwice: true });
        Assert.Contains("external function i32 chipsharp_try_enter(ptr %frame, ref %catches) returns_twice", text);
        Assert.Contains(main.Slots, slot => slot is { Name: "frame0", Type: TirArrayType { Count: 34 } });
        Assert.Contains(main.Slots, slot => slot.IsVolatile); // count, which the try block writes
        Assert.Contains(module.Functions, function => function.ExportName == ProgramFunctions.FailureExceptionSymbol);

        var host = Shipped.Load("host");
        Assert.Contains(new LlvmCodeGenerator().Generate(module, host).Files, file => file.FileName == CatchRuntime.SourceFileName);
        Assert.Contains(new CCodeGenerator().Generate(module, Shipped.Load("host-c")).Files,
            file => file.FileName == CatchRuntime.HeaderFileName);
    }

    /// <summary>
    /// A program without a catch (try/finally, using, foreach and throw included) is translated as it always was: no
    /// frame, no volatile slot, nothing of the catch runtime, a throw that stops the program.
    /// </summary>
    [Fact]
    public void A_program_without_a_catch_is_translated_as_before()
    {
        var module = IlToTir.Lower(WholeProgramPass.Analyze(Load("""
            using System;
            using System.Collections.Generic;

            class Program
            {
                static void Main()
                {
                    var list = new List<int> { 1, 2 };
                    try
                    {
                        foreach (var x in list)
                        {
                            Console.WriteLine(x);
                        }
                    }
                    finally
                    {
                        Console.WriteLine("done");
                    }

                    throw new InvalidOperationException("stop");
                }
            }
            """)));

        Assert.False(module.CatchesExceptions);
        Assert.DoesNotContain(module.Functions, function => function.ReturnsTwice || function.Name.StartsWith("chipsharp_", StringComparison.Ordinal));
        Assert.DoesNotContain(module.Functions.SelectMany(function => function.Slots), slot => slot.IsVolatile);
        Assert.Contains(module.Functions, function => function.Name == "ChipSharp.Library.Exceptions.Thrown.Unhandled");
        Assert.DoesNotContain(new LlvmCodeGenerator().Generate(module, Shipped.Load("host")).Files,
            file => file.FileName.StartsWith("chipsharp_catch", StringComparison.Ordinal));
    }

    /// <summary>
    /// A board without a heap refuses a catch where its try starts, saying it needs a heap, and says nothing of what
    /// catching would bring with it there (the throw on to the next frame, the exceptions' classes).
    /// </summary>
    [Theory]
    [MemberData(nameof(WithoutHeap))]
    public void A_board_without_a_heap_refuses_a_catch_saying_it_needs_one(string board)
    {
        var analysis = WholeProgramPass.Check(Load(Catching), Shipped.Load(board));

        Assert.False(analysis.Catches);
        var problem = Assert.Single(analysis.Problems, problem => problem.Line.Contains("catching exceptions", StringComparison.Ordinal));
        Assert.Contains($"catching exceptions (try/catch) needs a heap, and the target '{board}'", problem.Line);
        Assert.Contains("Report failures through return values instead", problem.Line);
        Assert.DoesNotContain(analysis.Problems, problem => problem.Line.Contains("throw", StringComparison.Ordinal)
            || problem.Line.Contains("Exception", StringComparison.Ordinal));
    }

    /// <summary>The interpreter (host-vm, and a chip built with --engine interpreter) says what it always said: a catch arrives later.</summary>
    [Theory]
    [InlineData("host-vm", null)]
    [InlineData("pico", "interpreter")]
    [InlineData("host-bytecode", null)]
    public void The_interpreter_still_says_a_catch_arrives_later(string target, string? engine)
    {
        var analysis = WholeProgramPass.Check(Load(Catching), Shipped.Load(target), engine);

        Assert.False(analysis.Catches);
        Assert.Contains(analysis.Problems, problem => problem.Unsupported == Unsupported.TryCatch);
    }

    /// <summary>
    /// An interrupt handler runs with the frames of the code it stopped put aside (chipsharp_catch_isolate and _restore),
    /// so that an exception in it never goes back into that code.
    /// </summary>
    [Fact]
    public void An_interrupt_handler_runs_with_the_frames_put_aside()
    {
        var assembly = IlAssembly.Load(CSharpCompiler.Compile([Catching.Replace("static void Main()", """
            [ChipSharp.Hardware.Interrupt(ChipSharp.Hardware.Event.Timer)]
            static void Tick() => Console.WriteLine("tick");

            static void Main()
            """, StringComparison.Ordinal)], [Pico.PicoBuild.HardwareAssembly], "Test"), "Test.dll");
        var module = IlToTir.Lower(WholeProgramPass.Analyze(assembly, Shipped.Load("pico")));

        var entry = Assert.Single(module.Functions, function => function.Name == ProgramFunctions.InterruptEntryName("timer"));
        var calls = entry.Blocks.SelectMany(block => block.Instructions).OfType<TirCall>().Select(call => call.Callee.Name).ToList();
        Assert.Equal("chipsharp_catch_isolate", calls[^3]);
        Assert.Equal("Program.Tick", calls[^2]);
        Assert.Equal("chipsharp_catch_restore", calls[^1]);
    }

    private static IlAssembly Load(string source) => IlAssembly.Load(CSharpCompiler.Compile(source), "Test.dll");
}

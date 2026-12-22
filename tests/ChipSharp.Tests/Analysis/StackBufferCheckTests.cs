using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Lowering;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// chipsharp check and the stack-buffers wave (2026-12-22): collection expressions into spans, params spans, [InlineArray]
/// structs and ChipSharp.Hardware's buffers pass on the native targets and without one; a build for the interpreter
/// (host-vm, or --engine interpreter), which keeps the C# it had, refuses them as the native code's only, one problem per
/// local, parameter or return type and helper call, in one line; a span of strings on a chip without a heap is refused as
/// spans of references are; a spread is a runtime-size array, on the heap.
/// </summary>
public sealed class StackBufferCheckTests
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The words of the interpreter's refusal for <paramref name="target"/>, before its places.</summary>
    private static string Interpreted(string target) =>
        "inline arrays (a collection expression as a span, Span<byte> data = [1, 2, count];, the arguments of a params span, " +
        "Bytes16 and the other buffers of ChipSharp.Hardware, a struct marked [InlineArray]) are the native code's only, and " +
        $"this build of the target '{target}' is for the interpreter";

    /// <summary>The hint of the interpreter's refusal.</summary>
    private const string InterpretedHint = "Build the program to native code (--engine native): the interpreter keeps the C# " +
        "it had. There, use stackalloc (Span<byte> data = stackalloc byte[] { 1, 2, count };) or an array.";

    [Theory]
    [InlineData("Spans")]
    [InlineData("InlineArrays")]
    [InlineData("Buffers")]
    [InlineData("Mixed")]
    [InlineData("Payloads")]
    [InlineData("Tables")]
    public void The_programs_pass_without_a_target_and_on_native_targets(string name)
    {
        var assembly = Load(StackBufferPrograms.OnThePc[name].Source, name);

        Assert.True(WholeProgramPass.Check(assembly).IsSupported);
        foreach (var target in (string[])["host", "host-c", "pico", "uno"])
        {
            if (name == "InlineArrays" && target == "uno")
            {
                continue;                                     // its doubles: the Uno's are 32 bits (FloatCheckTests)
            }

            var analysis = WholeProgramPass.Check(assembly, Targets.Load(target));
            Assert.True(analysis.IsSupported, $"{name} on {target}: {analysis.Summary}");
        }
    }

    [Theory]
    [InlineData("host-vm", null)]
    [InlineData("pico", "interpreter")]
    [InlineData("host", "interpreter")]
    public void A_build_for_the_interpreter_refuses_the_inline_arrays_in_one_line_at_each_place(string target, string? engine)
    {
        var analysis = WholeProgramPass.Check(Load(StackBufferPrograms.Mixed, "Mixed"), Targets.Load(target), engine);

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups).Line;
        Assert.StartsWith(Interpreted(target) + ": ", line, StringComparison.Ordinal);
        Assert.EndsWith(InterpretedHint, line, StringComparison.Ordinal);
        Assert.Equal(42, analysis.Problems.Count);                // the wave's probe p6 on host-vm: 42 places
        // one problem per local, parameter (or return type) and helper call
        var problems = analysis.Problems.Select(problem => problem.Line).ToList();
        Assert.Contains(problems, problem => problem.Contains(", local variable V_", StringComparison.Ordinal)
            && problem.Contains("(ChipSharp.Hardware.Bytes8)", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("Program.Fill(ref ChipSharp.Hardware.Bytes8, byte), parameter 'b'",
            StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains(" at IL_", StringComparison.Ordinal)
            && problem.Contains("(call)", StringComparison.Ordinal));
        // the same program, native, passes
        Assert.True(WholeProgramPass.Check(Load(StackBufferPrograms.Mixed, "Mixed"), Targets.Load(target), "native").IsSupported);
    }

    [Fact]
    public void The_interpreter_takes_a_stackalloc_and_a_params_array_as_before()
    {
        // what the interpreter's C# had: stackalloc with an initializer, Console.WriteLine's params object[]; a constant
        // table as a ReadOnlySpan (read-only data, no inline array)
        var analysis = WholeProgramPass.Check(Load("""
            using System;

            static class Program
            {
                static byte Seed = 77;

                static int Sum(ReadOnlySpan<byte> s) { int t = 0; foreach (var b in s) t += b; return t; }

                static void Main()
                {
                    byte count = Seed;
                    Span<byte> data = stackalloc byte[] { 1, 2, count };
                    Console.WriteLine(Sum(data));
                    Console.WriteLine("{0} {1} {2} {3}", 1, count, 3, 4);
                    ReadOnlySpan<byte> table = [1, 2, 3];
                    Console.WriteLine(Sum(table));
                }
            }
            """, "Stackalloc"), Targets.Load("host-vm"));

        Assert.True(analysis.IsSupported, analysis.Summary);
    }

    [Fact]
    public void A_span_of_strings_on_a_chip_without_a_heap_is_refused_as_spans_of_references_are()
    {
        var analysis = WholeProgramPass.Check(Load("""
            using System;

            static class Program
            {
                static void Main()
                {
                    ReadOnlySpan<string> names = ["ab", "cde"];
                    Console.WriteLine(names[1]);
                }
            }
            """, "Strings"), Targets.Load("uno"));

        Assert.False(analysis.IsSupported);
        var line = Assert.Single(analysis.Groups, group => group.Line.StartsWith("spans of strings", StringComparison.Ordinal)).Line;
        Assert.StartsWith("spans of strings, objects or arrays need a heap, and the target 'uno' (2 KB RAM) has no heap: ", line,
            StringComparison.Ordinal);
        Assert.EndsWith("Use spans of numbers, bools, structs or enums.", line, StringComparison.Ordinal);
    }

    [Fact]
    public void A_spread_is_an_array_made_when_the_program_runs_so_a_chip_without_a_heap_refuses_it()
    {
        var assembly = Load(StackBufferPrograms.ByValueAndSpread, "Spread");

        var uno = WholeProgramPass.Check(assembly, Targets.Load("uno"));
        var pico = WholeProgramPass.Check(assembly, Targets.Load("pico"));

        Assert.False(uno.IsSupported);
        Assert.Contains("heap", uno.Summary, StringComparison.Ordinal);
        Assert.True(pico.IsSupported, pico.Summary);
    }

    private static ChipSharp.Frontend.Il.IlAssembly Load(string source, string name) =>
        ChipSharp.Frontend.Il.IlAssembly.Load(StackBufferPrograms.Compile(source, name), name + ".dll");
}

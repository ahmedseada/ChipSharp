using ChipSharp.Abstractions;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Analysis;

/// <summary>
/// The note of floats on a target that keeps SDCC's own float routines (<c>"c": { "floatRoutines": "sdcc" }</c>),
/// which are not IEEE 754's: <c>chipsharp check</c> (and build) says so for each of the program's methods that computes
/// with floats, and how to get .NET's results. With the default, ChipSharp's IEEE 754 routines, there is none, nor for
/// a program without floats.
/// </summary>
public sealed class FloatNoteTests : IDisposable
{
    private const string Floats = """
        using System;

        static class Program
        {
            static float Half(float x) => x / 2;

            static void Main()
            {
                Console.WriteLine((int)Half(Environment.TickCount * 1.5f));
            }
        }
        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetLoader Targets => new(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("stm8-sdcc-floats", """{ "name": "stm8-sdcc-floats", "inherits": "stm8s103-board", "c": { "floatRoutines": "sdcc" } }""")));

    [Fact]
    public void A_target_that_keeps_SDCCs_float_routines_gets_a_note_for_each_method_that_computes_with_floats()
    {
        var analysis = Check(Floats, Targets.Load("stm8-sdcc-floats"));

        Assert.True(analysis.IsSupported, analysis.Summary);
        var group = Assert.Single(analysis.NoteGroups);
        Assert.Equal("float arithmetic", group.Api);
        Assert.Equal(["Program.Main()", "Program.Half(float)"], group.Notes.Select(note => CSharpNames.Method(note.Method)));
        Assert.StartsWith("floats on target 'stm8-sdcc-floats' are computed by SDCC's own routines (its " +
            "\"c.floatRoutines\" is \"sdcc\"), which are not IEEE 754's as .NET's are: they do not round to nearest, " +
            "make subnormal numbers 0 and lose NaN and infinity, so a result can differ from .NET's in its last bits, and " +
            "a NaN come out as a number: 2 places in ", group.Line, StringComparison.Ordinal);
        Assert.EndsWith(" Leave out \"floatRoutines\" (ChipSharp's IEEE 754 routines, the default, which take more " +
            "flash in a program that uses few operations) to get .NET's results.", group.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void With_ChipSharps_IEEE_routines_or_without_floats_there_is_no_note()
    {
        Assert.Empty(Check(Floats, Targets.Load("stm8s103-board")).Notes);
        Assert.Empty(Check(Floats, Targets.Load("pfs154-bare")).Notes);
        Assert.Empty(Check("""
            using System;

            static class Program
            {
                static void Main() => Console.WriteLine(Environment.TickCount / 3);
            }
            """, Targets.Load("stm8-sdcc-floats")).Notes);
    }

    private static AnalysisResult Check(string source, TargetDescription target) =>
        WholeProgramPass.Check(IlAssembly.Load(CSharpCompiler.Compile(source, "Floats"), "Floats.dll"), target);
}

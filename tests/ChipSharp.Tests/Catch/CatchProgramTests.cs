using ChipSharp.Frontend.Analysis;
using ChipSharp.Targets;
using ChipSharp.Tests.Collections;
using ChipSharp.Tests.Heap;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Catch;

/// <summary>
/// The programs of <see cref="CatchPrograms"/>, checked by the whole-program pass, compiled by ChipSharp for the PC and
/// run: each must print what the same assembly prints on .NET, compiled in Release and in Debug, through the llvm code
/// generator and through the C one (host-c); the exceptions live and die through many collections of a small heap, with
/// the heap verifier on; and an exception no catch takes stops the program with what it always printed.
/// </summary>
public sealed class CatchProgramTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TargetLoader Shipped = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    public static TheoryData<string, bool> ProgramsInReleaseAndDebug => CatchPrograms.InReleaseAndDebug();

    public static TheoryData<string> Programs => CatchPrograms.Names();

    public static TheoryData<string> Uncaught => CatchPrograms.UncaughtNames();

    [HostTheory]
    [MemberData(nameof(ProgramsInReleaseAndDebug))]
    public async Task Each_program_prints_what_dotnet_prints(string name, bool debug)
    {
        var source = CatchPrograms.Source(name);
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet"));
        var module = Lowered.Lower(WholeProgramPass.Analyze(CatchPrograms.Compile(source, name, debug)));

        var chipSharp = await HostRun.BuildAndRunAsync(module, Path.Combine(_scratch, "chipsharp"));

        Assert.True(module.CatchesExceptions);
        Assert.NotEmpty(dotnet.Output);
        Assert.Equal(dotnet.Text, chipSharp.Text);
        Assert.Equal((0, ""), (chipSharp.ExitCode, chipSharp.Errors));
    }

    /// <summary>The same through the C code generator (host-c): the frames' setjmp-like call, volatile locals and all, in C.</summary>
    [HostTheory]
    [MemberData(nameof(Programs))]
    public async Task Each_program_prints_what_dotnet_prints_through_C(string name)
    {
        var source = CatchPrograms.Source(name);
        var hostC = Shipped.Load("host-c");
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name, Path.Combine(_scratch, "dotnet"));
        var module = Lowered.Lower(WholeProgramPass.Analyze(CatchPrograms.Compile(source, name, debug: false), hostC));

        var chipSharp = await HostRun.BuildAndRunAsync(module, Path.Combine(_scratch, "chipsharp"), hostC);

        Assert.Equal(dotnet.Text, chipSharp.Text);
        Assert.Equal((0, ""), (chipSharp.ExitCode, chipSharp.Errors));
    }

    /// <summary>
    /// In a 16 KB heap the garbage program's thousands of exceptions, messages and arrays need many collections, with
    /// the heap verifier checking the whole heap before and after each: what the unwound frames held is garbage, what
    /// the catches keep stays.
    /// </summary>
    [HostTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exceptions_live_and_die_through_many_collections_in_a_small_heap(bool debug)
    {
        var host = HeapRun.Targets(Path.Combine(_scratch, "targets"), "16K").Load("host-16K");
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(CatchPrograms.Garbage, "Garbage"), "Garbage",
            Path.Combine(_scratch, "dotnet"));
        var module = Lowered.Lower(WholeProgramPass.Analyze(CatchPrograms.Compile(CatchPrograms.Garbage, "Garbage", debug), host));

        var result = await HeapRun.OnHostAsync(module, Path.Combine(_scratch, "host"), host, verifyHeap: true);
        output.WriteLine($"PC, 16 KB heap: {result.Time.TotalMilliseconds:0} ms\n{result}");

        Assert.True(result.ExitCode == 0, result.ToString());
        Assert.Equal(dotnet.Text, result.Raw);
    }

    /// <summary>
    /// An exception no catch takes (another type, a failure of the runtime, one thrown in a catch, one a filter says no
    /// to) stops the program as it does in a program without a catch: what came before, then on standard error .NET's
    /// words up to the stack trace, exit code 1, and no finally run (.NET 10 runs them after it prints).
    /// </summary>
    [HostTheory]
    [MemberData(nameof(Uncaught))]
    public async Task An_exception_no_catch_takes_stops_the_program_as_without_a_catch(string name)
    {
        var source = CatchPrograms.Uncaught.Single(program => program.Name == name).Source;
        var dotnet = await HostRun.RunOnDotnetAsync(CSharpCompiler.Compile(source, name), name,
            Path.Combine(_scratch, "dotnet"), failing: true);
        var module = Lowered.Lower(WholeProgramPass.Analyze(CatchPrograms.Compile(source, name, debug: false)));

        var chipSharp = await HostRun.BuildAndRunAsync(module, Path.Combine(_scratch, "chipsharp"));

        Assert.StartsWith("start\r\n", dotnet.Text, StringComparison.Ordinal);
        Assert.Equal((1, "start\r\n", CollectionProgramTests.WithoutStackTrace(dotnet.Errors)),
            (chipSharp.ExitCode, chipSharp.Text, chipSharp.Errors));
    }
}

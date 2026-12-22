using ChipSharp.Tests.Host;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Lowering;

/// <summary>
/// The stack-buffers wave's programs (<see cref="StackBufferPrograms"/>) on the PC, through both native code generators
/// (host: llvm; host-c: C), as chipsharp build builds them: each prints what .NET prints. The objects' program keeps its
/// strings through the collector with the heap checked after each collection (--verify-heap); an inline array's Equals
/// stops the program with .NET's NotSupportedException, as .NET does. The chips' runs are StackBufferConformanceTests'.
/// </summary>
public sealed class StackBufferProgramTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    public static TheoryData<string, string> ProgramsOnThePc()
    {
        var data = new TheoryData<string, string>();
        foreach (var target in (string[])["host", "host-c"])
        {
            foreach (var name in StackBufferPrograms.OnThePc.Keys)
            {
                data.Add(target, name);
            }
        }

        return data;
    }

    [HostTheory]
    [MemberData(nameof(ProgramsOnThePc))]
    public async Task Each_program_prints_on_the_PC_what_dotnet_prints(string target, string name)
    {
        var (source, printed) = StackBufferPrograms.OnThePc[name];
        var folder = Path.Combine(_scratch, name);
        var dotnet = await StackBufferPrograms.RunOnDotnetAsync(source, name, Path.Combine(folder, "dotnet"));

        var result = StackBufferPrograms.Build(source, name, target, folder, verifyHeap: name == "Objects");
        var run = await HostRun.RunAsync(result.OutputPath, [], folder);

        Assert.Equal(printed, dotnet.Text);
        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(dotnet.Text, run.Text);
    }

    [HostTheory]
    [InlineData("host")]
    [InlineData("host-c")]
    public async Task Equals_on_an_inline_array_stops_the_program_with_dotnets_NotSupportedException(string target)
    {
        // a boxed inline array's Equals (and GetHashCode, and a record struct's == over one) throw on .NET; ChipSharp stops
        // the program there with .NET's words, through its failure stop (not an exception a catch takes)
        const string Source = """
            using System;
            using System.Runtime.CompilerServices;

            [InlineArray(4)]
            struct Buf4 { private byte _e0; }

            static class Program
            {
                static void Main()
                {
                    Buf4 a = default; a[1] = 2;
                    Buf4 b = default; b[1] = 3;
                    object o = a;
                    Console.WriteLine("before");
                    Console.WriteLine(o.Equals(b));
                    Console.WriteLine("after");
                }
            }
            """;
        var folder = Path.Combine(_scratch, "Equals-" + target);

        var result = StackBufferPrograms.Build(Source, "Equals", target, folder);
        var run = await HostRun.RunAsync(result.OutputPath, [], folder);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("before\r\n", run.Text);
        Assert.Equal("Unhandled exception. System.NotSupportedException: Calling built-in Equals() or GetHashCode() on type " +
            "marked as InlineArray is invalid.\r\n", run.Errors);
    }
}

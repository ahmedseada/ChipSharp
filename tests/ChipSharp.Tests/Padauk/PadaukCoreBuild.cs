using System.Collections.Concurrent;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Build;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// Programs for the Padauk boards as the cores' tests build them: C# built as a build does (the whole-program pass, the c
/// code generator, the runtime, SDCC), and the examples (examples/padauk-*) as their README says (dotnet build, then
/// chipsharp build -t &lt;board&gt;).
/// </summary>
internal static class PadaukCoreBuild
{
    /// <summary>The examples' .dll files, built once each in the run, in a folder deleted when the run ends.</summary>
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Dlls = new(StringComparer.Ordinal);

    private static readonly Lazy<string> DllFolder = new(() =>
    {
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "padauk-cores-examples-" + Guid.NewGuid().ToString("N"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Scratch.Delete(folder);
        return folder;
    });

    /// <summary>C# with ChipSharp.Hardware compiled into &lt;name&gt;.dll in <paramref name="folder"/>.</summary>
    public static string Compile(string source, string name, string folder)
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        return dll;
    }

    /// <summary>
    /// C# for <paramref name="target"/> as a build does, in <paramref name="scratch"/>: the .ihx, and the words its image
    /// fills (by word address).
    /// </summary>
    public static (string Ihx, IReadOnlyDictionary<int, int> Words) Build(string source, string name, TargetDescription target,
        string scratch)
    {
        var folder = Path.Combine(scratch, target.Name, name);
        var module = ChipSharpBuilder.Translate(Compile(source, name, folder), target);
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var runtime = new PadaukRuntime();
        var binary = new SdccToolchain(new SdccToolchainOptions
        {
            OutputFolder = Path.Combine(folder, "sdcc"),
            ProgramName = name,
            CacheFolder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-cache"),
        }).Build(new GeneratedCode(
        [
            .. new CCodeGenerator().Generate(module, linked).Files, .. runtime.Startup(linked).Files,
            .. runtime.InterruptEntry(linked).Files,
        ]), linked);
        var bytes = IntelHexFile.Read(binary.Path).Blocks
            .SelectMany(block => block.Data.Select((value, i) => (Address: (int)block.Address + i, Value: value)))
            .ToDictionary(b => b.Address, b => b.Value);
        return (binary.Path, bytes.Keys.Where(address => address % 2 == 0).ToDictionary(address => address / 2,
            address => bytes[address] | bytes.GetValueOrDefault(address + 1) << 8));
    }

    /// <summary>The .dll of examples/<paramref name="example"/>, built with dotnet build once in the run.</summary>
    public static Task<string> ExampleDll(string example) =>
        Dlls.GetOrAdd(example, name => new(() =>
            ExampleProjects.DotnetBuildAsync(ExampleProjects.Project(name), Path.Combine(DllFolder.Value, name)))).Value;

    /// <summary>
    /// examples/<paramref name="example"/> built for <paramref name="board"/> as its README says, into
    /// <paramref name="scratch"/>: the .hex and the memory report's line. <paramref name="backend"/>: the back end
    /// (--backend own or sdcc); null for the board's own default.
    /// </summary>
    public static async Task<(string Hex, string Report)> Example(string example, string board, string scratch,
        string? backend = null)
    {
        string[] chosen = backend is null ? [] : ["--backend", backend];
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync(["build", await ExampleDll(example), "-t", board, "-o",
            Path.Combine(scratch, board, backend ?? "", example), .. chosen]);
        Assert.True(exitCode == 0, $"{example} on {board}: {error}");
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        return (lines[0], lines[1]);
    }
}

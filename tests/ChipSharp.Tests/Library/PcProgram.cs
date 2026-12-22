using System.Diagnostics;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Frontend.Analysis;
using ChipSharp.Frontend.Il;
using ChipSharp.Tests.Host;
using ChipSharp.Tests.Lowering;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Library;

/// <summary>A PC program built for the computer the tests run on (see <see cref="PcFactAttribute"/>), and its runs.</summary>
internal static class PcProgram
{
    /// <summary>What a run printed (lines ending in LF on either system), its exit code and its messages.</summary>
    public sealed record Run(int ExitCode, string Output, string Error);

    /// <summary>The program of <paramref name="source"/> built for <paramref name="target"/> under <paramref name="scratch"/>: its path.</summary>
    public static string Build(string source, string name, TargetDescription target, string scratch)
    {
        var bytes = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name);
        var analysis = WholeProgramPass.Check(IlAssembly.Load(bytes, name + ".dll"), target);
        Assert.True(analysis.IsSupported, analysis.Summary);
        var module = Lowered.Lower(analysis.ToProgram());
        ICodeGenerator generator = target.Backend == "c" ? new ChipSharp.Backend.C.CCodeGenerator() : new LlvmCodeGenerator();
        var code = new GeneratedCode([.. generator.Generate(module, target).Files, .. PcFactAttribute.Runtime(target).Startup(target).Files]);
        var folder = Path.Combine(scratch, name + "-" + target.Name);
        return new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder }).Build(code, target).Path;
    }

    /// <summary>
    /// Runs the program in <paramref name="folder"/> with these environment variables set, those with a null value taken away;
    /// a run of more than a minute fails.
    /// </summary>
    public static async Task<Run> RunAsync(string program, string folder, params (string Name, string? Value)[] environment)
    {
        var start = new ProcessStartInfo(ProgramStore.Runnable(program))
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var (name, value) in environment)
        {
            start.Environment.Remove(name);
            if (value is not null)
            {
                start.Environment[name] = value;
            }
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"'{program}' did not start.");
        using var output = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{program}' still ran after a minute: no end step for a program that loops?");
        }

        await copy;
        return new Run(process.ExitCode, Encoding.UTF8.GetString(output.ToArray()).ReplaceLineEndings("\n"),
            (await errors).ReplaceLineEndings("\n"));
    }
}

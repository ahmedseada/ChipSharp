using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Vm;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Vm;

/// <summary>
/// Builds hand-assembled bytecode (<see cref="VmAssembler"/>) for the PC as an interpreter build does (the "vm" code
/// generator's files: the VM, the glue, with the windows-x64 runtime, linked by clang for host-vm) and runs it.
/// </summary>
internal static class VmHost
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The program's output (standard output, then standard error) and exit code.</summary>
    public static (string Output, string Error, int ExitCode) BuildAndRun(VmProgram program, string folder,
        bool heap = false, params (string Key, string Value)[] settings)
    {
        var target = Targets.Load("host-vm");
        if (!heap)
        {
            target = target.WithoutHeap();
        }

        foreach (var (key, value) in settings)
        {
            var parts = key.Split('.');
            var node = target.Settings;
            foreach (var part in parts[..^1])
            {
                if (node[part] is not System.Text.Json.Nodes.JsonObject next)
                {
                    next = new System.Text.Json.Nodes.JsonObject();
                    node[part] = next;
                }

                node = next;
            }

            node[parts[^1]] = value;
        }

        IArchRuntime runtime = new WindowsX64Runtime();
        var code = VmCodeGenerator.Generate(program, target);
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = program.Name })
            .Build(new GeneratedCode([.. code.Files, .. runtime.Startup(target).Files]), target);
        return Run(binary.Path);
    }

    public static (string Output, string Error, int ExitCode) Run(string program)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill();
            Assert.Fail($"{program} did not finish within 60 seconds.");
        }

        return (output.Result, error.Result, process.ExitCode);
    }
}

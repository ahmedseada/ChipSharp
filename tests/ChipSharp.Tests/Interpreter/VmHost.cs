using System.Diagnostics;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Vm;
using ChipSharp.Runtime.Windows;
using ChipSharp.Targets;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Interpreter;

/// <summary>
/// Builds hand-assembled bytecode (<see cref="VmAssembler"/>) for the PC as an interpreter build does (the "vm" code
/// generator's files: the VM, the glue, with the windows-x64 runtime, linked by clang for host-vm) and runs it.
/// </summary>
internal static class VmHost
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    /// <summary>The program's output (standard output, then standard error) and exit code.</summary>
    public static (string Output, string Error, int ExitCode) BuildAndRun(VmProgram program, string folder,
        bool heap = false, params (string Key, string Value)[] settings) =>
        BuildAndRun(program, folder, null, heap, settings);

    /// <summary>
    /// The same, with the image broken by <paramref name="breakImage"/> in the C the glue writes (after the glue's own
    /// checks of it), to see what the VM does with it.
    /// </summary>
    public static (string Output, string Error, int ExitCode) BuildAndRun(VmProgram program, string folder,
        Action<byte[]>? breakImage, bool heap = false, params (string Key, string Value)[] settings)
    {
        var (files, target) = Files(program, heap, settings);
        if (breakImage is not null)
        {
            var image = (byte[])program.Image.Clone();
            breakImage(image);
            files = [.. files.Select(file => file.FileName == VmGlue.ImageFileName
                ? file with { Content = WithImage(file.Content, image) }
                : file)];
        }

        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = program.Name })
            .Build(new GeneratedCode(files), target);
        return Run(binary.Path);
    }

    /// <summary>The glue with another image's bytes in its array.</summary>
    private static string WithImage(string glue, byte[] image)
    {
        var start = glue.IndexOf("\n{\n", glue.IndexOf("chipsharp_bytecode_image[]", StringComparison.Ordinal), StringComparison.Ordinal) + 3;
        var end = glue.IndexOf("};\n", start, StringComparison.Ordinal);
        var bytes = string.Concat(image.Select((b, i) => $"0x{b:X2},{(i % 16 == 15 ? "\n" : " ")}"));
        return glue[..start] + bytes + "\n" + glue[end..];
    }

    /// <summary>The files of the program's build for host-vm (with the runtime's), and the target.</summary>
    private static (IReadOnlyList<GeneratedFile> Files, TargetDescription Target) Files(VmProgram program, bool heap,
        (string Key, string Value)[] settings)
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
        return ([.. code.Files, .. runtime.Startup(target).Files], target);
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

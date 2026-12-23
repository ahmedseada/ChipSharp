// Where the differential finds its folders and setup's tools: Renode 1.17.1 (CHIPSHARP_RENODE, or setup's
// renode-1.17.1) and LLVM's assembler and linker for the cases (CHIPSHARP_LLVM, a bin folder, or setup's llvm-*).
using System.Diagnostics;

namespace ArmV7MDiff;

internal static class Tools
{
    private static readonly string SetupTools =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "ChipSharp", "tools");

    /// <summary>tools/chipsim-diff/armv7m-core: the folder above the runner's bin folder that holds renode/step.py.</summary>
    public static string Root { get; } = FindRoot();

    public static string RenodeScripts => Path.Combine(Root, "renode");

    public static string CasesFolder => Path.Combine(Root, "cases");

    public static string OutFolder => Path.Combine(Root, "out");

    public static string Renode =>
        Environment.GetEnvironmentVariable("CHIPSHARP_RENODE") is { Length: > 0 } renode ? renode
            : Path.Combine(SetupTools, "renode-1.17.1", "renode");

    public static string LlvmBin =>
        Environment.GetEnvironmentVariable("CHIPSHARP_LLVM") is { Length: > 0 } llvm ? llvm
            : Directory.GetDirectories(SetupTools, "llvm-*").OrderDescending().Select(d => Path.Combine(d, "bin"))
                .FirstOrDefault(Directory.Exists) ?? throw new FileNotFoundException("no LLVM: set CHIPSHARP_LLVM");

    /// <summary>Runs a tool, its standard output returned; throws with its errors when it fails.</summary>
    public static string Run(string file, IEnumerable<string> arguments, string? input = null)
    {
        var start = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = input is not null,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        if (input is not null)
        {
            process.StandardInput.Write(input);
            process.StandardInput.Close();
        }

        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{Path.GetFileName(file)} failed: {errors.Result}");
        }

        return output.Result;
    }

    private static string FindRoot()
    {
        for (var folder = AppContext.BaseDirectory; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (File.Exists(Path.Combine(folder, "renode", "step.py")))
            {
                return folder;
            }
        }

        throw new DirectoryNotFoundException("tools/chipsim-diff/armv7m-core not found above the runner");
    }
}

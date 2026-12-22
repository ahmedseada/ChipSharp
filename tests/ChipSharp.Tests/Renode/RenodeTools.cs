using Xunit.Sdk;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// Where Renode is (Antmicro's emulator, MIT: github.com/renode/renode), and why a test cannot run without it: the variable
/// CHIPSHARP_RENODE (renode.exe, or the folder it is in), else renode on the PATH, else <see cref="ToolsFolder"/>, where
/// its portable release (renode-1.17.1.windows-portable.zip, its sha256 checked against the release's) is unpacked on the
/// development machines.
/// </summary>
internal static class RenodeTools
{
    public const string Variable = "CHIPSHARP_RENODE";

    /// <summary>Where the portable Renode is unpacked on the development machines.</summary>
    public const string ToolsFolder = @"D:\Tools\renode";

    private static readonly Lazy<string?> Found = new(Find);

    /// <summary>renode.exe (renode elsewhere); null when it is not here.</summary>
    public static string? Renode => Found.Value;

    /// <summary>Renode's own folder: its platforms (platforms/cpus/stm32f103.repl, ...) are there.</summary>
    public static string? Folder => Renode is { } renode ? Path.GetDirectoryName(renode) : null;

    /// <summary>Null when Renode runs here; otherwise why not.</summary>
    public static string? Missing => Renode is null
        ? $"Renode was not found ({Variable}, the PATH, {ToolsFolder}): get its portable release from " +
          "github.com/renode/renode/releases (renode-<version>.windows-portable.zip; not the setup.exe) and unpack it there."
        : null;

    private static string? Find()
    {
        var file = OperatingSystem.IsWindows() ? "renode.exe" : "renode";
        if (Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } set)
        {
            var path = set.Trim().Trim('"');
            path = Directory.Exists(path) ? Path.Combine(path, file) : path;
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }

        var onPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(folder => Path.Combine(folder.Trim('"'), file)).FirstOrDefault(File.Exists);
        if (onPath is not null)
        {
            return onPath;
        }

        // then the development machines' folder; last, the one chipsharp setup installed (--with-emulators)
        var tools = Path.Combine(ToolsFolder, file);
        return File.Exists(tools) ? tools : ChipSharp.Abstractions.InstalledTools.Program("renode", file, Environment.GetEnvironmentVariable);
    }
}

/// <summary>A test that runs a program in Renode; skipped, saying why, where Renode or LLVM is missing.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class RenodeFactAttribute : FactAttribute
{
    public RenodeFactAttribute()
    {
        if ((Pico.PicoTools.MissingLlvm.Value ?? RenodeTools.Missing) is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="RenodeFactAttribute"/>, for a test that runs once per case.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class RenodeTheoryAttribute : TheoryAttribute
{
    public RenodeTheoryAttribute()
    {
        if ((Pico.PicoTools.MissingLlvm.Value ?? RenodeTools.Missing) is { } reason)
        {
            Skip = reason;
        }
    }
}

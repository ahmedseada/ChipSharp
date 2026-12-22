using ChipSharp.Abstractions;
using ChipSharp.Runtime.Linux;
using ChipSharp.Runtime.Windows;
using ChipSharp.Toolchain.Clang;
using Xunit.Sdk;

namespace ChipSharp.Tests.Host;

/// <summary>
/// A test that builds and runs a real PC program for the computer it runs on: a Windows program on Windows, a Linux one on
/// Linux x86-64 (the target "host" there, with host.json's "linux" part). Skipped, with the reason, where there is no LLVM, and
/// on any other system. For what both of the PC's runtimes have; <see cref="HostFactAttribute"/> is for what only the Windows
/// one has.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class PcFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> SkipReason = new(FindSkipReason);

    public PcFactAttribute()
    {
        if (SkipReason.Value is { } reason)
        {
            Skip = reason;
        }
    }

    /// <summary>The runtime <paramref name="target"/> names: the PC's on this computer.</summary>
    internal static IArchRuntime Runtime(TargetDescription target) =>
        target.Runtime == "linux-x64" ? new LinuxX64Runtime() : new WindowsX64Runtime();

    private static string? FindSkipReason()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            return "PC programs are built on Windows and on Linux; this machine runs another system.";
        }

        try
        {
            var toolchain = new ClangToolchain();
            _ = OperatingSystem.IsWindows() ? toolchain.FindDlltool() : toolchain.FindClang();
            return null;
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }
    }
}

/// <summary>Like <see cref="PcFactAttribute"/>, for a test that runs once per case.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class PcTheoryAttribute : TheoryAttribute
{
    public PcTheoryAttribute()
    {
        if (new PcFactAttribute().Skip is { } reason)
        {
            Skip = reason;
        }
    }
}

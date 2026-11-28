using Xunit.Sdk;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// A test that runs tools/test.ps1 and the tests through it, in a test collection of its own (it waits on another
/// dotnet test, and runs beside the others): skipped, saying why, where there is no Windows PowerShell.
/// </summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class ScriptFactAttribute : FactAttribute
{
    public ScriptFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "tools/test.ps1 runs with Windows PowerShell; this machine runs another system.";
        }
    }
}

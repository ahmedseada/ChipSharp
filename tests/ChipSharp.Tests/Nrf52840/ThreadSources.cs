using ChipSharp.Abstractions;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Renode;
using Xunit.Sdk;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// The three source trees a program that uses ThreadNetwork is built with on the nRF52840, found as a build finds them: by
/// their variables, else where <c>chipsharp setup -t nrf52840-supermini</c> put them.
/// </summary>
internal static class ThreadSources
{
    private static readonly (string Id, string Variable)[] Trees =
        [("openthread", "CHIPSHARP_OPENTHREAD"), ("mbedtls", "CHIPSHARP_MBEDTLS"), ("ot-nrf528xx", "CHIPSHARP_OT_NRF528XX")];

    /// <summary>The folder of the tree <paramref name="id"/>; null when it is not here.</summary>
    public static string? Folder(string id)
    {
        var variable = Trees.Single(tree => tree.Id == id).Variable;
        return Environment.GetEnvironmentVariable(variable) is { Length: > 0 } set && Directory.Exists(set)
            ? set
            : InstalledTools.Find(id, Environment.GetEnvironmentVariable)?.Folder;
    }

    /// <summary>Why no such program can be built here; null when one can.</summary>
    public static string? Missing => Trees.Where(tree => Folder(tree.Id) is null).Select(tree => tree.Id).ToList() is { Count: > 0 } missing
        ? $"Not here: {string.Join(", ", missing)} (chipsharp setup -t nrf52840-supermini)."
        : PicoTools.MissingLlvm.Value;
}

/// <summary>A test that builds a program that uses ThreadNetwork for the nRF52840; skipped, saying why, without its sources or LLVM.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class ThreadSourcesFactAttribute : FactAttribute
{
    public ThreadSourcesFactAttribute()
    {
        if (ThreadSources.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>A test that runs such programs in Renode; skipped, saying why, without the sources, LLVM or Renode.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class ThreadRenodeFactAttribute : FactAttribute
{
    public ThreadRenodeFactAttribute()
    {
        if ((ThreadSources.Missing ?? RenodeTools.Missing) is { } reason)
        {
            Skip = reason;
        }
    }
}

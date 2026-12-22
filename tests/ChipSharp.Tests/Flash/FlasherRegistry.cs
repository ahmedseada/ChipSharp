using ChipSharp.Abstractions;
using ChipSharp.Setup;
using ChipSharp.Targets;

namespace ChipSharp.Tests.Flash;

/// <summary>
/// What every flasher registry holds, however many flashers it has (wave 6 keeps adding ChipSharp's own): the list
/// read from the registry itself, not one written here that a new flasher would make stale.
/// </summary>
internal static class FlasherRegistry
{
    /// <summary>
    /// Each name of <paramref name="registry"/>'s flashers, in order, is its flasher's own; every shipped board's flasher
    /// is one of them, and so is each outside tool a board lists under "tools.fallback" (a fallback's tool id is its
    /// flasher's name: chipsharp flash --flasher &lt;tool&gt;).
    /// </summary>
    public static void AssertEachNamesItself(ComponentRegistry registry)
    {
        var names = registry.Names<IFlasher>().ToList();

        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.Equal(names.Distinct(StringComparer.OrdinalIgnoreCase).Count(), names.Count);
        Assert.All(names, name => Assert.Equal(name, registry.Get<IFlasher>(name).Name));
        var shipped = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets"));
        foreach (var board in shipped.Names.Select(shipped.Load).Where(target => target.IsComplete))
        {
            if (board.Flasher is { } flasher)
            {
                Assert.Contains(flasher, names);
            }

            Assert.All(TargetTools.Read(board).Fallback, tool => Assert.Contains(tool, names));
        }
    }
}

using ChipSharp.Tests.Rp2350;
using Xunit.Sdk;

namespace ChipSharp.Tests.Rp2;

/// <summary>
/// Every recorded run of the Node simulators chipsim's RP2 chips replace, run again in chipsim with the same options
/// (<see cref="Rp2Scenarios.Differences"/>): tests/scenarios/rp2040 (rp2040-sim's run.mjs: the tests' 720 runs and 35
/// documented commands), tests/scenarios/rp2350 (rp2350-sim's run.mjs: 98 and 17) and tests/scenarios/two-chips
/// (two-chips.mjs: 41). What each prints, its exit code and every file it writes are the recording's. A run with an
/// RP2350 is skipped, saying why, where chipsim does not find Raspberry Pi's boot ROM (setup's tool rp2350-bootrom or
/// CHIPSHARP_RP2350_BOOTROM). The cases run in parallel, but the two on the PC's own sockets (a W5500 listening on port
/// 8080, an ESP-AT modem that connects there), one after the other.
/// The programs here are built once and kept, so the names and cases leave the chips' names out: a filter on a chip's name
/// (a change to its runtime) does not run them; tools/test-map.json names this class for chipsim's RP2 code and the
/// recordings.
/// </summary>
public sealed class Rp2ScenarioTests
{
    /// <summary>tests/scenarios/rp2040's runs (but those on the PC's sockets).</summary>
    public static TheoryData<string> CortexM0PlusIds { get; } = Ids("rp2040", row => !Rp2Scenarios.OnPcSockets(row));

    /// <summary>tests/scenarios/rp2040's runs on the PC's sockets.</summary>
    public static TheoryData<string> PcSocketIds { get; } = Ids("rp2040", Rp2Scenarios.OnPcSockets);

    /// <summary>tests/scenarios/rp2350's runs.</summary>
    public static TheoryData<string> CortexM33Ids { get; } = Ids("rp2350", _ => true);

    /// <summary>tests/scenarios/two-chips' runs without an RP2350.</summary>
    public static TheoryData<string> TwoChipIds { get; } = Ids("two-chips", row => !Rp2Scenarios.HasRp2350(row));

    /// <summary>tests/scenarios/two-chips' runs with an RP2350.</summary>
    public static TheoryData<string> TwoChipCortexM33Ids { get; } = Ids("two-chips", Rp2Scenarios.HasRp2350);

    [Rp2ScenarioTheory]
    [MemberData(nameof(CortexM0PlusIds))]
    public void A_recorded_Cortex_M0_plus_run_prints_and_writes_what_Node_did(string id) => Check("rp2040", id);

    [Theory]
    [MemberData(nameof(PcSocketIds))]
    public void A_recorded_run_on_the_PCs_sockets_prints_what_Node_did_but_for_its_times(string id) => Check("rp2040", id);

    [Rp2350BootRomTheory]
    [MemberData(nameof(CortexM33Ids))]
    public void A_recorded_Cortex_M33_run_prints_and_writes_what_Node_did(string id) => Check("rp2350", id);

    [Rp2ScenarioTheory]
    [MemberData(nameof(TwoChipIds))]
    public void A_recorded_run_of_two_chips_prints_what_Node_did(string id) => Check("two-chips", id);

    [Rp2350BootRomTheory]
    [MemberData(nameof(TwoChipCortexM33Ids))]
    public void A_recorded_run_of_two_chips_one_a_Cortex_M33_prints_what_Node_did(string id) => Check("two-chips", id);

    private static void Check(string folder, string id)
    {
        var differences = Rp2Scenarios.Differences(folder, Rp2Scenarios.Row(folder, id));
        Assert.True(differences.Length == 0, $"tests/scenarios/{folder} {id} in chipsim:\n{differences}");
    }

    private static TheoryData<string> Ids(string folder, Func<System.Text.Json.JsonElement, bool> keep) =>
        [.. Rp2Scenarios.Rows(folder).Where(keep).Select(Rp2Scenarios.Id)];
}

/// <summary>A recorded run's theory: each case in a test collection of its own, so that the cases run in parallel.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class Rp2ScenarioTheoryAttribute : TheoryAttribute;

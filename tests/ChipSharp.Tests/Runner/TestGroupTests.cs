using ChipSharp.Tests.Support;
using ChipSharp.Tests.Support.Runner;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// Every test has a group the map knows, and the map's texts name tests there are: a test in a new folder, a group
/// renamed or a test class the map names taken away fails here, so that tools/test-map.json cannot drift from the tests.
/// </summary>
public sealed class TestGroupTests
{
    private static readonly TestMap Map = TestMap.Load();

    [Fact]
    public void Every_test_has_a_group_and_every_group_is_one_of_the_maps()
    {
        var tests = AllTests.Found;
        Assert.True(tests.Count > 4000, $"{tests.Count} tests found");
        Assert.Empty(tests.Where(test => test.Group is null).Select(test => test.Method).Distinct());
        Assert.Empty(tests.Select(test => test.Group!).Distinct().Except(Map.Groups));
        Assert.Empty(Map.Groups.Except(tests.Select(test => test.Group!).Distinct()));
    }

    [Fact]
    public void Each_test_carries_its_group_as_a_trait_and_its_name_starts_with_it()
    {
        Assert.All(AllTests.Found, test =>
        {
            Assert.Equal([test.Group!.ToLowerInvariant()], test.GroupTrait);
            Assert.StartsWith(test.Group!.ToLowerInvariant() + ": ", test.Name, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_group_and_a_colon_keep_that_group_alone()
    {
        foreach (var group in Map.Groups)
        {
            var kept = AllTests.Found.Where(test => test.KeptBy([group.ToLowerInvariant() + ":"])).ToList();
            Assert.NotEmpty(kept);
            Assert.All(kept, test => Assert.Equal(group, test.Group));
        }
    }

    [Fact]
    public void Each_text_of_the_map_keeps_a_test()
    {
        var texts = Map.Smoke.Concat(Map.Rules.SelectMany(rule => rule.Tests))
            .Where(text => !text.Contains("{1}", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var idle = texts.Where(text => !AllTests.Found.Any(test => test.KeptBy([text]))).ToList();
        Assert.True(idle.Count == 0, "texts of tools/test-map.json that keep no test: " + string.Join(", ", idle));
    }

    [Fact]
    public void Each_sample_and_each_group_folder_has_tests_by_the_texts_their_rules_make()
    {
        // samples/<Name>.cs: "<Name>", in quotes, as a theory case's argument; tests/ChipSharp.Tests/<Group>/: "<group>:"
        var samples = Samples.Names.Select(name => $"\"{name}\"");
        var groups = Directory.GetDirectories(Path.Combine(Pico.Repository.Root, "tests", "ChipSharp.Tests"))
            .Select(Path.GetFileName)
            .Where(name => name is not ("bin" or "obj" or "Support"))
            .Select(name => name + ":");
        var idle = samples.Concat(groups).Where(text => !AllTests.Found.Any(test => test.KeptBy([text]))).ToList();
        Assert.True(idle.Count == 0, "texts that keep no test: " + string.Join(", ", idle));
    }

    /// <summary>
    /// A minute at most. Each Padauk chip adds three cases (its chip file's facts, its kept headers, the hardware
    /// contract's link on its board): room for the five new ones. 2026-12-22: 251 after the day's new boards and
    /// sections (rp2040-w25q128, the Ethernet boards, Thread and Zigbee); the bound is 300, still well under a minute.
    /// </summary>
    [Fact]
    public void The_smoke_tests_are_few()
    {
        var smoke = AllTests.Found.Count(test => test.KeptBy(Map.Smoke));
        Assert.InRange(smoke, 20, 300);
    }
}

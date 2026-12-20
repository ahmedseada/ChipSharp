using ChipSharp.Tests.Support;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Runner;

/// <summary>
/// A theory in a collection of its own (<see cref="OwnCollectionTheoryDiscoverer"/>: [QemuTheory], [HostTheory], ...)
/// skipped as a whole, as each is on a machine without its tools: xunit finds it as one test case, which must be the
/// full-form <see cref="OwnCollectionTestCase"/>, as a fact in a collection of its own is. xunit's own short-form case
/// (a plain XunitTestCase, which a runner reads back with only its collection's ID) of two such theories in one class
/// stopped the whole run ("already exists in the message metadata cache"): <see cref="SkippedTheoryProbeTests"/> has two,
/// and is in every run of the tests.
/// </summary>
public sealed class SkippedTheoryTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void A_theory_skipped_as_a_whole_is_one_full_form_case_in_a_collection_of_its_own()
    {
        var discoverer = new OwnCollectionTheoryDiscoverer(new NullMessageSink());
        var method = Reflector.Wrap(typeof(SkippedTheoryProbeTests).GetMethod(nameof(SkippedTheoryProbeTests.The_first_skipped_theory))!);
        var testClass = new TestClass(new TestCollection(new TestAssembly(Reflector.Wrap(typeof(SkippedTheoryTests).Assembly)), null,
            "the class's collection"), Reflector.Wrap(typeof(SkippedTheoryProbeTests)));
        var attribute = method.GetCustomAttributes(typeof(SkippedOwnTheoryAttribute)).Single();

        var testCase = Assert.Single(discoverer.Discover(new DiscoveryOptions(), new TestMethod(testClass, method), attribute));

        Assert.IsType<OwnCollectionTestCase>(testCase);
        Assert.Equal(SkippedOwnTheoryAttribute.Reason, testCase.SkipReason);
        Assert.StartsWith("ChipSharp.Tests.Runner.SkippedTheoryProbeTests.The_first_skipped_theory (in a collection of its own)",
            testCase.TestMethod.TestClass.TestCollection.DisplayName, StringComparison.Ordinal);
    }

    [ScriptFact]
    [RunsLong]
    public async Task Two_theories_skipped_as_a_whole_in_one_class_are_two_SKIP_lines_and_the_run_goes_on()
    {
        var (exitCode, output) = await TestScript.RunAsync(new Dictionary<string, string?>(), "-NoBuild", "-Configuration",
            TestScript.Configuration, "-Area", "SkippedTheoryProbeTests|TargetLoaderTests");

        Assert.True(exitCode == 0, output);
        Assert.DoesNotContain("metadata cache", output, StringComparison.Ordinal);
        Assert.Contains("  SKIP runner: The first skipped theory: " + SkippedOwnTheoryAttribute.Reason, output);
        Assert.Contains("  SKIP runner: The second skipped theory: " + SkippedOwnTheoryAttribute.Reason, output);
        Assert.Matches(@"10 passed, 0 failed, 2 skipped in \d+ s", output);
    }

    /// <summary>Discovery's options, all at their defaults (xunit's TestFrameworkOptions is the runner's, not here).</summary>
    private sealed class DiscoveryOptions : ITestFrameworkDiscoveryOptions
    {
        private readonly Dictionary<string, object?> _values = [];

        public TValue GetValue<TValue>(string name) => _values.TryGetValue(name, out var value) ? (TValue)value! : default!;

        public void SetValue<TValue>(string name, TValue value) => _values[name] = value;
    }
}

/// <summary>
/// Two theories in collections of their own, each skipped as a whole (<see cref="SkippedOwnTheoryAttribute"/>), in one
/// class: what <see cref="SkippedTheoryTests"/> runs, and what stopped every run of the tests before the fix.
/// </summary>
public sealed class SkippedTheoryProbeTests
{
    [SkippedOwnTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_first_skipped_theory(int value) => Assert.True(value > 0);

    [SkippedOwnTheory]
    [InlineData(3)]
    public void The_second_skipped_theory(int value) => Assert.True(value > 0);
}

/// <summary>A theory in a collection of its own, always skipped as a whole, as a [QemuTheory] is without QEMU.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class SkippedOwnTheoryAttribute : TheoryAttribute
{
    /// <summary>Why it is skipped.</summary>
    public const string Reason = "skipped as a whole, as a theory is on a machine without its tools";

    public SkippedOwnTheoryAttribute()
    {
        Skip = Reason;
    }
}

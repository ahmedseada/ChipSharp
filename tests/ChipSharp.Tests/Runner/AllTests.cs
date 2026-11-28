using ChipSharp.Tests.Support.Runner;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Runner;

/// <summary>A test as the runner sees it: its group, its "group: what it checks", its class and method, xunit's display name.</summary>
internal sealed record FoundTest(string? Group, string Name, string Method, string DisplayName, IReadOnlyList<string> GroupTrait)
{
    /// <summary>Whether a run with these filter texts keeps it, as the runner decides.</summary>
    public bool KeptBy(IReadOnlyList<string>? texts) => TestFilter.Keeps(texts, Name, Method);
}

/// <summary>Every test of this assembly, found as the runner finds them (<see cref="ChipSharpTestDiscoverer"/>, no filter).</summary>
internal static class AllTests
{
    private static readonly Lazy<IReadOnlyList<FoundTest>> Tests = new(Find);

    public static IReadOnlyList<FoundTest> Found => Tests.Value;

    private static List<FoundTest> Find()
    {
        var sink = new Collector();
        using (var discoverer = new ChipSharpTestDiscoverer(Reflector.Wrap(typeof(AllTests).Assembly), new NoSources(),
                   new Collector(), filters: null, list: null))
        {
            discoverer.Find(includeSourceInformation: false, sink, new DiscoveryOptions());
            Assert.True(sink.Done.Wait(TimeSpan.FromMinutes(2)), "finding the tests took more than two minutes");
        }

        return
        [
            .. sink.TestCases.Select(testCase =>
            {
                var className = testCase.TestMethod.TestClass.Class.Name;
                var method = testCase.TestMethod.Method.Name;
                return new FoundTest(TestNames.GroupOf(className), TestNames.Readable(className, method, testCase.DisplayName),
                    className + "." + method, testCase.DisplayName, testCase.Traits.GetValueOrDefault("Group") ?? []);
            }),
        ];
    }

    private sealed class Collector : LongLivedMarshalByRefObject, IMessageSink
    {
        public List<ITestCase> TestCases { get; } = [];

        public ManualResetEventSlim Done { get; } = new();

        public bool OnMessage(IMessageSinkMessage message)
        {
            switch (message)
            {
                case ITestCaseDiscoveryMessage found:
                    lock (TestCases)
                    {
                        TestCases.Add(found.TestCase);
                    }

                    break;
                case IDiscoveryCompleteMessage:
                    Done.Set();
                    break;
            }

            return true;
        }
    }

    private sealed class NoSources : LongLivedMarshalByRefObject, ISourceInformationProvider
    {
        public ISourceInformation GetSourceInformation(ITestCase testCase) => null!;

        public void Dispose()
        {
        }
    }

    /// <summary>xunit's defaults (theories found case by case), as dotnet test's runner gives them.</summary>
    private sealed class DiscoveryOptions : ITestFrameworkDiscoveryOptions
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

        public TValue GetValue<TValue>(string name) => _values.TryGetValue(name, out var value) ? (TValue)value! : default!;

        public void SetValue<TValue>(string name, TValue value) => _values[name] = value;
    }
}

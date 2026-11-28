using System.Reflection;
using ChipSharp.Tests.Support.Runner;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("ChipSharp.Tests.Support.Runner.ChipSharpTestFramework", "ChipSharp.Tests")]

namespace ChipSharp.Tests.Support.Runner;

/// <summary>
/// xunit's own test framework, and three things more for the runner's lines (tools/test.ps1, <see cref="RunSettings"/>):
/// every test found gets its group as the trait "Group" (<see cref="TestNames"/>, so <c>dotnet test --filter Group=avr</c>
/// works too); <c>CHIPSHARP_FILTER</c> keeps only the tests it names; and a run watched by <see cref="RunReporter"/>
/// writes the PASS, FAIL, SKIP and HANG lines, the progress line and the failures file. Without those settings the tests
/// are found and run exactly as xunit finds and runs them.
/// </summary>
public sealed class ChipSharpTestFramework(IMessageSink messageSink) : XunitTestFramework(messageSink)
{
    protected override ITestFrameworkDiscoverer CreateDiscoverer(IAssemblyInfo assemblyInfo)
    {
        var settings = RunSettings.Current;
        return new ChipSharpTestDiscoverer(assemblyInfo, SourceInformationProvider, DiagnosticMessageSink, settings.Filters,
            settings.List ? RunOutput.Current.Line : null);
    }

    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName) =>
        new ChipSharpTestExecutor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);
}

/// <summary>
/// Finds the tests as xunit does, gives each its group (the trait "Group"), and reports only those the filter keeps,
/// writing each one's name when the run lists them (<c>CHIPSHARP_TEST_LIST</c>).
/// </summary>
public sealed class ChipSharpTestDiscoverer(IAssemblyInfo assemblyInfo, ISourceInformationProvider sourceProvider,
    IMessageSink diagnosticMessageSink, IReadOnlyList<string>? filters, Action<string>? list)
    : XunitTestFrameworkDiscoverer(assemblyInfo, sourceProvider, diagnosticMessageSink)
{
    private static int _found;

    /// <summary>How many tests this process found, before the filter (the header's "412 tests of 4898").</summary>
    public static int Found => Volatile.Read(ref _found);

    protected override bool FindTestsForType(ITestClass testClass, bool includeSourceInformation, IMessageBus messageBus,
        ITestFrameworkDiscoveryOptions discoveryOptions) =>
        base.FindTestsForType(testClass, includeSourceInformation, new GroupingBus(messageBus, filters, list), discoveryOptions);

    /// <summary>The bus a type's tests are reported on: each gets its group, and goes on only when the filter keeps it.</summary>
    private sealed class GroupingBus(IMessageBus inner, IReadOnlyList<string>? filters, Action<string>? list) : IMessageBus
    {
        public bool QueueMessage(IMessageSinkMessage message)
        {
            if (message is ITestCaseDiscoveryMessage { TestCase: { } testCase })
            {
                Interlocked.Increment(ref _found);
                var className = testCase.TestMethod.TestClass.Class.Name;
                var methodName = testCase.TestMethod.Method.Name;
                if (testCase.Traits is { } traits && !traits.ContainsKey("Group"))
                {
                    traits["Group"] = [TestNames.Label(className)];
                }

                var name = TestNames.Readable(className, methodName, testCase.DisplayName);
                if (!TestFilter.Keeps(filters, name, className + "." + methodName))
                {
                    return true;
                }

                list?.Invoke(name);
            }

            return inner.QueueMessage(message);
        }

        public void Dispose()
        {
            // the discoverer's own bus, which it disposes
        }
    }
}

/// <summary>Runs the tests as xunit does, watched by a <see cref="RunReporter"/> when the run reports (<see cref="RunSettings.Reports"/>).</summary>
public sealed class ChipSharpTestExecutor(AssemblyName assemblyName, ISourceInformationProvider sourceInformationProvider,
    IMessageSink diagnosticMessageSink) : XunitTestFrameworkExecutor(assemblyName, sourceInformationProvider, diagnosticMessageSink)
{
    protected override void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink executionMessageSink,
        ITestFrameworkExecutionOptions executionOptions)
    {
        var settings = RunSettings.Current;
        if (!settings.Reports)
        {
            base.RunTestCases(testCases, executionMessageSink, executionOptions);
            return;
        }

        List<IXunitTestCase> cases = [.. testCases];
        base.RunTestCases(cases, RunReporter.Start(executionMessageSink, cases.Count, settings), executionOptions);
    }
}

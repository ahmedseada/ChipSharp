using System.Diagnostics;
using System.Text;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Support.Runner;

/// <summary>
/// Watches xunit's messages as a run goes (each passes on to the runner that ran the tests, <c>dotnet test</c>'s, as
/// before) and writes the run's lines (<see cref="RunReport"/>) to the output (<see cref="RunOutput"/>) and the failures
/// file. Once a second it draws the progress line and looks for a test running longer than <c>CHIPSHARP_TIMEOUT</c>: on
/// one, after its HANG line, the run stops (the process ends with exit code 3).
/// </summary>
internal sealed class RunReporter : LongLivedMarshalByRefObject, IMessageSink
{
    private readonly IMessageSink _inner;
    private readonly RunReport _report;
    private readonly RunSettings _settings;
    private readonly RunOutput _output;
    private readonly StreamWriter? _failures;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Timer _timer;
    private int _finished;

    private RunReporter(IMessageSink inner, int total, int found, RunSettings settings, RunOutput output)
    {
        _inner = inner;
        _settings = settings;
        _output = output;
        if (settings.FailuresFile is { } path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _failures = new StreamWriter(path, append: false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        _report = new RunReport(total, settings, output.Line, _failures);
        _report.Header(Header(total, found, settings));
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>A reporter in front of <paramref name="inner"/> for a run of <paramref name="total"/> tests.</summary>
    public static IMessageSink Start(IMessageSink inner, int total, RunSettings settings) =>
        new RunReporter(inner, total, ChipSharpTestDiscoverer.Found, settings, RunOutput.Current);

    /// <summary>"== ChipSharp.Tests: 412 tests of 4898 (CHIPSHARP_FILTER=esp32c5|sdcc)".</summary>
    public static string Header(int total, int found, RunSettings settings)
    {
        var of = found > total ? $" of {found}" : "";
        var filter = settings.Filters is { } texts ? $" (CHIPSHARP_FILTER={string.Join('|', texts)})" : "";
        return $"== ChipSharp.Tests: {total} tests{of}{filter}";
    }

    public bool OnMessage(IMessageSinkMessage message)
    {
        try
        {
            Observe(message);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // the report never stops the run
        }

        return _inner.OnMessage(message);
    }

    private void Observe(IMessageSinkMessage message)
    {
        switch (message)
        {
            case ITestStarting starting:
                _report.Started(Key(starting.Test), Name(starting.Test), _clock.Elapsed);
                break;
            case ITestPassed passed:
                _report.Passed(Key(passed.Test), Name(passed.Test), Seconds(passed.ExecutionTime));
                break;
            case ITestFailed failed:
                _report.Failed(Key(failed.Test), Name(failed.Test), Message(failed), StackTrace(failed),
                    Seconds(failed.ExecutionTime));
                break;
            case ITestSkipped skipped:
                _report.Skipped(Key(skipped.Test), Name(skipped.Test), skipped.Reason);
                break;
            case ITestCleanupFailure cleanup:
                _report.Error($"the cleanup of {Name(cleanup.Test)}", Message(cleanup));
                break;
            case ITestMethodCleanupFailure cleanup:
                _report.Error($"the cleanup of {cleanup.TestMethod.TestClass.Class.Name}.{cleanup.TestMethod.Method.Name}",
                    Message(cleanup));
                break;
            case ITestClassCleanupFailure cleanup:
                _report.Error($"the cleanup of {cleanup.TestClass.Class.Name}", Message(cleanup));
                break;
            case ITestCollectionCleanupFailure cleanup:
                _report.Error($"the cleanup of {cleanup.TestCollection.DisplayName}", Message(cleanup));
                break;
            case ITestAssemblyCleanupFailure cleanup:
                _report.Error("the cleanup of the test assembly", Message(cleanup));
                break;
            case IErrorMessage error:
                _report.Error("the test run", Message(error));
                break;
            case ITestAssemblyFinished:
                Finish();
                break;
        }
    }

    private void Tick()
    {
        if (Volatile.Read(ref _finished) != 0)
        {
            return;
        }

        if (_settings.Progress)
        {
            _output.Progress(_report.Progress(_clock.Elapsed));
        }

        if (_report.Hang(_clock.Elapsed) is not null)
        {
            // the run stops, as one that hangs does on the owner's other runners: the test cannot be stopped alone
            _output.Exit(3);
            _failures?.Flush();
            Environment.Exit(3);
        }
    }

    private void Finish()
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0)
        {
            return;
        }

        _timer.Dispose();
        _report.Summary(_clock.Elapsed);
        _output.Exit(_report.ExitCode);
        _failures?.Dispose();
    }

    private static string Key(ITest test) => test.TestCase.UniqueID + "|" + test.DisplayName;

    /// <summary>The test's "group: what it checks".</summary>
    public static string Name(ITest test) =>
        TestNames.Readable(test.TestCase.TestMethod.TestClass.Class.Name, test.TestCase.TestMethod.Method.Name, test.DisplayName);

    private static TimeSpan Seconds(decimal seconds) => TimeSpan.FromSeconds((double)seconds);

    /// <summary>
    /// The failure's message: the exception's (with its type unless it is one of xunit's assertions), then each inner
    /// exception's.
    /// </summary>
    public static string Message(IFailureInformation failure)
    {
        var lines = new List<string>();
        for (var i = 0; i < failure.Messages.Length; i++)
        {
            var type = failure.ExceptionTypes.ElementAtOrDefault(i) ?? "";
            var text = type.StartsWith("Xunit.Sdk.", StringComparison.Ordinal) || type.Length == 0
                ? failure.Messages[i]
                : $"{type}: {failure.Messages[i]}";
            lines.Add(i == 0 ? text : "---- " + text);
        }

        return string.Join('\n', lines);
    }

    private static string? StackTrace(IFailureInformation failure) =>
        failure.StackTraces.FirstOrDefault(trace => !string.IsNullOrWhiteSpace(trace));
}

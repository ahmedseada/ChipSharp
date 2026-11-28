using System.Globalization;

namespace ChipSharp.Tests.Support.Runner;

/// <summary>
/// The runner's lines for one run, as the tests start and end: a PASS line with its time (unless only failures show), a
/// FAIL line with the message, a SKIP line with the reason, a HANG line for a test running longer than the timeout, the
/// counts at the end; the progress line; and the failures file (the header, the FAIL and HANG lines and the summary, as
/// they happen). Times are given, so that a test can check every line.
/// </summary>
internal sealed class RunReport
{
    private const int BarWidth = 24;

    private readonly object _lock = new();
    private readonly RunSettings _settings;
    private readonly Action<string> _line;
    private readonly TextWriter? _failures;
    private readonly Dictionary<string, (string Name, TimeSpan Since)> _running = new(StringComparer.Ordinal);
    private int _total, _done, _passed, _failed, _skipped;
    private bool _hung;

    /// <param name="total">How many tests the run has (more may turn up: a theory whose cases are found as it runs).</param>
    /// <param name="settings">What shows: the PASS lines, the timeout, the stack traces.</param>
    /// <param name="line">Where a line of the results goes.</param>
    /// <param name="failures">The failures file, or null.</param>
    public RunReport(int total, RunSettings settings, Action<string> line, TextWriter? failures)
    {
        _total = total;
        _settings = settings;
        _line = line;
        _failures = failures;
    }

    /// <summary>The run's exit code: 3 when a test hung, 1 when one failed, else 0.</summary>
    public int ExitCode
    {
        get
        {
            lock (_lock)
            {
                return _hung ? 3 : _failed > 0 ? 1 : 0;
            }
        }
    }

    /// <summary>"12 passed, 1 failed", with ", 2 skipped" when there are any.</summary>
    public string Counts
    {
        get
        {
            lock (_lock)
            {
                var counts = $"{_passed} passed, {_failed} failed";
                return _skipped > 0 ? counts + $", {_skipped} skipped" : counts;
            }
        }
    }

    /// <summary>The run's first line, in the failures file too: what runs.</summary>
    public void Header(string text) => Write(text, failure: true);

    public void Started(string key, string name, TimeSpan now)
    {
        lock (_lock)
        {
            _running[key] = (name, now);
        }
    }

    public void Passed(string key, string name, TimeSpan took)
    {
        lock (_lock)
        {
            End(key);
            _passed++;
        }

        if (!_settings.FailuresOnly)
        {
            Write($"  PASS {name} ({(long)took.TotalMilliseconds} ms)", failure: false);
        }
    }

    public void Failed(string key, string name, string message, string? stackTrace, TimeSpan took)
    {
        lock (_lock)
        {
            End(key);
            _failed++;
        }

        var text = _settings.Trace && !string.IsNullOrWhiteSpace(stackTrace)
            ? message + "\n" + string.Join('\n', stackTrace.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()))
            : message;
        Write($"  FAIL {name}: {Indented(text)} ({(long)took.TotalMilliseconds} ms)", failure: true);
    }

    public void Skipped(string key, string name, string reason)
    {
        lock (_lock)
        {
            End(key);
            _skipped++;
        }

        Write($"  SKIP {name}: {reason}", failure: false);
    }

    /// <summary>A failure outside a test (a class's or collection's cleanup, an error of the runner): a FAIL line, counted.</summary>
    public void Error(string what, string message)
    {
        lock (_lock)
        {
            _failed++;
        }

        Write($"  FAIL {what}: {Indented(message)}", failure: true);
    }

    /// <summary>
    /// The test that has run longest when that is longer than the timeout, else null; once it is found the run is
    /// hung, and its HANG line and the counts are written.
    /// </summary>
    public string? Hang(TimeSpan now)
    {
        if (_settings.TimeoutSeconds is not { } seconds)
        {
            return null;
        }

        (string Name, TimeSpan Since) longest;
        lock (_lock)
        {
            if (_hung || _running.Count == 0)
            {
                return null;
            }

            longest = _running.Values.MinBy(test => test.Since);
            if (now - longest.Since <= TimeSpan.FromSeconds(seconds))
            {
                return null;
            }

            _hung = true;
        }

        Write($"  HANG {longest.Name}: still running after {seconds} s", failure: true);
        Write($"{Counts}, 1 hung", failure: true);
        return longest.Name;
    }

    /// <summary>The last line: the counts and how long the run took.</summary>
    public void Summary(TimeSpan elapsed) => Write($"{Counts} in {Duration(elapsed)}", failure: true);

    /// <summary>
    /// The progress line: a bar, the share done, done of all, tests a second, the time left, the counts and the test
    /// that has run longest (with how many run besides it).
    /// </summary>
    public string Progress(TimeSpan now)
    {
        lock (_lock)
        {
            var total = Math.Max(_total, _done + _running.Count);
            var share = total == 0 ? 1.0 : (double)_done / total;
            var filled = (int)Math.Round(share * BarWidth);
            var rate = now.TotalSeconds > 0 ? _done / now.TotalSeconds : 0;
            var left = _done > 0 && rate > 0 ? $"{Duration(TimeSpan.FromSeconds((total - _done) / rate))} left" : "time left unknown";
            var counts = $"{_passed} passed, {_failed} failed" + (_skipped > 0 ? $", {_skipped} skipped" : "");
            var running = _running.Count == 0 ? "" : "  " + _running.Values.MinBy(test => test.Since).Name
                + (_running.Count > 1 ? $" (+{_running.Count - 1} running)" : "");
            return string.Create(CultureInfo.InvariantCulture,
                $"tests [{new string('#', filled)}{new string('.', BarWidth - filled)}] {share * 100,3:0}% {_done}/{total}  " +
                $"{rate:0.0} tests/s  {left}  {counts}  {Duration(now)}{running}");
        }
    }

    /// <summary>"42 s", "7 min 05 s", "1 h 02 min".</summary>
    public static string Duration(TimeSpan time) => time.TotalSeconds < 60
        ? $"{(int)time.TotalSeconds} s"
        : time.TotalHours < 1
            ? $"{(int)time.TotalMinutes} min {time.Seconds:00} s"
            : $"{(int)time.TotalHours} h {time.Minutes:00} min";

    private void End(string key)
    {
        _running.Remove(key);
        _done++;
        _total = Math.Max(_total, _done + _running.Count);
    }

    /// <summary>A message of several lines: each after the first under the name, indented.</summary>
    private static string Indented(string text) =>
        text.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\n      ", StringComparison.Ordinal);

    private void Write(string line, bool failure)
    {
        lock (_lock)
        {
            _line(line);
            if (failure && _failures is not null)
            {
                _failures.WriteLine(line);
                _failures.Flush();
            }
        }
    }
}

using System.IO.Pipes;
using System.Text;

namespace ChipSharp.Tests.Support.Runner;

/// <summary>
/// Where the runner's lines go while the tests run under <c>dotnet test</c>, which keeps the test process's own console
/// to itself: the named pipe tools/test.ps1 makes (<c>CHIPSHARP_TEST_PIPE</c>), which shows them. One record a line:
/// "L" and a line of the results (PASS, FAIL, SKIP, HANG, the header and the summary, a name of --list), "P" and the
/// progress line, drawn in place, and "X" and the run's exit code at its end (0, 1 when a test failed, 3 when one hung).
/// Without a pipe the lines go nowhere (the failures file still gets its own).
/// </summary>
internal sealed class RunOutput
{
    private readonly object _lock = new();
    private readonly StreamWriter? _pipe;

    private RunOutput(StreamWriter? pipe) => _pipe = pipe;

    /// <summary>This process's output: the pipe of <see cref="RunSettings.Pipe"/>, connected on first use, or none.</summary>
    public static RunOutput Current => Shared.Value;

    private static readonly Lazy<RunOutput> Shared = new(() => Connect(RunSettings.Current.Pipe));

    private static RunOutput Connect(string? name)
    {
        if (name is null)
        {
            return new RunOutput(null);
        }

        try
        {
            var client = new NamedPipeClientStream(".", name, PipeDirection.Out);
            client.Connect(TimeSpan.FromSeconds(10));
            return new RunOutput(new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" });
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return new RunOutput(null);
        }
    }

    /// <summary>A line of the results; one with line breaks goes as one record each.</summary>
    public void Line(string text)
    {
        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            Write('L', line);
        }
    }

    /// <summary>The progress line (one line).</summary>
    public void Progress(string text) => Write('P', text.Replace('\n', ' ').Replace("\r", "", StringComparison.Ordinal));

    /// <summary>The run's exit code, its last record.</summary>
    public void Exit(int code) => Write('X', code.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private void Write(char kind, string text)
    {
        if (_pipe is null)
        {
            return;
        }

        lock (_lock)
        {
            try
            {
                _pipe.WriteLine(kind + text);
            }
            catch (IOException)
            {
                // test.ps1 went away: the tests run on, unseen
            }
        }
    }
}

using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.Shared;

namespace ChipSharp.Live;

/// <summary>What <c>chipsharp run</c> is to do: the program, the board, its port, and whether to watch the program.</summary>
public sealed record LiveRunOptions
{
    /// <summary>The program: its bytecode (.csbc), or what <see cref="LiveRunner.Run"/>'s compile makes it from (a .dll).</summary>
    public required string ProgramPath { get; init; }

    /// <summary>The board (its target), with the interpreter firmware on it.</summary>
    public required TargetDescription Target { get; init; }

    /// <summary>The board's console's serial port; null: the one there is that looks like it (<see cref="LivePorts"/>).</summary>
    public string? Port { get; init; }

    /// <summary>--live: upload the program again each time its file changes (a build wrote it), until Ctrl+C.</summary>
    public bool Watch { get; init; }

    /// <summary>Upload the program even when the board runs it already (otherwise it is only started again).</summary>
    public bool Always { get; init; }

    /// <summary>How often the program's file is looked at, with <see cref="Watch"/>.</summary>
    public TimeSpan WatchInterval { get; init; } = TimeSpan.FromMilliseconds(250);
}

/// <summary>
/// <c>chipsharp run [--live]</c>: finds the board's port, says hello to the live loader on it (a clear message when the
/// firmware has none), uploads the program's bytecode and starts it (<see cref="LiveUploader"/>), and shows what the
/// program writes on the console until Ctrl+C; with --live, every time the program's file changes again (a build wrote
/// it), the new bytecode runs on the board a moment later, without flashing the firmware.
/// </summary>
public static class LiveRunner
{
    /// <summary>
    /// Runs <paramref name="options"/>: <paramref name="compile"/> gives the bytecode of the program's file,
    /// <paramref name="open"/> opens the link to a port, <paramref name="ports"/> lists this computer's serial ports. The
    /// program's console output goes to <paramref name="output"/>, what chipsharp says to <paramref name="status"/>.
    /// Returns when <paramref name="cancellationToken"/> is cancelled (Ctrl+C); a failure before the program runs is a
    /// <see cref="ChipSharpException"/>.
    /// </summary>
    public static void Run(LiveRunOptions options, Func<string, byte[]> compile, Func<string, ILiveLink> open,
        Func<IReadOnlyList<SerialPortInfo>> ports, TextWriter output, TextWriter status, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(compile);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(status);

        var board = options.Target.Name;
        var path = Path.GetFullPath(options.ProgramPath);
        var name = Path.GetFileName(path);
        var image = Compile(compile, path);
        var port = options.Port ?? LivePorts.Choose(options.Target, ports());

        using var link = open(port);
        var heard = 0;
        using var connection = new LiveConnection(link, text =>
        {
            Interlocked.Increment(ref heard);
            lock (output)
            {
                output.Write(text);
                output.Flush();
            }
        });

        var info = connection.Hello(TimeSpan.FromMilliseconds(300), 8, cancellationToken)
            ?? throw new ChipSharpException(NoLoader(board, port, heard > 0));
        Say(status, string.Create(CultureInfo.InvariantCulture, $"{port}: the interpreter firmware's live loader (protocol {info.Protocol}, ABI {info.Abi}), " +
            $"programs of up to {info.Capacity} bytes kept in its {info.StoreName}"));

        Upload(connection, info, image, name, board, options.Always, status, cancellationToken);
        Say(status, options.Watch
            ? $"{name} runs; its console follows. Build it again and it runs again; Ctrl+C to quit."
            : $"{name} runs; its console follows. Ctrl+C to quit.");

        var seen = Stamp(path);
        while (!cancellationToken.WaitHandle.WaitOne(options.WatchInterval))
        {
            if (!options.Watch)
            {
                continue;
            }

            var now = Stamp(path);
            if (now == seen || now is null)
            {
                continue;
            }

            // the build is done once the file stays as it is for a moment
            if (cancellationToken.WaitHandle.WaitOne(options.WatchInterval) || Stamp(path) != now)
            {
                continue;
            }

            seen = now;
            try
            {
                var again = connection.Hello(cancellationToken: cancellationToken)
                    ?? throw new ChipSharpException(NoLoader(board, port, heard > 0));
                Upload(connection, again, Compile(compile, path), name, board, always: false, status, cancellationToken);
            }
            catch (ChipSharpException e)
            {
                Say(status, e.Message);
            }
        }
    }

    /// <summary>What to say when nothing on the port answers hello.</summary>
    public static string NoLoader(string board, string port, bool heard) =>
        (heard
            ? $"The board on {port} writes on its console, but its firmware has no live loader (a program built ahead of time"
            : $"Nothing on {port} answers the live loader: the firmware on the board has no loader or VM (or the board is not" +
              " on this port") +
        $"). Flash the interpreter firmware first: chipsharp flash --engine interpreter --live-loader -t {board} <program.dll>; then " +
        "chipsharp run --live uploads programs to it without flashing again.";

    private static LiveImage Compile(Func<string, byte[]> compile, string path)
    {
        if (!File.Exists(path))
        {
            throw new ChipSharpException($"'{path}' was not found.");
        }

        return LiveImage.Read(compile(path), Path.GetFileName(path));
    }

    private static void Upload(LiveConnection connection, LiveInfo info, LiveImage image, string name, string board,
        bool always, TextWriter status, CancellationToken cancellationToken)
    {
        var result = LiveUploader.Upload(connection, info, image, board, always, cancellationToken: cancellationToken);
        Say(status, result.Sent
            ? string.Create(CultureInfo.InvariantCulture, $"{name} uploaded: {image.Length} bytes in {result.Took.TotalSeconds:0.0} s")
            : $"{name} is on the board already: started again");
    }

    private static (DateTime, long)? Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Say(TextWriter status, string line)
    {
        lock (status)
        {
            status.WriteLine($"chipsharp: {line}");
            status.Flush();
        }
    }

}

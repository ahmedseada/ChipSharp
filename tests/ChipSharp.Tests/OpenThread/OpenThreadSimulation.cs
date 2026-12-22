using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.EspIdf;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.EspIdf;
using Xunit.Sdk;

namespace ChipSharp.Tests.OpenThread;

/// <summary>
/// The two boards of the OpenThread simulation (node.c, whose top says what they are), built once with ESP-IDF's own copy of
/// OpenThread into a folder that later runs keep: under a minute the first time, a second after that. OpenThread's simulated
/// radio is for POSIX systems, so the tests run on Linux only, where ESP-IDF, CMake and Ninja are found as an ESP-IDF build
/// finds them (<see cref="EspIdfTools"/>) and a C and a C++ compiler are on the PATH.
/// </summary>
internal static class OpenThreadSimulation
{
    private static readonly Lazy<string?> MissingTools = new(FindMissing);

    private static readonly Lazy<Task<string>> Built = new(BuildAsync);

    /// <summary>Why the simulation cannot be built here; null when it can.</summary>
    public static string? Missing => MissingTools.Value;

    /// <summary>The folder of node-ftd and node-mtd, built now if they are not yet.</summary>
    public static Task<string> FolderAsync() => Built.Value;

    private static TargetDescription Target => new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(EspIdfTestBuild.Parent);

    private static string OpenThread =>
        Path.Combine(EspIdfTools.FindIdf(Target, Environment.GetEnvironmentVariable), "components", "openthread", "openthread");

    private static string Tool(string id) => EspIdfTools.Where(id, Target, Environment.GetEnvironmentVariable);

    private static string? FindMissing()
    {
        if (!OperatingSystem.IsLinux())
        {
            return "OpenThread's simulated radio needs a POSIX system; these tests run on Linux.";
        }

        try
        {
            _ = Tool(EspIdfTools.CmakeTool);
            _ = Tool(EspIdfTools.NinjaTool);
            if (!File.Exists(Path.Combine(OpenThread, "examples", "platforms", "simulation", "radio.c")))
            {
                return $"'{OpenThread}' has no simulated radio (examples/platforms/simulation).";
            }
        }
        catch (ChipSharpException e)
        {
            return e.Message;
        }

        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        return new[] { "cc", "c++" }.FirstOrDefault(name => !path.Any(folder => File.Exists(Path.Combine(folder, name)))) is { } compiler
            ? $"OpenThread's simulation is built with this system's C and C++ compilers, and '{compiler}' is not on the PATH."
            : null;
    }

    private static async Task<string> BuildAsync()
    {
        var source = Path.Combine(Repository.Root, "tests", "ChipSharp.Tests", "OpenThread");
        var key = $"{OpenThread}\n{source}\n{await File.ReadAllTextAsync(Path.Combine(source, "CMakeLists.txt"))}";
        var folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests",
            "openthread-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16]);
        Directory.CreateDirectory(folder);

        // one build at a time, whichever test run starts it
        await using var turn = await TakeTurnAsync(Path.Combine(folder, "turn"));
        if (!File.Exists(Path.Combine(folder, "build.ninja")))
        {
            await RunAsync(Tool(EspIdfTools.CmakeTool), folder, "-G", "Ninja", "-DCMAKE_MAKE_PROGRAM=" + Tool(EspIdfTools.NinjaTool),
                "-DOPENTHREAD=" + OpenThread, "-S", source, "-B", folder);
        }

        await RunAsync(Tool(EspIdfTools.NinjaTool), folder, "node-ftd", "node-mtd");
        return folder;
    }

    private static async Task<FileStream> TakeTurnAsync(string path)
    {
        for (var waited = Stopwatch.StartNew(); ; await Task.Delay(200))
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited.Elapsed < TimeSpan.FromMinutes(10))
            {
                // another test run builds
            }
        }
    }

    private static async Task RunAsync(string program, string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"'{program}' did not start.");
        var (output, errors) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10)); // OpenThread's 700 files, on a busy machine
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{program}' took more than 10 minutes to build OpenThread's simulation.");
        }

        Assert.True(process.ExitCode == 0, $"'{program}' failed:\n{await output}\n{await errors}");
    }
}

/// <summary>
/// The air of one test: boards on it hear each other and no other test's. Their flash files are in a folder of the test's
/// own, which goes when the test is done, and the boards with it.
/// </summary>
internal sealed class Air(int speed = 1) : IAsyncDisposable
{
    private static int _airs = Environment.ProcessId % 40 * 16;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    // each air takes 34 UDP ports from 9000 on: 680 of them stay below the ports Linux gives programs by itself
    private readonly int _number = Interlocked.Increment(ref _airs) % 680;

    private readonly List<Board> _boards = [];

    /// <summary>A board that can lead and route, as a program that calls Create or joins as a Router gets it.</summary>
    public Task<Board> RouterBoardAsync(int number) => StartAsync("node-ftd", number);

    /// <summary>A board with the smaller OpenThread, for end devices.</summary>
    public Task<Board> EndDeviceBoardAsync(int number) => StartAsync("node-mtd", number);

    /// <summary>Cuts the board's power, and gives it back: the same flash, and nothing else of before.</summary>
    public async Task<Board> RestartAsync(Board board)
    {
        await board.CutPowerAsync();
        return await StartAsync(board.Kind, board.Number);
    }

    private async Task<Board> StartAsync(string kind, int number)
    {
        Directory.CreateDirectory(_folder);
        var board = new Board(Path.Combine(await OpenThreadSimulation.FolderAsync(), kind), _folder, _number, speed, number);
        _boards.Add(board);
        return board;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var board in _boards)
        {
            await board.CutPowerAsync();
        }

        Scratch.Delete(_folder);
    }
}

/// <summary>One simulated board, a run of node.c: a command in, its line out.</summary>
internal sealed class Board
{
    private readonly Process _process;

    private readonly Task<string> _errors;

    public Board(string program, string folder, int air, int speed, int number)
    {
        Kind = Path.GetFileName(program);
        Number = number;
        var start = new ProcessStartInfo(program, ["-s", $"{speed}", $"{number}"])
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["PORT_OFFSET"] = $"{air}";
        _process = Process.Start(start) ?? throw new InvalidOperationException($"'{program}' did not start.");
        _errors = _process.StandardError.ReadToEndAsync();
    }

    public string Kind { get; }

    public int Number { get; }

    /// <summary>The line the board gives for <paramref name="command"/> (node.c's top has them), at most four minutes later.</summary>
    public async Task<string> AskAsync(string command)
    {
        await _process.StandardInput.WriteLineAsync(command);
        await _process.StandardInput.FlushAsync();
        return await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(4))
            ?? throw new XunitException($"Board {Number} stopped at '{command}': {await _errors}");
    }

    /// <summary>Makes a network of this name, which takes a few seconds, and gives its credentials as hex digits.</summary>
    public async Task<string> CreateAsync(string name = "home")
    {
        Assert.Equal("1 0", await AskAsync($"create {name} 60000"));
        Assert.Equal("4", await AskAsync("state"));
        return await ExportAsync();
    }

    /// <summary>The credentials the board keeps, as hex digits.</summary>
    public async Task<string> ExportAsync()
    {
        var words = (await AskAsync("export")).Split(' ');
        Assert.Equal($"{words[2].Length / 2} 0", $"{words[0]} {words[1]}");
        return words[2];
    }

    /// <summary>Keeps these credentials and joins their network in this role (ThreadRole's number).</summary>
    public async Task JoinAsync(string credentials, int role)
    {
        Assert.Equal("1 0", await AskAsync("import " + credentials));
        Assert.Equal("1 0", await AskAsync($"join {role} 60000"));
    }

    public Task<string> AddressAsync() => AskAsync("address");

    /// <summary>
    /// Sends <paramref name="hex"/> from this board to <paramref name="other"/>'s port again and again, a second apart, until
    /// it arrives: a radio may lose one, and the first ones after a power cut often are.
    /// </summary>
    public async Task ReachAsync(Board other, int port, string hex, int seconds = 60)
    {
        var to = await other.AddressAsync();
        for (var i = 0; i < seconds; i++)
        {
            await AskAsync($"send {to} {port} {hex}");
            var came = await other.AskAsync("receive 1000");
            if (came != "-1")
            {
                Assert.EndsWith(" " + hex, came, StringComparison.Ordinal);
                return;
            }
        }

        Assert.Fail($"No message of board {Number} reached board {other.Number} in {seconds} seconds.");
    }

    public async Task CutPowerAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            await _process.WaitForExitAsync();
        }
    }
}

/// <summary>A test on OpenThread's simulated radio; skipped, with the reason, where it cannot be built.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionFactDiscoverer", "ChipSharp.Tests")]
public sealed class OpenThreadFactAttribute : FactAttribute
{
    public OpenThreadFactAttribute()
    {
        if (OpenThreadSimulation.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>Like <see cref="OpenThreadFactAttribute"/>, for a test that runs once per case.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class OpenThreadTheoryAttribute : TheoryAttribute
{
    public OpenThreadTheoryAttribute()
    {
        if (OpenThreadSimulation.Missing is { } reason)
        {
            Skip = reason;
        }
    }
}

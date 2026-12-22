using System.Diagnostics;
using System.Globalization;
using System.Text;

using ChipSharp.Simulators.Renode.Logging;

namespace RenodeDiff;

/// <summary>
/// The Renode model differentials (tools/chipsim-diff/renode/README.md). Commands:
/// <list type="bullet">
/// <item><c>run [names] [--renode FILE] [--jobs N] [--keep] [--coarse]</c>: each steps file (all of steps/, or those
/// named) through Renode and through the port, compared line by line; a line a run, a total, exit 0 when no run differs
/// (--coarse: the framework runs with the port's alarms rounded to 62.5 ns).</item>
/// <item><c>port STEPS OUT [RENODELOG] [--renode FILE] [--coarse]</c>: the C# side alone (a replayed steps file's from
/// Renode's log).</item>
/// <item><c>script STEPS RESC LOG</c>: the Renode script alone (Renode writes LOG; a cfg steps file writes its platform
/// beside RESC).</item>
/// <item><c>compare STEPS RENODE PORT</c>: compares two outputs.</item>
/// <item><c>list</c>: the steps files.</item>
/// </list>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Logger.Output = null;
        try
        {
            var options = Options.Parse(args);
            return options.Command switch
            {
                "run" => RunAll(options),
                "port" => Port(options),
                "script" => Script(options),
                "compare" => Compare(options),
                "list" => List(options),
                _ => Usage(),
            };
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or FileNotFoundException)
        {
            Console.Error.WriteLine("renodediff: " + e.Message);
            return 2;
        }
    }

    private static int Usage()
    {
        Console.WriteLine("""
            renodediff run [names] [--renode FILE] [--jobs N] [--keep] [--coarse]   each differential in Renode and the port, compared
            renodediff port STEPS OUT [RENODELOG] [--renode FILE] [--coarse]   the C# side of one steps file (a replay: of Renode's log)
            renodediff script STEPS RESC LOG                               the Renode script of one steps file
            renodediff compare STEPS RENODE PORT                           compares Renode's output with the port's
            renodediff list                                                the steps files
            """);
        return 2;
    }

    /// <summary>The tool's folder (tools/chipsim-diff/renode), found from the runner's own place.</summary>
    private static string ToolRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "renode", "recorder.py")) && Directory.Exists(Path.Combine(folder.FullName, "steps")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidDataException("the tool's folder (tools/chipsim-diff/renode) was not found above " + AppContext.BaseDirectory);
    }

    private static IEnumerable<string> StepsFiles(string root) =>
        Directory.GetFiles(Path.Combine(root, "steps"), "*.steps", SearchOption.AllDirectories)
            .OrderBy(f => Path.GetRelativePath(Path.Combine(root, "steps"), f).Replace('\\', '/'), StringComparer.Ordinal);

    private static string Name(string root, string file) =>
        Path.ChangeExtension(Path.GetRelativePath(Path.Combine(root, "steps"), file), null).Replace('\\', '/');

    private static string Kind(string stepsFile) =>
        File.ReadLines(stepsFile).Select(l => l.Trim()).First(l => l.Length > 0 && !l.StartsWith('#')).Split(' ')[0];

    // a framework run (cfg ...): the monitor's output, step by step
    private static bool IsMonitor(string stepsFile) => Kind(stepsFile) == "cfg";

    // a replayed run (replay BOARD): the port replays Renode's log
    private static bool IsReplay(string stepsFile) => Kind(stepsFile) == "replay";

    private static int List(Options options)
    {
        var root = ToolRoot();
        foreach (var file in StepsFiles(root))
        {
            Console.WriteLine(Name(root, file));
        }

        return 0;
    }

    private static int Script(Options options)
    {
        var (steps, resc, log) = (Path.GetFullPath(options.Positional(0)), Path.GetFullPath(options.Positional(1)), Path.GetFullPath(options.Positional(2)));
        var root = ToolRoot();
        File.WriteAllText(resc, IsMonitor(steps)
            ? MonitorRun.Script(steps, Path.ChangeExtension(resc, ".repl"), root)
            : IsReplay(steps) ? TraceRun.ReplayScript(steps, log, root) : TraceRun.Script(steps, log, root));
        return 0;
    }

    private static int Port(Options options)
    {
        var (steps, output) = (Path.GetFullPath(options.Positional(0)), Path.GetFullPath(options.Positional(1)));
        var root = ToolRoot();
        if (IsMonitor(steps))
        {
            File.WriteAllText(output, MonitorRun.Run(steps, options.Coarse));
        }
        else if (IsReplay(steps))
        {
            TraceRun.Replay(steps, Path.GetFullPath(options.Positional(2)), output, RenodeFolder(options), root);
        }
        else
        {
            TraceRun.Run(steps, output, RenodeFolder(options), root);
        }

        return 0;
    }

    private static int Compare(Options options)
    {
        var steps = Path.GetFullPath(options.Positional(0));
        var result = CompareFiles(steps, options.Positional(1), options.Positional(2), out var report, out var late);
        Console.Write(report);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{result.Lines} lines, {result.Identical} identical, {late} late in Renode by {Tolerance} ns or less, {result.Different} different"));
        return result.Different == 0 ? 0 : 1;
    }

    /// <summary>
    /// How late Renode may log an event a model makes inside a run (a watched line's change, a byte sent, a device's call,
    /// the machine's reset): its virtual time reads up to a few nanoseconds late within the CPU's quantum (the contract,
    /// docs/contributing/chipsim-arm.md). Such a line is counted apart, never as identical.
    /// </summary>
    private const long Tolerance = 10;

    // the same event, Renode's time later than the port's by at most Tolerance
    private static bool Late(string renode, string port)
    {
        var (rt, re) = Split(renode);
        var (pt, pe) = Split(port);
        return re == pe && rt is long r && pt is long p && r > p && r - p <= Tolerance
            && re.Split(' ')[0] is "g" or "tx" or "dev" or "mreset";
    }

    private static (long? Time, string Event) Split(string line)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 && long.TryParse(line.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out var time)
            ? (time, line[(space + 1)..])
            : (null, line);
    }

    private static (int Lines, int Identical, int Different) CompareFiles(string steps, string renodeFile, string portFile, out string report) =>
        CompareFiles(steps, renodeFile, portFile, out report, out _);

    private static (int Lines, int Identical, int Different) CompareFiles(string steps, string renodeFile, string portFile, out string report, out int late)
    {
        List<string> renode, port;
        if (IsMonitor(steps))
        {
            renode = MonitorRun.Canonical(File.ReadAllText(renodeFile), renode: true);
            port = MonitorRun.Canonical(File.ReadAllText(portFile), renode: false);
        }
        else
        {
            renode = File.Exists(renodeFile) ? [.. File.ReadAllLines(renodeFile)] : [];
            port = [.. File.ReadAllLines(portFile)];
        }

        var text = new StringBuilder();
        var identical = 0;
        var different = 0;
        late = 0;
        var lines = Math.Max(renode.Count, port.Count);
        for (var i = 0; i < lines; i++)
        {
            var a = i < renode.Count ? renode[i] : "<none>";
            var b = i < port.Count ? port[i] : "<none>";
            if (a == b)
            {
                identical++;
                continue;
            }

            if (Late(a, b))
            {
                late++;
                continue;
            }

            different++;
            if (different <= 10)
            {
                text.Append(CultureInfo.InvariantCulture, $"  line {i + 1}:\n    renode: {a}\n    port:   {b}\n");
            }
        }

        if (renode.Count == 0)
        {
            text.Append("  Renode wrote nothing: see its console output (renode.out)\n");
        }

        report = text.ToString();
        return (lines, identical, different);
    }

    private static int RunAll(Options options)
    {
        var root = ToolRoot();
        var renode = RenodeProgram(options);
        var renodeFolder = Path.GetDirectoryName(renode)!;
        var files = StepsFiles(root).ToList();
        if (options.Names.Count > 0)
        {
            files = files.Where(f => options.Names.Any(n => Name(root, f) == n || Name(root, f).StartsWith(n + "/", StringComparison.Ordinal))).ToList();
            if (files.Count == 0)
            {
                throw new ArgumentException("no steps file is named " + string.Join(", ", options.Names));
            }
        }

        var output = Path.Combine(root, "out");
        Directory.CreateDirectory(output);
        var config = Path.Combine(output, "renode.config");
        File.WriteAllText(config, $"""
            [general]
            history-path = {Path.Combine(output, "history")}
            terminal = Termsharp
            compiler-cache-enabled = False
            serialization-mode = Generated
            use-synchronous-logging = False
            always-log-machine-name = False
            collapse-repeated-log-entries = True
            log-timestamps-type = Host
            log-history-limit = 1000
            store-table-bits = 41
            [monitor]
            repeat-last-by-default = False
            number-format = Hexadecimal
            consume-exceptions-from-command = True
            break-script-on-exception = True
            [plugins]
            enabled-plugins =
            [translation]
            min-tb-size = 33554432
            max-tb-size = 536870912

            """.Replace("\r\n", "\n", StringComparison.Ordinal));
        Console.WriteLine($"Renode: {renode}");
        var results = new (string Name, int Lines, int Identical, int Late, int Different, string Report, TimeSpan Time)[files.Count];
        var clock = Stopwatch.StartNew();
        Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = options.Jobs }, i =>
        {
            var started = Stopwatch.StartNew();
            var name = Name(root, files[i]);
            var folder = Path.Combine(output, "runs", name);
            Directory.CreateDirectory(folder);
            var steps = files[i];
            var monitor = IsMonitor(steps);
            var replay = IsReplay(steps);
            var resc = Path.Combine(folder, "renode.resc");
            var renodeLog = Path.Combine(folder, "renode.log");
            var renodeOut = Path.Combine(folder, "renode.out");
            var portLog = Path.Combine(folder, "port.log");
            File.Delete(renodeLog);
            File.WriteAllText(resc, monitor
                ? MonitorRun.Script(steps, Path.Combine(folder, "platform.repl"), root)
                : replay ? TraceRun.ReplayScript(steps, renodeLog, root) : TraceRun.Script(steps, renodeLog, root));
            RunRenode(renode, config, resc, renodeOut, hideLog: monitor);
            try
            {
                if (monitor)
                {
                    File.WriteAllText(portLog, MonitorRun.Run(steps, options.Coarse));
                }
                else if (replay)
                {
                    TraceRun.Replay(steps, renodeLog, portLog, renodeFolder, root);
                }
                else
                {
                    TraceRun.Run(steps, portLog, renodeFolder, root);
                }
            }
            catch (Exception e)
            {
                // the port's side stopped: what it wrote is compared, and the exception follows it
                File.AppendAllText(portLog, $"runner exception: {e}\n");
            }

            var (lines, identical, different) = CompareFiles(steps, monitor ? renodeOut : renodeLog, portLog, out var report, out var late);
            results[i] = (name, lines, identical, late, different, report, started.Elapsed);
            lock (results)
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{name}: {lines} lines, {identical} identical{(late > 0 ? $", {late} late in Renode by {Tolerance} ns or less" : "")}{(different > 0 ? $", {different} different" : "")} ({started.Elapsed.TotalSeconds:F0} s)"));
                Console.Write(report);
            }

            if (different == 0 && !options.Keep)
            {
                Directory.Delete(folder, recursive: true);
            }
        });

        var total = results.Sum(r => r.Lines);
        var same = results.Sum(r => r.Identical);
        var lateLines = results.Sum(r => r.Late);
        var failed = results.Count(r => r.Different > 0);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{files.Count} differentials, {total} lines: {same} identical, {lateLines} late in Renode by {Tolerance} ns or less, {total - same - lateLines} different; {files.Count - failed} runs without a difference, {failed} with ({clock.Elapsed.TotalSeconds:F0} s)"));
        return failed == 0 ? 0 : 1;
    }

    private static void RunRenode(string renode, string config, string resc, string console, bool hideLog)
    {
        var start = new ProcessStartInfo(renode)
        {
            WorkingDirectory = Path.GetDirectoryName(renode)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        // a monitor run's output is the console's: Renode's log lines, written from threads of their own, would break
        // into it
        foreach (var argument in new[] { "--disable-gui", "--plain", "--console" }.Concat(hideLog ? ["--hide-log"] : [])
            .Concat(["--config", config, resc]))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill(entireProcessTree: true);
        }

        File.WriteAllText(console, stdout.Result + stderr.Result);
    }

    private static string RenodeFolder(Options options) => Path.GetDirectoryName(RenodeProgram(options))!;

    /// <summary>
    /// Renode 1.17.1: --renode, else CHIPSHARP_RENODE (the program, or its folder), else renode on the PATH, else the one
    /// <c>chipsharp setup</c> installs (its tools folder: CHIPSHARP_TOOLS, else %LOCALAPPDATA%\ChipSharp\tools, elsewhere
    /// $XDG_DATA_HOME/ChipSharp/tools, else ~/.local/share/ChipSharp/tools; its renode-1.17.1 folder).
    /// </summary>
    private static string RenodeProgram(Options options)
    {
        var file = OperatingSystem.IsWindows() ? "renode.exe" : "renode";
        string? Program(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            path = path.Trim().Trim('"');
            path = Directory.Exists(path) ? Path.Combine(path, file) : path;
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }

        if (options.Renode is { } given)
        {
            return Program(given) ?? throw new FileNotFoundException("Renode is not at " + given);
        }

        if (Environment.GetEnvironmentVariable("CHIPSHARP_RENODE") is { Length: > 0 } set)
        {
            return Program(set) ?? throw new FileNotFoundException("CHIPSHARP_RENODE names no Renode: " + set);
        }

        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Program(Path.Combine(folder.Trim('"'), file)) is { } onPath)
            {
                return onPath;
            }
        }

        var tools = Environment.GetEnvironmentVariable("CHIPSHARP_TOOLS") is { Length: > 0 } root
            ? root
            : OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", "ChipSharp", "tools")
                : Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data
                    ? data
                    : Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "", ".local", "share"), "ChipSharp", "tools");
        return Program(Path.Combine(tools, "renode-1.17.1"))
            ?? throw new FileNotFoundException("Renode 1.17.1 was not found (--renode, CHIPSHARP_RENODE, the PATH, " +
                tools + "): install it with chipsharp setup (see the README)");
    }

    private sealed class Options
    {
        public string Command { get; private set; } = "";
        public List<string> Names { get; } = [];
        public string? Renode { get; private set; }
        public int Jobs { get; private set; } = 3;
        public bool Keep { get; private set; }
        public bool Coarse { get; private set; }

        public string Positional(int index) =>
            index < Names.Count ? Names[index] : throw new ArgumentException($"{Command}: argument {index + 1} is missing");

        public static Options Parse(string[] args)
        {
            var options = new Options { Command = args.Length > 0 ? args[0] : "" };
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                case "--renode":
                    options.Renode = args[++i];
                    break;
                case "--jobs":
                    options.Jobs = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--keep":
                    options.Keep = true;
                    break;
                case "--coarse":
                    options.Coarse = true;
                    break;
                default:
                    options.Names.Add(args[i]);
                    break;
                }
            }

            return options;
        }
    }
}

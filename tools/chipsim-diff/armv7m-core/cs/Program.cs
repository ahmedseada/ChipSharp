// The ARMv7-M core differential (README.md): the shared Cortex-M core with an ARMv7-M profile against Renode 1.17.1's
// own CPU, the same cases on both, the state compared after every step. Each command is a part of it; `diff` runs them
// all.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ArmV7MDiff;

internal static class Program
{
    private const string Usage = """
        usage: armv7mdiff <command> ...
          gen <suite> <seed> <count> <cases.txt>     write cases (suites: README.md)
          run <cases.txt> <trace.txt>                the C# core on the cases
          renode <cases.txt> <trace.txt>             Renode's CPU on the cases (one Renode for each CPU)
          compare <renode.txt> <chipsim.txt>         the traces, case by case: the first difference of each
          diff <suite> [--seed S] [--count N] [--cases N]   gen, renode, run and compare, N cases a batch

        """;

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.Write(Usage);
            return 2;
        }

        var rest = args[1..];
        switch (args[0])
        {
            case "gen":
                Generator.Write(rest[0], int.Parse(rest[1], CultureInfo.InvariantCulture),
                    int.Parse(rest[2], CultureInfo.InvariantCulture), rest[3]);
                return 0;
            case "run":
                return CoreRun.Run(rest);
            case "renode":
                return RunRenode(rest[0], rest[1]);
            case "compare":
                return Compare.Run(rest[0], rest[1], Console.Out);
            case "diff":
                return Diff(rest);
            default:
                Console.Error.Write(Usage);
                return 2;
        }
    }

    // gen, renode, run, compare: in out/<suite>-<seed>/
    private static int Diff(string[] args)
    {
        var suite = args[0];
        var seed = 1;
        var count = 50;
        for (var i = 1; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--seed":
                    seed = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
                    break;
                case "--count":
                    count = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
                    break;
            }
        }

        var folder = Path.Combine(Tools.OutFolder, $"{suite}-{seed}");
        Directory.CreateDirectory(folder);
        var cases = Path.Combine(folder, "cases.txt");
        var started = Stopwatch.StartNew();
        Generator.Write(suite, seed, count, cases);
        var renode = Path.Combine(folder, "renode.txt");
        var chipsim = Path.Combine(folder, "chipsim.txt");
        var renodeRun = Task.Run(() => RunRenode(cases, renode));
        CoreRun.Run([cases, chipsim]);
        if (renodeRun.Result != 0)
        {
            return 1;
        }

        using var report = new StreamWriter(Path.Combine(folder, "report.txt"), false, new UTF8Encoding(false)) { NewLine = "\n" };
        var result = Compare.Run(renode, chipsim, report);
        report.Flush();
        Console.WriteLine($"{suite} seed {seed}: {File.ReadLines(Path.Combine(folder, "report.txt")).Last()} ({started.Elapsed.TotalSeconds:F0} s)");
        return result;
    }

    // Renode, once for each CPU the cases have, running step.py (errors alone logged: the random programs reach
    // unmapped addresses, which Renode would log one by one); the traces put together in the cases' order.
    private static int RunRenode(string casesPath, string tracePath)
    {
        var cases = Case.Read(casesPath);
        var cpus = cases.Select(c => c.Cpu).Distinct().ToList();
        var parts = new Dictionary<string, string>();
        var runs = cpus.Select(cpu => Task.Run(() =>
        {
            var part = tracePath + "." + cpu;
            var count = cases.Count(c => c.Cpu == cpu);
            File.Delete(part);
            File.Delete(part + ".log");
            for (var done = 0; done < count;)
            {
                var piece = part + "." + done.ToString(CultureInfo.InvariantCulture);
                RunRenodeOnce(casesPath, piece, cpu, done);
                // a model that threw ends Renode: its case ends where the trace does, and Renode starts again after it
                var lines = File.Exists(piece) ? File.ReadAllLines(piece).ToList() : [];
                var finished = lines.Count > 0 && lines[^1] == "END";
                var ran = lines.Count(line => line.StartsWith("CASE ", StringComparison.Ordinal));
                if (!finished)
                {
                    if (lines.Count > 0 && lines[^1].StartsWith("ERROR", StringComparison.Ordinal))
                    {
                        File.AppendAllLines(part, lines);
                        break;
                    }

                    lines.Add("X the NVIC threw");
                }
                else
                {
                    lines.RemoveAt(lines.Count - 1);
                }

                File.AppendAllLines(part, lines);
                File.AppendAllText(part + ".log", File.ReadAllText(piece + ".log"));
                File.Delete(piece);
                File.Delete(piece + ".log");
                if (ran == 0)
                {
                    break;
                }

                done += ran;
            }

            lock (parts)
            {
                parts[cpu] = part;
            }
        })).ToArray();
        Task.WaitAll(runs);

        // each part's blocks by case name
        var blocks = new Dictionary<string, List<string>>();
        var failed = false;
        foreach (var part in parts.Values)
        {
            List<string>? block = null;
            foreach (var line in File.ReadLines(part))
            {
                if (line.StartsWith("CASE ", StringComparison.Ordinal))
                {
                    blocks[line[5..]] = block = [line];
                }
                else if (line.StartsWith("ERROR", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("renode: " + line);
                    failed = true;
                }
                else if (line != "END")
                {
                    block?.Add(line);
                }
            }
        }

        using var writer = new StreamWriter(tracePath, false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var c in cases)
        {
            if (blocks.TryGetValue(c.Name, out var block))
            {
                foreach (var line in block)
                {
                    writer.WriteLine(line);
                }
            }
            else
            {
                writer.WriteLine("CASE " + c.Name);
                writer.WriteLine("MISSING");
                failed = true;
            }
        }

        writer.WriteLine("END");
        return failed ? 1 : 0;
    }

    // one Renode, on the CPU's cases from the skip-th on
    private static void RunRenodeOnce(string casesPath, string part, string cpu, int skip)
    {
        var folder = Tools.RenodeScripts;
        var start = new ProcessStartInfo(Tools.Renode)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[]
            {
                "--disable-gui", "--console", "-e",
                $"logLevel 3; python \"execfile('{Path.Combine(folder, "step.py")}')\"; quit",
            })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["ARMV7M_CASES"] = Path.GetFullPath(casesPath);
        start.Environment["ARMV7M_TRACE"] = Path.GetFullPath(part);
        start.Environment["ARMV7M_CPU"] = cpu;
        start.Environment["ARMV7M_SCRIPTS"] = folder;
        start.Environment["ARMV7M_SKIP"] = skip.ToString(CultureInfo.InvariantCulture);
        // standard input stays open: at its end Renode's console would quit while step.py runs
        using var process = Process.Start(start)!;
        var log = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        File.WriteAllText(part + ".log", log.Result + errors.Result);
    }
}

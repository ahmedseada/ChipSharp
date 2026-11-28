using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Tests.Pico;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// The measurement command, a tool of the test project (a command, not a test: the suite only checks that it works, in
/// <see cref="MeasurementTests"/>). After <c>dotnet build -c Release</c>:
/// <code>
/// dotnet tests\ChipSharp.Tests\bin\Release\net10.0\ChipSharp.Tests.dll measure [--engines native,interpreter,hybrid]
///     [--chips host,pico,uno,stm8,esp32c5,ch32v003] [--programs &lt;regex&gt;] [--out &lt;folder&gt;] [--jobs &lt;n&gt;]
///     [--with &lt;measurements.csv&gt;] [--keep] [--summary-only]
/// </code>
/// It measures every program (the conformance corpora and the examples) on every chip with every engine given (default:
/// native) and writes, into --out (default: measurements\ in the repository, which git ignores), measurements.csv (a row
/// each, <see cref="Measurement"/>), methods.csv (the functions that took the most cycles, each run's) and summary.md
/// (<see cref="MeasurementSummary"/>). --with adds the rows of an earlier run (those measured now win): measure the
/// interpreter alone later and compare it with the native baseline. --summary-only writes summary.md again from --with's
/// rows, measuring nothing. --keep keeps each build's and run's files in the scratch folder it names.
/// </summary>
internal static class MeasureCommand
{
    public const string Usage = """
        Usage: ChipSharp.Tests.dll measure [--engines native,interpreter,hybrid] [--chips host,pico,uno,stm8,esp32c5,ch32v003]
                                           [--programs <regex>] [--out <folder>] [--jobs <n>] [--with <measurements.csv>]
                                           [--keep] [--summary-only]
        """;

    public static async Task<int> RunAsync(string[] arguments, TextWriter output, TextWriter errors)
    {
        var engines = new List<IMeasureEngine> { MeasureEngines.Get("native") };
        IReadOnlyList<MeasureChip> chips = MeasureChip.All;
        Regex? filter = null;
        var folder = Path.Combine(Repository.Root, "measurements");
        var jobs = Math.Max(1, Environment.ProcessorCount / 2);
        string? with = null;
        var (keep, summaryOnly) = (false, false);
        try
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                string Value() => ++i < arguments.Length ? arguments[i] : throw new ArgumentException($"{arguments[i - 1]} needs a value.");
                switch (arguments[i])
                {
                    case "--engines":
                        engines = [.. Value().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(MeasureEngines.Get)];
                        break;
                    case "--chips":
                        chips = [.. Value().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(MeasureChip.Get)];
                        break;
                    case "--programs":
                        filter = new Regex(Value(), RegexOptions.IgnoreCase);
                        break;
                    case "--out":
                        folder = Path.GetFullPath(Value());
                        break;
                    case "--jobs":
                        jobs = int.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "--with":
                        with = Path.GetFullPath(Value());
                        break;
                    case "--keep":
                        keep = true;
                        break;
                    case "--summary-only":
                        summaryOnly = true;
                        break;
                    default:
                        throw new ArgumentException($"unknown option '{arguments[i]}'.");
                }
            }
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            await errors.WriteLineAsync($"measure: {e.Message}");
            await errors.WriteLineAsync(Usage);
            return 2;
        }

        var earlier = with is null ? [] : Measurement.ReadCsv(await File.ReadAllTextAsync(with));
        IReadOnlyList<Measurement> rows = earlier;
        if (!summaryOnly)
        {
            var programs = MeasureProgram.All.Where(p => filter is null || filter.IsMatch(p.Name)).ToList();
            var scratch = Path.Combine(Path.GetTempPath(), "chipsharp-measure", Guid.NewGuid().ToString("N"));
            await output.WriteLineAsync($"measuring {programs.Count} programs on {string.Join(", ", chips)} with " +
                $"{string.Join(", ", engines.Select(e => e.Name))}, {jobs} at a time{(keep ? $", keeping the files in {scratch}" : "")}");
            Directory.CreateDirectory(folder);
            await using var log = new StreamWriter(Path.Combine(folder, "progress.log"), append: false);
            try
            {
                var measured = await MeasureAsync(programs, chips, engines, scratch, jobs, keep, line =>
                {
                    lock (log)
                    {
                        output.WriteLine(line);
                        log.WriteLine(line);
                        log.Flush();
                    }
                });
                var now = measured.Select(r => (r.Program, r.Chip, r.Engine)).ToHashSet();
                rows = [.. earlier.Where(r => !now.Contains((r.Program, r.Chip, r.Engine))), .. measured];
            }
            finally
            {
                if (!keep)
                {
                    Support.Scratch.Delete(scratch);
                }
            }
        }

        Write(rows, folder);
        await output.WriteLineAsync($"wrote {Path.Combine(folder, "measurements.csv")}, methods.csv and summary.md ({rows.Count} rows)");
        return 0;
    }

    /// <summary>Measures each program on each chip it runs on with each engine, <paramref name="jobs"/> at a time; in a stable order.</summary>
    public static async Task<IReadOnlyList<Measurement>> MeasureAsync(IReadOnlyList<MeasureProgram> programs,
        IReadOnlyList<MeasureChip> chips, IReadOnlyList<IMeasureEngine> engines, string scratch, int jobs, bool keep,
        Action<string>? log)
    {
        var measurer = new Measurer(scratch) { KeepFiles = keep };
        var work = programs.SelectMany(p => chips.Where(p.RunsOn).Select(c => (Program: p, Chip: c))).ToList();
        var rows = new ConcurrentBag<Measurement>();
        var done = 0;
        await Parallel.ForEachAsync(work, new ParallelOptions { MaxDegreeOfParallelism = jobs }, async (job, _) =>
        {
            foreach (var engine in engines)
            {
                Measurement row;
                try
                {
                    row = await measurer.MeasureAsync(job.Program, job.Chip, engine);
                }
                catch (Exception e)
                {
                    row = new Measurement
                    {
                        Program = job.Program.Name, Kind = job.Program.IsExample ? "example" : "corpus", Chip = job.Chip.Name,
                        Engine = engine.Name, Status = Measurement.BuildFailed, ClockHz = job.Chip.ClockHz,
                        Reason = $"{e.GetType().Name}: {string.Join(' ', e.Message.Split('\n').Take(2).Select(l => l.Trim()))}",
                    };
                }

                rows.Add(row);
                var count = Interlocked.Increment(ref done);
                var what = row.Status == Measurement.Ok
                    ? string.Create(CultureInfo.InvariantCulture, $"flash {row.Flash}, compute {row.ComputeCycles}")
                    : row.Reason;
                log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                    $"[{count,5}/{work.Count * engines.Count}] {row.Chip,-8} {row.Engine,-11} {row.Status,-13} {row.Program}  {what}"));
            }
        });

        var programOrder = programs.Select((p, i) => (p.Name, i)).ToDictionary(p => p.Name, p => p.i);
        var chipOrder = MeasureChip.All.Select((c, i) => (c.Name, i)).ToDictionary(c => c.Name, c => c.i);
        var engineOrder = engines.Select((e, i) => (e.Name, i)).ToDictionary(e => e.Name, e => e.i);
        return [.. rows.OrderBy(r => programOrder[r.Program]).ThenBy(r => chipOrder[r.Chip]).ThenBy(r => engineOrder[r.Engine])];
    }

    /// <summary>Writes measurements.csv, methods.csv and summary.md into <paramref name="folder"/>.</summary>
    public static void Write(IReadOnlyList<Measurement> rows, string folder)
    {
        Directory.CreateDirectory(folder);
        var csv = new StringBuilder().AppendLine(Measurement.Header);
        foreach (var row in rows)
        {
            csv.AppendLine(row.ToCsv());
        }

        File.WriteAllText(Path.Combine(folder, "measurements.csv"), csv.ToString());

        var methods = new StringBuilder().AppendLine("Program,Chip,Engine,Function,Program's own,Cycles,Share of the window");
        foreach (var row in rows.Where(r => r.TopFunctions.Count > 0))
        {
            foreach (var (function, cycles, own) in row.TopFunctions)
            {
                methods.AppendLine(string.Join(',', Measurement.Quote(row.Program), row.Chip, row.Engine, Measurement.Quote(function),
                    own ? "yes" : "no", cycles.ToString(CultureInfo.InvariantCulture),
                    (row.WindowCycles > 0 ? (double)cycles / row.WindowCycles : 0).ToString("0.0000", CultureInfo.InvariantCulture)));
            }
        }

        File.WriteAllText(Path.Combine(folder, "methods.csv"), methods.ToString());

        var engines = string.Join(", ", rows.Select(r => r.Engine).Distinct());
        File.WriteAllText(Path.Combine(folder, "summary.md"), MeasurementSummary.Write(rows, $"ChipSharp measurements: {engines}"));
    }
}

/// <summary>
/// The test project's entry point (the test SDK's own is turned off): <c>dotnet ChipSharp.Tests.dll measure ...</c> runs
/// <see cref="MeasureCommand"/>. The test runner never calls it.
/// </summary>
internal static class TestProjectMain
{
    public static async Task<int> Main(string[] arguments)
    {
        if (arguments is ["measure", .. var rest])
        {
            return await MeasureCommand.RunAsync(rest, Console.Out, Console.Error);
        }

        await Console.Error.WriteLineAsync("This is ChipSharp's test project: run it with dotnet test. Its one command:");
        await Console.Error.WriteLineAsync(MeasureCommand.Usage);
        return 2;
    }
}

using System.Globalization;
using System.Text;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// The Markdown summary of a measurement run (summary.md): per chip and engine what was built and how big and fast it
/// is, what does not fit, the 10 largest and the 10 slowest, the chips against the Pico, and the engines against native
/// (the verdict's four questions, <see cref="EngineComparison"/>), or why an engine has no numbers yet.
/// </summary>
internal static class MeasurementSummary
{
    public static string Write(IReadOnlyList<Measurement> rows, string heading)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"# {heading}").AppendLine();
        text.AppendLine("""
            Sizes in bytes as the build reports them (flash: code, constants and the starting values of the variables; the ESP32-C5's
            image in its SRAM; the PC's .exe), split by ld.lld's map (SDCC's map and objects on the STM8S103) into the program's own
            code, constants and data, the runtime's, and an engine's VM and bytecode. Cycles are CPU cycles of the chip's simulated
            clock (Pico 125 MHz in rp2040js, Uno 16 MHz in avr8js, STM8S103 16 MHz, ESP32-C5 and CH32V003 48 MHz in chipsim), counted
            from the first instruction of `chipsharp_entry` (the start-up before it, the warm-up, is left out) to the end;
            **compute** cycles leave out the runtime's waits for the console, the serial ports and buses (the same bytes for every
            engine) and its delays. A *compute* program ends without waiting for time; a *timed* one waits (or is an example, run
            for a 2 s window with its circuit's devices). The PC has no simulated clock: its time is the fastest of three runs on
            the wall clock. Stack: the deepest the stack pointer went in the run. A program too big for a chip is linked with
            more memory to measure what it needs, and not run.
            """).AppendLine();

        var engines = rows.Select(r => r.Engine).Distinct().OrderBy(EngineOrder).ToList();
        var chips = MeasureChip.All.Where(c => rows.Any(r => r.Chip == c.Name)).ToList();
        foreach (var engine in engines)
        {
            var mine = rows.Where(r => r.Engine == engine).ToList();
            if (!mine.Any(r => r.Sized))
            {
                continue;
            }

            text.AppendLine(CultureInfo.InvariantCulture, $"## Per chip: {engine}").AppendLine();
            text.AppendLine("| Chip | Programs | Ran | Too big | Unsupported | Failed | Flash: median, max | Program's own (median) | Runtime (median) | Static RAM: median, max | Stack: median, max | Compute cycles: geomean, median (compute programs) | Start-up cycles (median) |");
            text.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var chip in chips)
            {
                var on = mine.Where(r => r.Chip == chip.Name).ToList();
                if (on.Count == 0)
                {
                    continue;
                }

                var sized = on.Where(r => r.Sized && r.Status != Measurement.TooBig).ToList();
                var ran = on.Where(r => r.Status == Measurement.Ok).ToList();
                var compute = ran.Where(r => r.RunClass == Measurement.Compute).ToList();
                var speed = chip.IsHost
                    ? $"{Number(EngineComparison.Geomean(compute.Select(r => r.WallMicroseconds)))} µs (wall), {Number(EngineComparison.Median(compute.Select(r => r.WallMicroseconds)))} µs"
                    : $"{Cycles(EngineComparison.Geomean(compute.Select(r => (double)r.ComputeCycles)))}, {Cycles(EngineComparison.Median(compute.Select(r => (double)r.ComputeCycles)))}";
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"| {chip.Name} | {on.Count} | {ran.Count} | {on.Count(r => r.Status == Measurement.TooBig)} | " +
                    $"{on.Count(r => r.Status == Measurement.Unsupported)} | " +
                    $"{on.Count(r => r.Status is Measurement.BuildFailed or Measurement.RunFailed or Measurement.NoTool)} | " +
                    $"{Bytes(EngineComparison.Median(sized.Select(r => (double)r.Flash)))}, {Bytes(sized.Select(r => r.Flash).DefaultIfEmpty().Max())} | " +
                    $"{(chip.IsHost ? "" : Bytes(EngineComparison.Median(sized.Select(r => (double)r.ProgramFlash))))} | " +
                    $"{(chip.IsHost ? "" : Bytes(EngineComparison.Median(sized.Select(r => (double)r.FlashRuntime))))} | " +
                    $"{(chip.IsHost ? "" : $"{Bytes(EngineComparison.Median(sized.Select(r => (double)r.RamStatic)))}, {Bytes(sized.Select(r => r.RamStatic).DefaultIfEmpty().Max())}")} | " +
                    $"{(chip.IsHost ? "" : $"{Bytes(EngineComparison.Median(ran.Select(r => (double)r.StackPeak)))}, {Bytes(ran.Select(r => r.StackPeak).DefaultIfEmpty().Max())}")} | " +
                    $"{speed} | {(chip.IsHost ? "" : Cycles(EngineComparison.Median(ran.Select(r => (double)r.StartupCycles))))} |");
            }

            text.AppendLine();
            WriteNotFitting(text, mine);
            WriteFailures(text, mine);
            WriteTimed(text, mine, chips);
            WriteLargestAndSlowest(text, mine, chips);
            if (engine == "native")
            {
                WriteAgainstPico(text, mine, chips);
            }
        }

        foreach (var engine in engines.Where(e => e != "native"))
        {
            WriteComparison(text, rows, engine, chips);
        }

        return text.ToString();
    }

    private static void WriteNotFitting(StringBuilder text, List<Measurement> rows)
    {
        var big = rows.Where(r => r.Status == Measurement.TooBig).OrderBy(r => ChipOrder(r.Chip)).ThenByDescending(r => r.Flash).ToList();
        text.AppendLine(CultureInfo.InvariantCulture, $"### What does not fit ({big.Count})").AppendLine();
        if (big.Count == 0)
        {
            text.AppendLine("Every program the chips take fits them.").AppendLine();
            return;
        }

        text.AppendLine("| Chip | Program | Flash needed | Of | Static RAM + stack kept | Of |").AppendLine("|---|---|---:|---:|---:|---:|");
        foreach (var row in big)
        {
            text.AppendLine(CultureInfo.InvariantCulture,
                $"| {row.Chip} | {row.Program} | {(row.Flash == 0 ? "?" : row.FlashOther == row.Flash ? "about " + Bytes(row.Flash) : Bytes(row.Flash))} | {Bytes(row.FlashSize)} | " +
                $"{(row.Flash > 0 && row.FlashOther != row.Flash ? Bytes(row.RamStatic + row.StackReserved + row.Heap) : "?")} | {Bytes(row.RamSize)} |");
        }

        text.AppendLine();
    }

    private static void WriteFailures(StringBuilder text, List<Measurement> rows)
    {
        var failed = rows.Where(r => r.Status is Measurement.BuildFailed or Measurement.RunFailed or Measurement.NoTool
            || (r.Status == Measurement.Ok && r.MatchesDotnet == "no")).OrderBy(r => ChipOrder(r.Chip)).ThenBy(r => r.Program, StringComparer.Ordinal).ToList();
        if (failed.Count == 0)
        {
            return;
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"### Failed, or printed otherwise than .NET ({failed.Count})").AppendLine();
        text.AppendLine("| Chip | Program | Status | Why |").AppendLine("|---|---|---|---|");
        foreach (var row in failed)
        {
            text.AppendLine(CultureInfo.InvariantCulture,
                $"| {row.Chip} | {row.Program} | {row.Status}{(row.MatchesDotnet == "no" ? ", prints otherwise" : "")} | {Cell(row.Reason)} |");
        }

        text.AppendLine();
    }

    private static void WriteTimed(StringBuilder text, List<Measurement> rows, List<MeasureChip> chips)
    {
        var timed = rows.Where(r => r.Status == Measurement.Ok && r.RunClass == Measurement.Timed && r.WindowMs > 0).ToList();
        if (timed.Count == 0)
        {
            return;
        }

        text.AppendLine("### Timed programs and examples: the CPU's load").AppendLine();
        text.AppendLine("Measured apart from the compute programs: the compute cycles of their window, as a share of the cycles the " +
            "window had. Saturated: busy all the window (a Main that spins while interrupts do the work), whatever the engine; " +
            "the load is of the others.").AppendLine();
        text.AppendLine("| Chip | Programs | Saturated | Window (median) | Compute cycles (median) | Load: median, max |").AppendLine("|---|---:|---:|---:|---:|---:|");
        foreach (var chip in chips)
        {
            var on = timed.Where(r => r.Chip == chip.Name).ToList();
            var loads = on.Where(r => !EngineComparison.Saturated(r)).Select(EngineComparison.Load).ToList();
            if (on.Count == 0)
            {
                continue;
            }

            text.AppendLine(CultureInfo.InvariantCulture,
                $"| {chip.Name} | {on.Count} | {on.Count(EngineComparison.Saturated)} | {Number(EngineComparison.Median(on.Select(r => r.WindowMs)))} ms | " +
                $"{Cycles(EngineComparison.Median(on.Where(r => !EngineComparison.Saturated(r)).Select(r => (double)r.ComputeCycles)))} | " +
                $"{Percent(EngineComparison.Median(loads))}, {Percent(loads.DefaultIfEmpty().Max())} |");
        }

        text.AppendLine();
    }

    private static void WriteLargestAndSlowest(StringBuilder text, List<Measurement> rows, List<MeasureChip> chips)
    {
        foreach (var chip in chips.Where(c => !c.IsHost))
        {
            var on = rows.Where(r => r.Chip == chip.Name).ToList();
            var largest = on.Where(r => r.Sized).OrderByDescending(r => r.Flash).Take(10).ToList();
            var slowest = on.Where(r => r.Status == Measurement.Ok && r.RunClass == Measurement.Compute)
                .OrderByDescending(r => r.ComputeCycles).Take(10).ToList();
            if (largest.Count == 0)
            {
                continue;
            }

            text.AppendLine(CultureInfo.InvariantCulture, $"### {chip.Name}: the 10 largest and the 10 slowest").AppendLine();
            text.AppendLine("| # | Largest | Flash | Program's own | Runtime | | Slowest (compute) | Compute cycles | Program's | Runtime's |");
            text.AppendLine("|---:|---|---:|---:|---:|---|---|---:|---:|---:|");
            for (var i = 0; i < Math.Max(largest.Count, slowest.Count); i++)
            {
                var big = i < largest.Count ? largest[i] : null;
                var slow = i < slowest.Count ? slowest[i] : null;
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"| {i + 1} | {big?.Program}{(big?.Status == Measurement.TooBig ? " (too big)" : "")} | {(big is null ? "" : Bytes(big.Flash))} | " +
                    $"{(big is null ? "" : Bytes(big.ProgramFlash))} | {(big is null ? "" : Bytes(big.FlashRuntime))} | | {slow?.Program} | " +
                    $"{(slow is null ? "" : Cycles(slow.ComputeCycles))} | {(slow is null ? "" : Cycles(slow.ProgramCycles))} | " +
                    $"{(slow is null ? "" : Cycles(slow.RuntimeCycles))} |");
            }

            text.AppendLine();
        }
    }

    private static void WriteAgainstPico(StringBuilder text, List<Measurement> rows, List<MeasureChip> chips)
    {
        var pico = rows.Where(r => r.Chip == "pico" && r.Status == Measurement.Ok).ToDictionary(r => r.Program);
        if (pico.Count == 0)
        {
            return;
        }

        text.AppendLine("### The chips against the Pico").AppendLine();
        text.AppendLine("Geometric means of the ratios, over the corpus programs that ran on both (compute cycles: the compute programs).").AppendLine();
        text.AppendLine("| Chip | Programs | Flash | Program's own flash | Compute cycles | Time (cycles / clock) |").AppendLine("|---|---:|---:|---:|---:|---:|");
        foreach (var chip in chips.Where(c => !c.IsHost && c.Name != "pico"))
        {
            var both = rows.Where(r => r.Chip == chip.Name && r.Status == Measurement.Ok && r.Kind == "corpus" && pico.ContainsKey(r.Program))
                .Select(r => (Chip: r, Pico: pico[r.Program])).ToList();
            if (both.Count == 0)
            {
                continue;
            }

            var compute = both.Where(p => p.Chip.RunClass == Measurement.Compute && p.Pico.RunClass == Measurement.Compute
                && p.Chip.ComputeCycles > 0 && p.Pico.ComputeCycles > 0).ToList();
            var cycles = EngineComparison.Geomean(compute.Select(p => (double)p.Chip.ComputeCycles / p.Pico.ComputeCycles));
            text.AppendLine(CultureInfo.InvariantCulture,
                $"| {chip.Name} | {both.Count} | {Ratio(EngineComparison.Geomean(both.Select(p => (double)p.Chip.Flash / p.Pico.Flash)))} | " +
                $"{Ratio(EngineComparison.Geomean(both.Where(p => p.Chip.ProgramFlash > 0 && p.Pico.ProgramFlash > 0).Select(p => (double)p.Chip.ProgramFlash / p.Pico.ProgramFlash)))} | " +
                $"{Ratio(cycles)} | {Ratio(cycles * 125_000_000.0 / chip.ClockHz)} |");
        }

        text.AppendLine();
    }

    private static void WriteComparison(StringBuilder text, IReadOnlyList<Measurement> rows, string engine, List<MeasureChip> chips)
    {
        text.AppendLine(CultureInfo.InvariantCulture, $"## {Capital(engine)} against native").AppendLine();
        var pairs = EngineComparison.Pairs(rows, engine).ToList();
        if (!pairs.Any(p => p.Engine.Sized))
        {
            var why = rows.FirstOrDefault(r => r.Engine == engine && r.Status == Measurement.NotAvailable)?.Reason ?? "no build of it was measured";
            text.AppendLine(CultureInfo.InvariantCulture,
                $"Not available: {why}. Once its builds exist, the same command measures it and answers here (a) the program size " +
                $"from which its build is smaller than native's, (b) the programs too big natively that fit with it, (c) its slowdown " +
                $"and (d) its RAM cost, chip by chip.").AppendLine();
            return;
        }

        text.AppendLine("### (a) The break-even: from which size of the program its build is the smaller").AppendLine();
        text.AppendLine("Fitted over the programs measured both ways: (its flash − native's) = fixed cost + slope × the program's own native flash.").AppendLine();
        text.AppendLine("| Chip | Programs | Fixed cost | Slope | Smaller from | VM (median) | Bytecode / native code (median) | Smaller now |").AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var chip in chips.Where(c => !c.IsHost))
        {
            if (EngineComparison.BreakEven(pairs, chip.Name) is { } b)
            {
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"| {chip.Name} | {b.Programs} | {Bytes(b.Intercept)} | {b.Slope:0.00} | " +
                    $"{(b.ProgramBytes is { } x ? (x == 0 ? "always" : Bytes(x) + " of native program") : "never")} | {Bytes(b.MedianVm)} | " +
                    $"{b.MedianBytecodeRatio:0.00} | {b.Smaller} |");
            }
        }

        text.AppendLine().AppendLine("### (b) Too big natively: does it fit with this engine?").AppendLine();
        var fitting = EngineComparison.NewlyFitting(pairs);
        if (fitting.Count == 0)
        {
            text.AppendLine("No program measured was too big natively.");
        }
        else
        {
            text.AppendLine("| Chip | Program | Native | This engine | Flash | Fits |").AppendLine("|---|---|---:|---:|---:|---|");
            foreach (var f in fitting)
            {
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"| {f.Chip} | {f.Program} | {Bytes(f.NativeFlash)} | {(f.EngineFlash > 0 ? Bytes(f.EngineFlash) : "?")} | {Bytes(f.FlashSize)} | {(f.EngineFits ? "yes" : "no")} |");
            }
        }

        text.AppendLine().AppendLine("### (c) The slowdown: its cycles over native's").AppendLine();
        text.AppendLine("Programs that ran to the end both ways, printing the same. Compute: all the computing (the program's and the runtime's); program: the program's own cycles (natively the C#, here the VM); timed: the compute cycles of a timed program's window.").AppendLine();
        text.AppendLine("| Chip | Kind | Programs | Geomean | Min | 25% | Median | 75% | Max |").AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var chip in chips)
        {
            foreach (var (kind, runClass, cycles) in new (string, string, Func<Measurement, double>)[]
                     {
                         ("compute", Measurement.Compute, r => chip.IsHost ? r.WallMicroseconds : r.ComputeCycles),
                         ("program", Measurement.Compute, r => r.ProgramCycles),
                         ("timed", Measurement.Timed, r => r.ComputeCycles),
                     })
            {
                if (EngineComparison.Slowdowns(pairs, chip.Name, runClass, cycles) is { } d)
                {
                    text.AppendLine(CultureInfo.InvariantCulture,
                        $"| {chip.Name} | {kind}{(chip.IsHost && kind == "compute" ? " (wall)" : "")} | {d.Count} | {Ratio(d.Geomean)} | {Ratio(d.Min)} | " +
                        $"{Ratio(d.P25)} | {Ratio(d.Median)} | {Ratio(d.P75)} | {Ratio(d.Max)} |");
                }
            }
        }

        text.AppendLine().AppendLine("### (d) The RAM cost: what more it takes than native").AppendLine();
        text.AppendLine("| Chip | Programs | Static RAM: median, most | Stack's deepest: median, most | No longer fit |").AppendLine("|---|---:|---:|---:|---:|");
        foreach (var chip in chips.Where(c => !c.IsHost))
        {
            if (EngineComparison.RamCosts(pairs, chip.Name) is { } r)
            {
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"| {chip.Name} | {r.Programs} | {Signed(r.MedianStatic)}, {Signed(r.MaxStatic)} | {Signed(r.MedianStack)}, {Signed(r.MaxStack)} | {r.NoLongerFit} |");
            }
        }

        text.AppendLine();
    }

    private static int EngineOrder(string engine) => engine switch { "native" => 0, "interpreter" => 1, "hybrid" => 2, _ => 3 };

    private static int ChipOrder(string chip) => MeasureChip.All.Select(c => c.Name).ToList().IndexOf(chip);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>"512 B", "3.4 KB", "1.20 MB".</summary>
    public static string Bytes(double bytes) => Math.Abs(bytes) switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes:0} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024:0.0} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024 * 1024):0.00} MB"),
    };

    private static string Signed(double bytes) => (bytes > 0 ? "+" : "") + Bytes(bytes);

    /// <summary>"950", "12.3 k", "4.56 M".</summary>
    public static string Cycles(double cycles) => cycles switch
    {
        < 10_000 => string.Create(CultureInfo.InvariantCulture, $"{cycles:0}"),
        < 10_000_000 => string.Create(CultureInfo.InvariantCulture, $"{cycles / 1000:0.0} k"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{cycles / 1_000_000:0.00} M"),
    };

    private static string Number(double value) => value.ToString(value < 100 ? "0.0" : "0", CultureInfo.InvariantCulture);

    private static string Ratio(double ratio) => ratio == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"{ratio:0.00}×");

    private static string Percent(double fraction) => string.Create(CultureInfo.InvariantCulture, $"{fraction * 100:0.0}%");

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);
}

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// The verdict's questions, answered from the measurements of an engine and of native on the same programs and chips:
/// (a) the program size from which the engine's build is the smaller (<see cref="BreakEven"/>), (b) the programs too big
/// natively that fit with it (<see cref="NewlyFitting"/>), (c) how much slower it computes (<see cref="Slowdowns"/>),
/// (d) how much more RAM it takes (<see cref="RamCosts"/>).
/// </summary>
internal static class EngineComparison
{
    /// <summary>
    /// The size where an engine's build becomes the smaller one, on one chip: over the programs measured both ways, the
    /// difference of the whole flash (engine less native) fitted as a line of the program's own native flash (its code,
    /// constants and starting values): <c>difference = Intercept + Slope * size</c>. The intercept is the fixed cost (the
    /// VM and what else the engine's runtime has more), the slope how much of each byte of code the bytecode saves (-1:
    /// all of it). <see cref="ProgramBytes"/> is where the line crosses 0: from there on the engine's build is smaller;
    /// 0 when it is smaller always, null when never (a slope of 0 or more).
    /// </summary>
    internal sealed record BreakEvenResult(string Chip, int Programs, double Intercept, double Slope, double? ProgramBytes,
        double MedianVm, double MedianBytecodeRatio, int Smaller);

    /// <summary>A program too big for a chip natively, and what it takes with the engine.</summary>
    internal sealed record Fitting(string Chip, string Program, long NativeFlash, long EngineFlash, long FlashSize, bool EngineFits);

    /// <summary>How the engine's cycles compare with native's, program by program on one chip: the ratios' distribution.</summary>
    internal sealed record Distribution(string Chip, int Count, double Geomean, double Min, double P25, double Median,
        double P75, double Max);

    /// <summary>What more RAM the engine takes on one chip: its variables and its stack's deepest point, the median and the most.</summary>
    internal sealed record RamCost(string Chip, int Programs, double MedianStatic, long MaxStatic, double MedianStack, long MaxStack,
        int NoLongerFit);

    /// <summary>Each program on each chip measured with both: native's measurement and the engine's.</summary>
    public static IEnumerable<(Measurement Native, Measurement Engine)> Pairs(IEnumerable<Measurement> rows, string engine)
    {
        var all = rows.ToList();
        var native = all.Where(r => r.Engine == "native").ToDictionary(r => (r.Program, r.Chip));
        return all.Where(r => r.Engine == engine && native.ContainsKey((r.Program, r.Chip)))
            .Select(r => (native[(r.Program, r.Chip)], r));
    }

    public static BreakEvenResult? BreakEven(IEnumerable<(Measurement Native, Measurement Engine)> pairs, string chip)
    {
        var points = pairs.Where(p => p.Native.Chip == chip && p.Native.Sized && p.Engine.Sized && p.Native.Flash > 0 && p.Engine.Flash > 0)
            .ToList();
        if (points.Count < 2)
        {
            return null;
        }

        var xs = points.Select(p => (double)p.Native.ProgramFlash).ToArray();
        var ys = points.Select(p => (double)(p.Engine.Flash - p.Native.Flash)).ToArray();
        var (meanX, meanY) = (xs.Average(), ys.Average());
        var spread = xs.Sum(x => (x - meanX) * (x - meanX));
        var slope = spread == 0 ? 0 : xs.Zip(ys).Sum(p => (p.First - meanX) * (p.Second - meanY)) / spread;
        var intercept = meanY - (slope * meanX);
        double? crossing = intercept <= 0 ? 0 : slope < 0 ? -intercept / slope : null;
        var ratios = points.Where(p => p.Native.FlashCode > 0)
            .Select(p => (double)p.Engine.FlashBytecode / p.Native.FlashCode).ToList();
        return new BreakEvenResult(chip, points.Count, intercept, slope, crossing,
            Median(points.Select(p => (double)p.Engine.FlashVm)), ratios.Count > 0 ? Median(ratios) : 0,
            points.Count(p => p.Engine.Flash < p.Native.Flash));
    }

    public static IReadOnlyList<Fitting> NewlyFitting(IEnumerable<(Measurement Native, Measurement Engine)> pairs) =>
    [
        .. pairs.Where(p => p.Native.Status == Measurement.TooBig && p.Native.Flash > 0)
            .Select(p => new Fitting(p.Native.Chip, p.Native.Program, p.Native.Flash, p.Engine.Sized ? p.Engine.Flash : 0,
                p.Native.FlashSize, p.Engine.Sized && p.Engine.Fits))
            .OrderBy(f => f.Chip, StringComparer.Ordinal).ThenBy(f => f.Program, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The ratios of <paramref name="cycles"/> (engine over native) on <paramref name="chip"/>, of the programs both ran
    /// alike: both ended well, printing the same, in the run class given (compute-bound or timed). A timed program whose
    /// CPU is busy all its window natively (<see cref="Saturated"/>: its Main spins while interrupts do the work) is left
    /// out: its window is full whatever the engine.
    /// </summary>
    public static Distribution? Slowdowns(IEnumerable<(Measurement Native, Measurement Engine)> pairs, string chip, string runClass,
        Func<Measurement, double> cycles)
    {
        var ratios = pairs.Where(p => p.Native.Chip == chip && p.Native.Status == Measurement.Ok && p.Engine.Status == Measurement.Ok
                && p.Native.RunClass == runClass && p.Engine.RunClass == runClass && p.Native.OutputHash == p.Engine.OutputHash
                && cycles(p.Native) > 0 && cycles(p.Engine) > 0 && !(runClass == Measurement.Timed && Saturated(p.Native)))
            .Select(p => cycles(p.Engine) / cycles(p.Native)).Order().ToList();
        return ratios.Count == 0
            ? null
            : new Distribution(chip, ratios.Count, Geomean(ratios), ratios[0], Percentile(ratios, 0.25), Percentile(ratios, 0.5),
                Percentile(ratios, 0.75), ratios[^1]);
    }

    public static RamCost? RamCosts(IEnumerable<(Measurement Native, Measurement Engine)> pairs, string chip)
    {
        var both = pairs.Where(p => p.Native.Chip == chip && p.Native.Status == Measurement.Ok && p.Engine.Sized).ToList();
        if (both.Count == 0)
        {
            return null;
        }

        var statics = both.Select(p => p.Engine.RamStatic - p.Native.RamStatic).ToList();
        var stacks = both.Where(p => p.Engine.Status == Measurement.Ok).Select(p => p.Engine.StackPeak - p.Native.StackPeak).ToList();
        return new RamCost(chip, both.Count, Median(statics.Select(s => (double)s)), statics.Max(),
            stacks.Count > 0 ? Median(stacks.Select(s => (double)s)) : 0, stacks.Count > 0 ? stacks.Max() : 0,
            both.Count(p => !p.Engine.Fits));
    }

    /// <summary>The CPU's load in a run's window: its compute cycles over the cycles the window had (0 without a window).</summary>
    public static double Load(Measurement row) =>
        row.WindowMs > 0 && row.ClockHz > 0 ? row.ComputeCycles / (row.WindowMs / 1000 * row.ClockHz) : 0;

    /// <summary>A run that computed all its window (99% or more): a Main that spins while interrupts do the work.</summary>
    public static bool Saturated(Measurement row) => Load(row) >= 0.99;

    public static double Geomean(IEnumerable<double> values)
    {
        var positive = values.Where(v => v > 0).ToList();
        return positive.Count == 0 ? 0 : Math.Exp(positive.Average(Math.Log));
    }

    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : Percentile(sorted, 0.5);
    }

    /// <summary>The <paramref name="fraction"/> percentile of sorted values, between the two nearest (as a spreadsheet's PERCENTILE).</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double fraction)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        var at = fraction * (sorted.Count - 1);
        var (low, high) = ((int)Math.Floor(at), (int)Math.Ceiling(at));
        return sorted[low] + ((sorted[high] - sorted[low]) * (at - low));
    }
}

using System.Globalization;
using System.Reflection;
using System.Text;

namespace ChipSharp.Tests.Measurements;

/// <summary>
/// One program on one chip with one engine: how it built (<see cref="Status"/>), what its build takes of the chip's flash
/// and RAM, and what its run took: a row of measurements.csv. Sizes are in bytes, times in CPU cycles of the chip's
/// simulated clock (the PC: microseconds of the wall clock), from the start of the window (the engine's
/// <see cref="IMeasureEngine.WindowStart"/>) to the run's end; the start-up before it is <see cref="StartupCycles"/>.
/// </summary>
internal sealed record Measurement
{
    /// <summary>Built and ran: to its end (a corpus program), or for its whole window (an example).</summary>
    public const string Ok = "ok";

    /// <summary>Built, but too big for the chip's flash or RAM: linked with more memory to be measured, never run.</summary>
    public const string TooBig = "too-big";

    /// <summary>The whole-program pass (or the build) does not take it for the chip: a heap, a double, ... (<see cref="Reason"/>).</summary>
    public const string Unsupported = "unsupported";

    /// <summary>The build failed for another reason (<see cref="Reason"/>).</summary>
    public const string BuildFailed = "build-failed";

    /// <summary>It built and fits, but its run failed or did not end (<see cref="Reason"/>).</summary>
    public const string RunFailed = "run-failed";

    /// <summary>The engine cannot build for the chip yet (<see cref="Reason"/>).</summary>
    public const string NotAvailable = "not-available";

    /// <summary>A tool the chip needs (a toolchain, a simulator) is not on this PC (<see cref="Reason"/>).</summary>
    public const string NoTool = "no-tool";

    /// <summary>A corpus program that ran to its end without waiting for time to pass.</summary>
    public const string Compute = "compute";

    /// <summary>A program that waits for time (delays, sleeps), or an example that never ends.</summary>
    public const string Timed = "timed";

    public required string Program { get; init; }

    /// <summary>"corpus" or "example".</summary>
    public required string Kind { get; init; }

    public required string Chip { get; init; }

    public required string Engine { get; init; }

    public required string Status { get; init; }

    public string Reason { get; init; } = "";

    public long ClockHz { get; init; }

    // ---- flash: the whole (the build's report), then its parts (the map's pieces); Other is what no piece accounts for

    public long Flash { get; init; }

    public long FlashCode { get; init; }

    public long FlashConstants { get; init; }

    public long FlashData { get; init; }

    public long FlashRuntime { get; init; }

    public long FlashVm { get; init; }

    public long FlashBytecode { get; init; }

    public long FlashOther { get; init; }

    /// <summary>The chip's flash (the ESP32-C5's SRAM, the image runs there); 0 for the PC.</summary>
    public long FlashSize { get; init; }

    // ---- RAM: the variables, the heap kept, the stack kept, the RAM there is; the stack's deepest point in the run

    public long RamStatic { get; init; }

    public long Heap { get; init; }

    public long StackReserved { get; init; }

    public long RamSize { get; init; }

    public long StackPeak { get; init; }

    /// <summary>Whether its build fits the chip; for a program too big, what it would need is in the sizes.</summary>
    public bool Fits { get; init; }

    // ---- the run

    /// <summary><see cref="Compute"/> or <see cref="Timed"/>; empty when it did not run.</summary>
    public string RunClass { get; init; } = "";

    /// <summary>True when it ran to its end (a corpus program).</summary>
    public bool Ended { get; init; }

    /// <summary>"yes" when it printed what .NET prints for it, "no" otherwise, "" for an example (which is not compared).</summary>
    public string MatchesDotnet { get; init; } = "";

    /// <summary>The first 16 hex digits of the SHA-256 of what it printed: the same for every engine of a program on a chip.</summary>
    public string OutputHash { get; init; } = "";

    public long StartupCycles { get; init; }

    /// <summary>The window's cycles: <see cref="ProgramCycles"/>, <see cref="RuntimeCycles"/>, <see cref="IoCycles"/>, <see cref="DelayCycles"/>.</summary>
    public long WindowCycles { get; init; }

    /// <summary>The cycles of the program's own functions (natively the C# compiled; an interpreter's, its VM's).</summary>
    public long ProgramCycles { get; init; }

    /// <summary>The cycles of the runtime's computing (number and float text, soft floats, math, the heap, ...).</summary>
    public long RuntimeCycles { get; init; }

    /// <summary>The cycles the runtime waited for the console, the serial ports and the buses (the same bytes for every engine).</summary>
    public long IoCycles { get; init; }

    /// <summary>The cycles of delays (busy waits for time to pass).</summary>
    public long DelayCycles { get; init; }

    /// <summary>The computing: <see cref="ProgramCycles"/> and <see cref="RuntimeCycles"/>, the engines' comparison.</summary>
    public long ComputeCycles { get; init; }

    /// <summary>The window's simulated time, and the part of it the core slept.</summary>
    public double WindowMs { get; init; }

    public double SleptMs { get; init; }

    /// <summary>The PC's run: the fastest of three, in microseconds of the wall clock (not deterministic; the PC only).</summary>
    public double WallMicroseconds { get; init; }

    /// <summary>The functions whose own cycles are the most (methods.csv), not a column.</summary>
    public IReadOnlyList<(string Function, long Cycles, bool Program)> TopFunctions { get; init; } = [];

    /// <summary>Built (fitting or not) and measured: its sizes are real.</summary>
    public bool Sized => Status is Ok or TooBig or RunFailed;

    /// <summary>The program's own part of the flash: its code, constants and starting values, its bytecode.</summary>
    public long ProgramFlash => FlashCode + FlashConstants + FlashData + FlashBytecode;

    private static readonly PropertyInfo[] Columns = [.. typeof(Measurement).GetProperties()
        .Where(p => p.CanWrite && p.Name != nameof(TopFunctions))];

    /// <summary>The CSV's header line.</summary>
    public static string Header => string.Join(',', Columns.Select(c => c.Name));

    /// <summary>This row of the CSV.</summary>
    public string ToCsv() => string.Join(',', Columns.Select(c => Quote(Format(c.GetValue(this)))));

    /// <summary>Reads measurements.csv back (as <see cref="ToCsv"/> wrote it; columns by the header's names).</summary>
    public static IReadOnlyList<Measurement> ReadCsv(string text)
    {
        var lines = SplitRows(text).ToList();
        if (lines.Count == 0)
        {
            return [];
        }

        var header = lines[0];
        var rows = new List<Measurement>();
        foreach (var fields in lines.Skip(1).Where(fields => fields.Count == header.Count))
        {
            var values = header.Zip(fields).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal);
            var row = new Measurement
            {
                Program = values["Program"], Kind = values["Kind"], Chip = values["Chip"], Engine = values["Engine"],
                Status = values["Status"],
            };
            foreach (var column in Columns.Where(c => values.ContainsKey(c.Name)))
            {
                var text1 = values[column.Name];
                object value = column.PropertyType == typeof(long) ? long.Parse(text1, CultureInfo.InvariantCulture)
                    : column.PropertyType == typeof(double) ? double.Parse(text1, CultureInfo.InvariantCulture)
                    : column.PropertyType == typeof(bool) ? bool.Parse(text1)
                    : text1;
                column.SetValue(row, value);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static string Format(object? value) => value switch
    {
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? "",
    };

    public static string Quote(string field) =>
        field.IndexOfAny([',', '"', '\n', '\r']) < 0 ? field : "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>The CSV's rows, each a list of its fields (quotes as <see cref="Quote"/> writes them).</summary>
    public static IEnumerable<List<string>> SplitRows(string text)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n')
            {
                fields.Add(field.ToString().TrimEnd('\r'));
                field.Clear();
                yield return fields;
                fields = [];
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            yield return fields;
        }
    }
}

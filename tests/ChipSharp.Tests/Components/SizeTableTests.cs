using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Build;
using ChipSharp.Tests.Avr;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Components;

/// <summary>
/// The size tables of docs/components stay true: each has its programs in tools/size-tables/programs, whose first lines
/// name the page, the rows and boards, and the row held here ("held": its place on the page, # for the number). Every
/// program compiles for its boards, and the held rows, built as measure.cs builds them, take what their page says on
/// the Uno and the Pico, within 5 %. The other rows are measured by hand, whole tables at a time.
/// </summary>
public sealed partial class SizeTableTests(ITestOutputHelper output) : IDisposable
{
    private const double Tolerance = 0.05;
    private const string Usings = "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
        "global using System.Threading; global using System.Threading.Tasks; global using ChipSharp.Components; global using ChipSharp.Hardware;";

    private static readonly string Folder = Path.Combine(Repository.Root, "tools", "size-tables");

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>A program on a board, of the table in <paramref name="File"/>; what it is measured over, when it is.</summary>
    private sealed record Row(string File, string Program, string? Over, string Board);

    /// <summary>A row the page is held to: the page's words around its number.</summary>
    private sealed record Held(Row Row, string Words);

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public async Task Every_program_compiles_for_its_boards_and_its_page_exists()
    {
        var files = Directory.GetFiles(Path.Combine(Folder, "programs"), "*.cs");
        Assert.NotEmpty(files);
        Assert.All(files, file => Assert.All(Pages(file), page => Assert.True(File.Exists(page), $"{file} names {page}")));

        // one compilation a program and board, though several rows are over the same program
        var programs = files.SelectMany(Rows).SelectMany(row => new[] { row.Program, row.Over }.OfType<string>()
            .Select(program => (row.File, Program: program, row.Board))).Distinct().ToList();
        var failures = new ConcurrentQueue<string>();
        await Concurrently.ForEachAsync(programs, program =>
        {
            try
            {
                Compile(program.File, program.Program, program.Board);
            }
            catch (InvalidOperationException e)
            {
                failures.Enqueue($"{Path.GetFileName(program.File)}, {program.Program} on {program.Board}: {e.Message}");
            }

            return Task.CompletedTask;
        });

        output.WriteLine($"{programs.Count} programs of {files.Length} tables");
        Assert.Empty(failures);
    }

    [AvrFact]
    public async Task A_row_of_each_table_takes_what_its_page_says_on_the_Uno() => await AssertPagesHoldAsync("uno");

    [PicoFact]
    public async Task A_row_of_each_table_takes_what_its_page_says_on_the_Pico() => await AssertPagesHoldAsync("pico");

    [Fact]
    public void Every_table_has_a_row_held_on_the_Uno_or_the_Pico()
    {
        Assert.All(Directory.GetFiles(Path.Combine(Folder, "programs"), "*.cs"), file => Assert.NotEmpty(HeldRows(file)));
    }

    private async Task AssertPagesHoldAsync(string board)
    {
        var held = Directory.GetFiles(Path.Combine(Folder, "programs"), "*.cs").SelectMany(HeldRows).Where(row => row.Row.Board == board).ToList();
        var programs = held.SelectMany(row => new[] { row.Row.Program, row.Row.Over }.OfType<string>().Select(program => (row.Row.File, program))).Distinct().ToList();
        var sizes = programs.Zip(await Concurrently.SelectAsync(programs, program => Task.Run(() => Flash(program.File, program.program, board))))
            .ToDictionary(pair => pair.First, pair => pair.Second);

        var wrong = new List<string>();
        foreach (var (row, words) in held)
        {
            var takes = sizes[(row.File, row.Program)] - (row.Over is null ? 0 : sizes[(row.File, row.Over)]);
            var says = OnThePage(row.File, words);
            var table = Path.GetFileNameWithoutExtension(row.File);
            var line = string.Create(CultureInfo.InvariantCulture, $"{table}, {row.Program} on {board}: {takes} bytes, its page says {says:0}");
            output.WriteLine(line);
            if (Math.Abs(takes - says) > says * Tolerance)
            {
                wrong.Add($"{line}; measure the table again: dotnet run -c Release tools/size-tables/measure.cs {table}");
            }
        }

        Assert.Empty(wrong);
    }

    private long Flash(string file, string program, string board)
    {
        var folder = Path.Combine(_scratch, board, Path.GetFileNameWithoutExtension(file), program.Replace('/', '-'));
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Program.dll");
        File.WriteAllBytes(dll, Compile(file, program, board));
        File.Copy(PicoBuild.ComponentsAssembly, Path.Combine(folder, Path.GetFileName(PicoBuild.ComponentsAssembly)));
        return (long)ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        }).Memory.Code!.Used;
    }

    /// <summary>The program, one symbol of the table's file or an example, with the pins of the board in Board.cs.</summary>
    private static byte[] Compile(string file, string program, string board)
    {
        string[] sources = program.StartsWith("examples/", StringComparison.Ordinal)
            ? [.. Directory.GetFiles(Path.Combine(Repository.Root, program), "*.cs").Select(File.ReadAllText)]
            : [.. new[] { file, Path.Combine(Folder, "Board.cs") }.Select(source =>
                $"#define {program}\n#define {board.ToUpperInvariant().Replace('-', '_')}\n{File.ReadAllText(source)}")];
        return CSharpCompiler.Compile([Usings, .. sources], [PicoBuild.HardwareAssembly, PicoBuild.ComponentsAssembly], "Program");
    }

    /// <summary>The number at # in <paramref name="words"/>, in bytes: one with a decimal point is in KB. The words are on one of the pages once.</summary>
    private static double OnThePage(string file, string words)
    {
        // "..." stands for anything in the same cell or line, a space for a line's end too
        var pattern = Regex.Escape(words).Replace(@"\ ", " ", StringComparison.Ordinal);
        pattern = Dots().Replace(pattern, @"[^|\n]*?").Replace(@"\#", @"(?<number>[\d,.]*\d)", StringComparison.Ordinal)
            .Replace(" ", @"\s+", StringComparison.Ordinal);
        var found = Pages(file).SelectMany(page => Regex.Matches(File.ReadAllText(page).ReplaceLineEndings("\n"), pattern)).ToList();
        Assert.True(found.Count == 1, $"{Path.GetFileName(file)}: \"{words}\" is {found.Count} times on its page, not once");
        var number = found[0].Groups["number"].Value;
        return number.Contains('.', StringComparison.Ordinal)
            ? double.Parse(number, CultureInfo.InvariantCulture) * 1024
            : double.Parse(number, NumberStyles.AllowThousands, CultureInfo.InvariantCulture);
    }

    /// <summary>"docs/components/seven-segment.md, and displays.md for the 8x8 matrix": both, a bare name one of docs/components.</summary>
    private static IEnumerable<string> Pages(string file) => PageName().Matches(Lines(file, "page").Single())
        .Select(match => Path.Combine(Repository.Root, match.Value.Contains('/', StringComparison.Ordinal) ? match.Value : $"docs/components/{match.Value}"));

    private static IEnumerable<Row> Rows(string file) => Lines(file, "rows").Select(line => RowsLine().Match(line)).SelectMany(match =>
    {
        Assert.True(match.Success, file);
        return match.Groups["names"].Value.Split(' ').SelectMany(name => match.Groups["boards"].Value.Split(' ')
            .Select(board => new Row(file, name, match.Groups["over"] is { Success: true, Value: var over } ? over : null, board)));
    });

    /// <summary>"Reader pico: | `pico` | # KB of flash": the row over what the table has it over, or the whole program.</summary>
    private static IEnumerable<Held> HeldRows(string file) => Lines(file, "held").Select(line =>
    {
        var match = HeldLine().Match(line);
        Assert.True(match.Success, $"{file}: {line}");
        var row = Rows(file).First(row => row.Program == match.Groups["program"].Value && row.Board == match.Groups["board"].Value);
        return new Held(row, match.Groups["words"].Value);
    });

    private static IEnumerable<string> Lines(string file, string key) => File.ReadLines(file)
        .TakeWhile(line => line.StartsWith("//", StringComparison.Ordinal))
        .Where(line => line.StartsWith($"// {key}: ", StringComparison.Ordinal)).Select(line => line[$"// {key}: ".Length..].Trim());

    [GeneratedRegex(@"^(?<names>.+?)(?: over (?<over>\S+))?: (?<boards>.+)$")]
    private static partial Regex RowsLine();

    [GeneratedRegex(@"^(?<program>\S+) (?<board>\S+): (?<words>.*#.*)$")]
    private static partial Regex HeldLine();

    [GeneratedRegex(@"[\w/-]+\.md")]
    private static partial Regex PageName();

    [GeneratedRegex(@" ?\\\.\\\.\\\. ?")]
    private static partial Regex Dots();
}

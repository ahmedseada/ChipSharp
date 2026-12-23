// The sizes in docs/components: how much flash and RAM each part takes on each board. From the repository's root:
//
//   dotnet run -c Release tools/size-tables/measure.cs                    every table (some 850 builds, about 7 minutes)
//   dotnet run -c Release tools/size-tables/measure.cs fat clocks         the tables of programs/fat.cs and programs/clocks.cs
//   dotnet run -c Release tools/size-tables/measure.cs --boards uno,pico  on these boards only
//   dotnet run -c Release tools/size-tables/measure.cs --jobs 4           builds at a time (2 when not given)
//
// It prints each table as Markdown, and writes every number of the run to artifacts/size-tables/sizes.tsv. The boards'
// tools must be there (chipsharp setup -t <board>). It changes no page: put the numbers there by hand, a whole table at a
// time, so that its rows can be compared.
//
// Each file of programs/ is a table of a page: a program for each row, one symbol each (#if NAME). Its first lines say:
//
//   // page: docs/components/lcd.md                      where the numbers are
//   // counts: flash                                     flash: what chipsharp build prints (the code: IRAM on an ESP32);
//                                                        image: all the bytes it loads (IRAM and DRAM on an ESP32)
//   // rows: Mpr121 Mcp4725 over NONE: uno pico          what each program takes more than the program NONE, on these boards
//   // rows: Mpr121 Mcp4725: uno pico                    the whole program
//   // rows: examples/pico-ws2812: pico                  the whole of an example
//   // held: Mpr121 uno: | `Mpr121` | ... | #            the row that a test (SizeTableTests) holds the page to: a program, a
//                                                        board and the page's words, once on it, with # for the number
//                                                        (in KB when it has a decimal point) and ... for any others
//
// Board.cs has each board's pins. To add a part: a line in "rows" and an #elif; to add a board: its pins in Board.cs.

#:project ../../src/ChipSharp.Build/ChipSharp.Build.csproj
#:project ../../src/ChipSharp.Components/ChipSharp.Components.csproj
#:package Microsoft.CodeAnalysis.CSharp@5.12.0
#:property PublishAot=false

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var here = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? throw new InvalidOperationException("Run it with: dotnet run -c Release tools/size-tables/measure.cs");
var root = Path.GetFullPath(Path.Combine(here, "..", ".."));
var output = Path.Combine(root, "artifacts", "size-tables");

// the parts as a program's Release build has them: a Debug library's code is bigger
var hardware = Path.Combine(AppContext.BaseDirectory, "ChipSharp.Hardware.dll");
var components = Path.Combine(AppContext.BaseDirectory, "ChipSharp.Components.dll");
if (Assembly.LoadFrom(components).GetCustomAttribute<DebuggableAttribute>() is { IsJITOptimizerDisabled: true })
{
    Console.Error.WriteLine("The parts are built for Debug, which makes them bigger: run it with -c Release.");
    return 2;
}

var jobs = 2;
string[]? only = null;
var names = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--jobs" when i + 1 < args.Length: jobs = int.Parse(args[++i]); break;
        case "--boards" when i + 1 < args.Length: only = args[++i].Split(','); break;
        case var name when name.StartsWith('-'): Console.Error.WriteLine($"Not an option: {name}"); return 2;
        case var name: names.Add(name); break;
    }
}

var tables = Directory.GetFiles(Path.Combine(here, "programs"), "*.cs").Order(StringComparer.Ordinal).Select(Table.Read)
    .Where(table => names.Count == 0 || names.Contains(table.Name)).ToList();
if (names.Except(tables.Select(table => table.Name)).ToList() is { Count: > 0 } unknown)
{
    Console.Error.WriteLine($"No such file in programs: {string.Join(", ", unknown)}");
    return 2;
}

// each program once a board, though several rows are over the same one
var builds = tables.SelectMany(table => table.Rows.SelectMany(row => row.Boards.Where(board => only is null || only.Contains(board))
    .SelectMany(board => new[] { row.Name, row.Over }.OfType<string>().Select(program => (table, program, board))))).Distinct().ToList();
var references = References();
var sizes = new ConcurrentDictionary<(string Table, string Program, string Board), Size>();
var clock = Stopwatch.StartNew();
await Parallel.ForEachAsync(builds, new ParallelOptions { MaxDegreeOfParallelism = jobs }, (build, _) =>
{
    var size = Build(build.table, build.program, build.board);
    sizes[(build.table.Name, build.program, build.board)] = size;
    Console.Error.WriteLine($"[{sizes.Count}/{builds.Count}] {build.table.Name} {build.program} {build.board}: {size}");
    return ValueTask.CompletedTask;
});

var tsv = new StringBuilder("table\trow\tover\tboard\tflash\tram\timage\tflash more\tram more\timage more\n");
foreach (var table in tables)
{
    Console.WriteLine($"\n{table.Name} ({table.Page})");
    foreach (var group in table.Rows.GroupBy(row => (string.Join(' ', row.Boards), row.Over is null)))
    {
        var boards = group.First().Boards.Where(board => only is null || only.Contains(board)).ToList();
        if (boards.Count == 0)
        {
            continue;
        }

        Console.WriteLine($"\n| {(group.Key.Item2 ? "The whole program" : "More than without it")} | {string.Join(" | ", boards)} |\n|---|{string.Concat(boards.Select(_ => "---|"))}");
        foreach (var row in group)
        {
            var cells = boards.Select(board =>
            {
                var size = sizes[(table.Name, row.Name, board)];
                var without = row.Over is null ? null : sizes[(table.Name, row.Over, board)];
                tsv.AppendLine(string.Join('\t', table.Name, row.Name, row.Over, board, size.Flash, size.Ram, size.Image,
                    size.Flash - without?.Flash, size.Ram - without?.Ram, size.Image - without?.Image));
                return size.Failure ?? without?.Failure ?? (without is null ? table.Whole(size, board) : table.More(size, without, board));
            }).ToList();
            Console.WriteLine($"| {row.Name} | {string.Join(" | ", cells)} |");
        }
    }
}

Directory.CreateDirectory(output);
File.WriteAllText(Path.Combine(output, "sizes.tsv"), tsv.ToString());
Console.Error.WriteLine($"\n{builds.Count} builds in {clock.Elapsed.TotalMinutes:0.0} minutes; every number: {Path.Combine(output, "sizes.tsv")}");
return sizes.Values.Any(size => size.Failure is { } failure && !failure.StartsWith("does not fit", StringComparison.Ordinal)) ? 1 : 0;

Size Build(Table table, string program, string board)
{
    var folder = Path.Combine(output, "builds", table.Name, program.Replace('/', '-'), board);
    try
    {
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Program.dll");
        File.WriteAllBytes(dll, Compile(program.StartsWith("examples/", StringComparison.Ordinal)
            ? Directory.GetFiles(Path.Combine(root, program), "*.cs")
            : [table.File, Path.Combine(here, "Board.cs")], [program, Symbol(board)]));
        foreach (var library in new[] { hardware, components })
        {
            File.Copy(library, Path.Combine(folder, Path.GetFileName(library)), overwrite: true);
        }

        var built = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board, TargetsFolder = Path.Combine(root, "targets"), OutputFolder = Path.Combine(folder, "out"), KeepIntermediates = true,
        });
        var flash = (long)built.Memory.Code!.Used;
        var elf = built.IntermediatePaths.FirstOrDefault(path => path.EndsWith(".elf", StringComparison.Ordinal));   // none from SDCC
        var image = elf is null ? flash : ElfFile.Read(elf).Sections.Where(section => section.IsAllocated && !section.NoBits).Sum(section => (long)section.Size);
        return new Size(flash, (long)built.Memory.Data!.Used, image, null);
    }
    catch (ChipSharpException e)
    {
        // "...does not fit in target 'uno': its code, ... need 36.4 KB of flash, 4.9 KB more than ..."
        var need = Regex.Match(e.Message, @"does not fit.*?need ([\d.]+ KB)", RegexOptions.Singleline);
        return new Size(null, null, null, need.Success ? $"does not fit ({need.Groups[1].Value})" : $"FAILED: {e.Message.ReplaceLineEndings(" ")}");
    }
}

// as dotnet build -c Release compiles a program: optimized, against the reference assemblies, with the implicit usings
byte[] Compile(IEnumerable<string> files, string[] symbols)
{
    const string usings = "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
        "global using System.Threading; global using System.Threading.Tasks; global using ChipSharp.Components; global using ChipSharp.Hardware;";
    var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest).WithPreprocessorSymbols(symbols.Where(SyntaxFacts.IsValidIdentifier));
    var compilation = CSharpCompilation.Create("Program", [CSharpSyntaxTree.ParseText(usings, options), .. files.Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, file))],
        references, new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable, deterministic: true));
    using var assembly = new MemoryStream();
    var result = compilation.Emit(assembly);
    return result.Success
        ? assembly.ToArray()
        : throw new ChipSharpException(string.Join("; ", result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
}

MetadataReference[] References()
{
    // the SDK's reference assemblies, of this .NET: <dotnet>/packs/Microsoft.NETCore.App.Ref/<version>/ref/net10.0
    var dotnet = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", ".."));
    var framework = $"net{Environment.Version.Major}.0";
    var pack = Directory.GetDirectories(Path.Combine(dotnet, "packs", "Microsoft.NETCore.App.Ref"), $"{Environment.Version.Major}.*")
        .OrderBy(path => Version.TryParse(Path.GetFileName(path), out var version) ? version : new Version(0, 0)).Last();
    return [.. Directory.GetFiles(Path.Combine(pack, "ref", framework), "*.dll").Append(hardware).Append(components).Select(path => MetadataReference.CreateFromFile(path))];
}

static string Symbol(string board) => board.ToUpperInvariant().Replace('-', '_');

/// <summary>What a program takes, in bytes: its flash (code) and RAM as chipsharp build counts them, all it loads; or why it was not built.</summary>
record Size(long? Flash, long? Ram, long? Image, string? Failure)
{
    public override string ToString() => Failure ?? $"flash {Flash}, RAM {Ram}, image {Image}";
}

/// <summary>A row of a table: a program, the one it is measured over (null: the whole program counts), and its boards.</summary>
record Row(string Name, string? Over, string[] Boards);

/// <summary>A file of programs/: a table's page, what it counts and its rows, from the file's first lines.</summary>
record Table(string File, string Page, bool Image, IReadOnlyList<Row> Rows)
{
    public string Name => Path.GetFileNameWithoutExtension(File);

    public static Table Read(string file)
    {
        var lines = System.IO.File.ReadLines(file).TakeWhile(line => line.StartsWith("//", StringComparison.Ordinal)).ToList();
        string Value(string key) => lines.FirstOrDefault(line => line.StartsWith($"// {key}: ", StringComparison.Ordinal))?[$"// {key}: ".Length..].Trim()
            ?? throw new InvalidDataException($"{file} has no line \"// {key}: \"");
        var rows = lines.Select(line => Regex.Match(line, @"^// rows: (?<names>.+?)(?: over (?<over>\S+))?: (?<boards>.+)$")).Where(match => match.Success)
            .SelectMany(match => match.Groups["names"].Value.Split(' ').Select(name =>
                new Row(name, match.Groups["over"] is { Success: true, Value: var over } ? over : null, match.Groups["boards"].Value.Trim().Split(' '))));
        return new Table(file, Value("page"), Value("counts") == "image", [.. rows]);
    }

    // the ESP32-C5 and the ESP32-S3 have one SRAM for code and variables, and their RAM counts both
    private static bool OneSram(string board) => board.StartsWith("esp32c", StringComparison.Ordinal) || board.StartsWith("esp32s3", StringComparison.Ordinal);

    /// <summary>"1248", or "2328 (20)" when the part has RAM of its own.</summary>
    public string More(Size with, Size without, string board)
    {
        var ram = with.Ram - without.Ram - (OneSram(board) ? with.Flash - without.Flash : 0);
        return $"{(Image ? with.Image - without.Image : with.Flash - without.Flash)}{(ram > 0 ? $" ({ram})" : "")}";
    }

    /// <summary>"6.8 KB (6963), RAM 960"; on a chip with one SRAM the RAM is code and variables.</summary>
    public string Whole(Size size, string board)
    {
        var bytes = Image ? size.Image : size.Flash;
        return $"{bytes / 1024.0:0.0} KB ({bytes}), {(OneSram(board) ? $"code and variables {size.Ram / 1024.0:0.0} KB" : $"RAM {size.Ram}")}";
    }
}

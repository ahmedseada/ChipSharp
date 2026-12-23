using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Backend.C;
using ChipSharp.Build;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Targets;
using ChipSharp.Tests.CBackend;
using ChipSharp.Tests.Sdcc;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Sdcc;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk console's longs, ulongs and floats (padauk_console_long.s, padauk_console_float.c), which programs could
/// not link before: the samples that write longs and a program of edge values, on each core in chipsim, as .NET writes
/// them; floats through SDCC on the PFS173, against .NET's own text of each; the files' place in the runtime (the float's
/// for the toolchain "sdcc" only); and programs that write neither, whose images are those of before the files came.
/// </summary>
public sealed class PadaukConsoleNumberTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_long_file_is_the_consoles_last_assembly_file_and_the_float_file_comes_after_it_for_SDCC_only()
    {
        var sdcc = PadaukBoards.Targets.Load("pfs154-bare");
        var own = Variant(("pfs154-own", """{ "name": "pfs154-own", "inherits": "pfs154-bare", "toolchain": "padauk" }"""))
            .Load("pfs154-own");

        var sdccFiles = new PadaukRuntime().Startup(sdcc).Files.Where(file => file.Library).Select(file => file.FileName).ToList();
        var ownFiles = new PadaukRuntime().Startup(own).Files.Select(file => file.FileName).ToList();

        Assert.Equal("padauk_console_long.s", PadaukRuntime.ConsoleFileNames[^1]);
        Assert.Equal(["padauk_console_port.s", "padauk_console_long.s", "padauk_console_float.c"], sdccFiles[^3..]);
        Assert.Contains("padauk_console_long.s", ownFiles);
        Assert.DoesNotContain("padauk_console_float.c", ownFiles);
        Assert.Contains("_ChipSharp_Runtime_WriteLineUInt64_PARM_1::", PadaukRuntime.Source("padauk_console_long.s").Content);
    }

    /// <summary>
    /// The samples that write longs and ulongs (and failed to link before), built for the PFS154 and the PFS173 and run in
    /// chipsim: the console's text is the sample's expected output, what .NET printed. (FactorialLong links now too, but
    /// its recursion, 20 calls deep, does not fit the PFS173's stack: SDCC's stack check stops it at its second line.)
    /// </summary>
    [SdccTheory]
    [InlineData("ForLoops", "pfs154-bare")]
    [InlineData("ForLoops", "pfs173-bare")]
    [InlineData("Unsigned", "pfs154-bare")]
    [InlineData("Unsigned", "pfs173-bare")]
    [InlineData("BitOps", "pfs154-bare")]
    [InlineData("BitOps", "pfs173-bare")]
    public void The_samples_that_write_longs_print_what_dotnet_printed(string sample, string board)
    {
        var program = Link(File.ReadAllText(Path.Combine(Samples.Folder, sample + ".cs")), sample + board.Replace("-", "",
            StringComparison.Ordinal), PadaukBoards.Targets.Load(board));

        var serial = Run(program, board, 2000);

        Assert.Equal(Encoding.UTF8.GetString(Samples.ExpectedOutput(sample)), serial);
        Assert.Contains("padauk_console_long.s.rel", program.Library);
    }

    /// <summary>
    /// Longs and ulongs at their edges (0, -1, the smallest and largest, each power of ten's neighbours, a digit of each
    /// kind) with Write and WriteLine, on a chip of each core: the PMS150C (PDK13: 64 bytes of RAM, so a stack of 16), the
    /// PFS154 (PDK14) and the PFS173 (PDK15). The text is .NET's own of each value.
    /// </summary>
    [SdccTheory]
    [InlineData("pms150c-bare", "16")]
    [InlineData("pfs154-bare", null)]
    [InlineData("pfs173-bare", null)]
    public void Longs_and_ulongs_print_as_dotnet_writes_them_on_each_core(string board, string? stack)
    {
        long[] longs = [0, -1, 1, long.MinValue, long.MaxValue, -9, 10, -99999, 4294967296, -1000000000000000000, 1234567890123456789];
        ulong[] ulongs = [0, 9, ulong.MaxValue, 10000000000000000000, 9999999999999999999, 18000000000000000001];
        var source = new StringBuilder("using System;\n\nclass Program\n{\n    static void Main()\n    {\n");
        var expected = new StringBuilder();
        foreach (var value in longs)
        {
            source.Append(CultureInfo.InvariantCulture, $"        Console.WriteLine({value}L);\n");
            expected.Append(value.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }

        foreach (var value in ulongs)
        {
            source.Append(CultureInfo.InvariantCulture, $"        Console.Write({value}UL);\n        Console.Write(' ');\n");
            expected.Append(value.ToString(CultureInfo.InvariantCulture)).Append(' ');
        }

        source.Append("        Console.Write(long.MinValue);\n    }\n}\n");
        expected.Append(long.MinValue.ToString(CultureInfo.InvariantCulture));
        var target = PadaukBoards.Targets.Load(board);

        var program = Link(source.ToString(), "Longs" + board.Replace("-", "", StringComparison.Ordinal),
            stack is null ? target : CSdcc.WithStack(target, stack));
        var serial = Run(program, board, 1000);

        Assert.Equal(expected.ToString(), serial);
        Assert.Contains("padauk_console_long.s.rel", program.Library);
        Assert.DoesNotContain("padauk_console_number.s.rel", program.Library);
    }

    /// <summary>
    /// Floats through SDCC (padauk_console_float.c) on the PFS173 at 8 MHz: plain and with an exponent, the shortest
    /// digits on a tie and at a power of 2, the smallest and largest, subnormals, -0, NaN and the infinities, with Write
    /// and WriteLine; the text is .NET's own of each. (The same steps are those of chipsharp_float_text.c, which the
    /// other targets print floats with.)
    /// </summary>
    [SdccFact]
    public void Floats_print_as_dotnet_writes_them_through_SDCC_on_the_PFS173()
    {
        float[] values =
        [
            0f, -0f, 1f, -1.5f, 18.25f, 0.1f, 0.3f, 1e-4f, 9.999e-5f, 1.5e-5f, 123456789f, 999999999f, 1e9f, 1e10f, 16777216f,
            3.14159274f, float.MaxValue, float.MinValue, float.Epsilon, 1.17549435e-38f, 1.1754942e-38f, 2f, 8388608f,
            float.NaN, float.PositiveInfinity, float.NegativeInfinity,
        ];
        var source = new StringBuilder("using System;\n\nclass Program\n{\n    static void Main()\n    {\n");
        var expected = new StringBuilder();
        for (var i = 0; i < values.Length; i++)
        {
            // C#'s literal of the value: the shortest digits that read back as it, or float's constant
            var literal = values[i] switch
            {
                float.NaN => "float.NaN",
                float.PositiveInfinity => "float.PositiveInfinity",
                float.NegativeInfinity => "float.NegativeInfinity",
                0f when float.IsNegative(values[i]) => "float.NegativeZero",
                var value => value.ToString("R", CultureInfo.InvariantCulture) + "f",
            };
            source.Append(i % 2 == 0
                ? $"        Console.WriteLine({literal});\n"
                : $"        Console.Write({literal});\n        Console.Write(' ');\n");
            expected.Append(values[i].ToString(CultureInfo.InvariantCulture)).Append(i % 2 == 0 ? "\r\n" : " ");
        }

        source.Append("    }\n}\n");

        var program = Link(source.ToString(), "Floats", PadaukBoards.Targets.Load("pfs173-bare-8mhz"));
        var serial = Run(program, "pfs173-bare-8mhz", 5000);

        Assert.Equal(expected.ToString(), serial);
        Assert.Contains("padauk_console_float.c.rel", program.Library);
    }

    /// <summary>
    /// Programs that write no long and no float link exactly what they linked before these files came: examples built for
    /// a board of each core as chipsharp build does, their .hex's SHA-256 and memory report those built before the change
    /// (commit af758b6f).
    /// </summary>
    [SdccTheory]
    [InlineData("padauk-hello", "pfs154-bare", "6b2527b21bd67239fe2c0cdecce5398799c5e5df8c341bdff31bd33768255d0b program 423 words of 2016 words (21.0%), RAM 21 bytes of 128 bytes (stack 48 bytes reserved)")]
    [InlineData("padauk-hello", "pms150c-bare", "c6c5d20a7a0eca0f9ca40d6f7d168eb6edfcb1f6cf7db8d33a5734f2856ed9d3 program 434 words of 1008 words (43.1%), RAM 21 bytes of 64 bytes (stack 36 bytes reserved)")]
    [InlineData("padauk-hello", "pfs173-bare", "d54cd715887e8c690eb4b2d819120ff811d7e601114bc57df034e6404bcf9704 program 425 words of 3008 words (14.1%), RAM 21 bytes of 256 bytes (stack 48 bytes reserved)")]
    [InlineData("padauk-traffic-light", "pfs154-bare-8mhz", "0097d4d6666f1bd432c5fd4277f51f28fea5c9a2da6699ddbabf170e881be133 program 1423 words of 2016 words (70.6%), RAM 72 bytes of 128 bytes (stack 48 bytes reserved)")]
    public async Task A_program_that_writes_no_long_and_no_float_builds_to_the_same_image_as_before(string example, string board,
        string expected)
    {
        // the SDCC route's image, which the flash chips build with --backend sdcc since they build with the own back end
        var (exitCode, printed, error) = await ChipSharpCli.RunAsync("build", await PadaukCoreBuild.ExampleDll(example), "-t",
            board, "-o", Path.Combine(_scratch, board, example), "--no-cache", "--backend", "sdcc");

        Assert.True(exitCode == 0, error);
        var lines = printed.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected, $"{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(lines[0])))} {lines[1]}");
    }

    /// <summary>
    /// <paramref name="program"/> in chipsim on <paramref name="board"/>'s chip for at most <paramref name="milliseconds"/>,
    /// its console read on PA7 at the board's speed: the text, after the program has finished.
    /// </summary>
    private string Run(LinkedProgram program, string board, int milliseconds)
    {
        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = program.Ihx, Milliseconds = milliseconds,
            Console = new PinConsoleOption("PA7", PadaukRuntime.ConsoleOf(PadaukBoards.Targets.Load(board)).Baud),
        });
        output.WriteLine($"{program.Ihx}: {program.Report}; {string.Join(", ", program.Library)}");
        output.WriteLine(run.Lines[^1]);
        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.DoesNotContain("CONSOLE error", run.Output, StringComparison.Ordinal);
        return Encoding.UTF8.GetString(run.SerialOf(PinConsole.Name));
    }

    /// <summary>
    /// C# with ChipSharp.Hardware built for <paramref name="target"/> as a build does (the whole-program pass, the c code
    /// generator, the runtime, the toolchain sdcc): the .ihx, its memory report, and the library files linked.
    /// </summary>
    private LinkedProgram Link(string source, string name, TargetDescription target)
    {
        var folder = Path.Combine(_scratch, name);
        var module = ChipSharpBuilder.Translate(PadaukCoreBuild.Compile(source, name, folder), target);
        var linked = module.UsesHeap ? target : target.WithoutHeap();
        var runtime = new PadaukRuntime();
        var binary = new SdccToolchain(new SdccToolchainOptions
        {
            OutputFolder = Path.Combine(folder, "sdcc"),
            ProgramName = name,
            CacheFolder = Path.Combine(Path.GetTempPath(), "chipsharp-tests", "sdcc-cache"),
        }).Build(new GeneratedCode(
        [
            .. new CCodeGenerator().Generate(module, linked).Files, .. runtime.Startup(linked).Files,
            .. runtime.InterruptEntry(linked).Files,
        ]), linked);
        // "./Longs.lib    [ padauk_console_long.s.rel ]": the files of the build's library the linker took
        var library = File.ReadAllLines(Path.ChangeExtension(binary.Path, ".map"))
            .Where(line => line.StartsWith($"./{name}.lib ", StringComparison.Ordinal))
            .Select(line => line[(line.IndexOf('[', StringComparison.Ordinal) + 1)..line.IndexOf(']', StringComparison.Ordinal)].Trim())
            .ToList();
        var use = SdccMemoryUse.Read(binary, linked);
        return new LinkedProgram(binary.Path, $"{use.CodeUsed / 2} words, {use.DataUsed} bytes of RAM", library);
    }

    /// <summary>The shipped targets, and <paramref name="boards"/> (name, JSON) beside them, in the scratch folder.</summary>
    private TargetLoader Variant(params (string Name, string Json)[] boards)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "targets");
        var folder = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(shipped, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(folder, Path.GetRelativePath(shipped, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        foreach (var (name, json) in boards)
        {
            File.WriteAllText(Path.Combine(folder, "board", name + ".json"), json);
        }

        return new TargetLoader(folder);
    }

    private sealed record LinkedProgram(string Ihx, string Report, IReadOnlyList<string> Library);
}

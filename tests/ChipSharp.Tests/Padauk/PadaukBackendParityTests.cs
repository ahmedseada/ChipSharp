using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// ChipSharp's own Padauk back end (W6f, docs/contributing/padauk-backend.md) on programs it did not see being written:
/// <list type="bullet">
/// <item>The shared samples (samples/*.cs) it builds for the PFS154 and the PFS173 print, in chipsim, exactly what their
/// .expected.txt says .NET prints. It builds 23 of them for the two boards where SDCC's route builds 17 (its frames share
/// RAM: Primes needs 67 bytes where SDCC's build needs 167); the rest use float or recursion (refused for now) or still do
/// not fit.</item>
/// <item>Each example's stack, as chipsim measures it at its deepest with an interrupt on top (its worst case), stays
/// within the bound the build found from the words (PdkStackBound), on a chip of each core.</item>
/// </list>
/// The examples' behaviour against their SDCC builds is PadaukCodeGeneratorTests'; the conformance cases' on the PFS154,
/// whose default the own back end is, ConformanceTests'.
/// </summary>
public sealed partial class PadaukBackendParityTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    [Theory]
    [InlineData("Arithmetic", "pfs154-bare")]
    [InlineData("BitOps", "pfs154-bare")]
    [InlineData("Comparisons", "pfs154-bare")]
    [InlineData("ForLoops", "pfs154-bare")]
    [InlineData("IfElse", "pfs154-bare")]
    [InlineData("Primes", "pfs154-bare")]
    [InlineData("ShortCircuit", "pfs154-bare")]
    [InlineData("Square", "pfs154-bare")]
    [InlineData("Unsigned", "pfs154-bare")]
    [InlineData("WhileSum", "pfs154-bare")]
    [InlineData("Arithmetic", "pfs173-bare")]
    [InlineData("BitOps", "pfs173-bare")]
    [InlineData("Comparisons", "pfs173-bare")]
    [InlineData("ForLoops", "pfs173-bare")]
    [InlineData("IfElse", "pfs173-bare")]
    [InlineData("Primes", "pfs173-bare")]
    [InlineData("ShortCircuit", "pfs173-bare")]
    [InlineData("Square", "pfs173-bare")]
    [InlineData("StaticFields", "pfs173-bare")]
    [InlineData("Structs", "pfs173-bare")]
    [InlineData("Unsigned", "pfs173-bare")]
    [InlineData("VendingMachine", "pfs173-bare")]
    [InlineData("WhileSum", "pfs173-bare")]
    public void A_sample_the_own_back_end_builds_prints_what_dotnet_prints(string sample, string board)
    {
        var folder = Path.Combine(_scratch, sample, board);
        var dll = PadaukCoreBuild.Compile(File.ReadAllText(Path.Combine(Samples.Folder, sample + ".cs")), sample, folder);
        var build = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            Backend = PadaukBackends.Own,
        });

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = build.OutputPath, Milliseconds = 120_000,
            Console = new PinConsoleOption("PA7", PadaukRuntime.ConsoleOf(PadaukBoards.Targets.Load(board)).Baud),
        });

        output.WriteLine($"{sample} on {board}: {build.Memory}; {run.Lines[^1]}");
        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.DoesNotContain("CONSOLE error", run.Output, StringComparison.Ordinal);
        Assert.Equal(Encoding.UTF8.GetString(Samples.ExpectedOutput(sample)), Encoding.UTF8.GetString(run.SerialOf(PinConsole.Name)));
    }

    /// <summary>Each example on a chip of each core, its button pressed where it has one, as long as it takes to show.</summary>
    [Theory]
    [InlineData("padauk-blink", "pms150c-bare", 1600, "")]
    [InlineData("padauk-blink", "pfs154-bare", 1600, "")]
    [InlineData("padauk-button", "pfs154-bare", 1000, "PA0=low@200ms PA0=high@300ms")]
    [InlineData("padauk-button", "pms150c-bare", 1000, "PA0=low@200ms PA0=high@300ms")]
    [InlineData("padauk-hello", "pfs154-bare-8mhz", 1600, "")]
    [InlineData("padauk-pwm-fade", "pms150c-bare", 2000, "")]
    [InlineData("padauk-pwm-fade", "pfs173-bare", 2000, "")]
    [InlineData("padauk-timer-blink", "pfs154-bare", 3000, "")]
    [InlineData("padauk-timer-blink", "pfs173-bare", 3000, "")]
    [InlineData("padauk-traffic-light", "pfs154-bare", 6000, "PA0=low@2500ms PA0=high@2700ms")]
    [InlineData("padauk-traffic-light", "pfs173-bare", 6000, "PA0=low@2500ms PA0=high@2700ms")]
    public async Task Each_examples_stack_in_chipsim_stays_within_the_builds_bound(string example, string board,
        int milliseconds, string inputs)
    {
        var (hex, report) = await PadaukCoreBuild.Example(example, board, _scratch, PadaukBackends.Own);
        var bound = int.Parse(Stack().Match(report).Groups["stack"].Value, CultureInfo.InvariantCulture);

        List<string> arguments = [hex, "--ms", milliseconds.ToString(CultureInfo.InvariantCulture), "--stack"];
        foreach (var input in inputs.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            arguments.AddRange(["--input", input]);
        }

        var run = Simulation.Run(SimulationOptions.Parse(PadaukBoards.Chip(board), arguments));

        var chip = Assert.IsType<Pdk14Chip>(run.Chip);
        output.WriteLine($"{example} on {board}: {report}; chipsim: {run.Lines[^2]}");
        // chipsim's worst case in bytes from where the start-up set SP (its WorstCase is an address)
        var worst = chip.Stack.WorstCaseBytes ?? throw new InvalidOperationException($"the program never set SP\n{run.Output}");
        Assert.True(worst <= bound,
            $"{example} on {board}: chipsim saw the stack {worst} bytes deep at worst, past the build's bound of {bound}\n{run.Output}");
        Assert.True(worst > 0, run.Output);
    }

    /// <summary>
    /// The stack's bound follows a pcadd into the goto and ret k words after it, and assumes any other table's entries take
    /// no stack: the Registers tables', each entry an I/O access and a ret, nothing that calls, pushes or pops
    /// (PdkStackBound). A change to them that would take stack fails here, before it could pass the bound unseen.
    /// </summary>
    [Theory]
    [InlineData("padauk_register_read.s")]
    [InlineData("padauk_register_write.s")]
    public void The_Registers_tables_take_no_stack_as_the_bound_assumes(string file)
    {
        var target = PadaukBoards.Targets.Load("pfs154-bare");
        var files = new PadaukRuntime().Startup(target).Files.ToDictionary(f => f.FileName, f => f.Content, StringComparer.OrdinalIgnoreCase);
        var core = ChipSharp.Toolchain.Padauk.PadaukToolchain.CoreOf(target);
        var code = Assert.Single(new ChipSharp.Toolchain.Padauk.PdkAssembler(core, name => files.GetValueOrDefault(name))
            .Assemble(file, files[file]).Sections, section => section.IsCode && section.Area == "CODE");
        var ops = code.Words.Select(word => core.Decode(word).Op).ToList();

        var pcadd = ops.IndexOf(ChipSharp.Isa.Padauk.PdkOp.PcaddA);
        Assert.True(pcadd >= 0, $"{file} has no pcadd table");
        var entries = ops.Skip(pcadd + 1).ToList();
        Assert.True(entries.Count >= 16, $"{file}: {entries.Count} words after its pcadd");
        Assert.DoesNotContain(entries, op => op is ChipSharp.Isa.Padauk.PdkOp.Call or ChipSharp.Isa.Padauk.PdkOp.Pushaf
            or ChipSharp.Isa.Padauk.PdkOp.Popaf or ChipSharp.Isa.Padauk.PdkOp.Goto);
    }

    [GeneratedRegex(@"\(stack (?<stack>\d+) bytes reserved\)$")]
    private static partial Regex Stack();
}

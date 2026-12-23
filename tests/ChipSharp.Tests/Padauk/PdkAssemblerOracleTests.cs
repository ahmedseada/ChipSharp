using ChipSharp.Runtime.Padauk;
using ChipSharp.Tests.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Padauk;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// ChipSharp's own Padauk assembler against SDCC 4.6.0's (sdaspdk13, sdaspdk14, sdaspdk15, the oracle): every assembly
/// file of the Padauk runtime (src/ChipSharp.Runtime.Pdk14 and src/ChipSharp.Runtime.Padauk), with the include files the
/// runtime writes for the board, as a build gets them from the runtime (its start-up and interrupt entry), assembled
/// for a board of each core by both: the same words in each area, the same symbols given and taken, the same relocations
/// (<see cref="PdkOracle"/>). Skipped, with the reason, without SDCC.
/// </summary>
public sealed class PdkAssemblerOracleTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [SdccTheory]
    [InlineData("pms150c-bare")]
    [InlineData("pfs154-bare")]
    [InlineData("pfs173-bare")]
    public void Every_runtime_assembly_file_gives_sdaspdks_words_symbols_and_relocations(string board)
    {
        var target = PadaukBoards.Targets.Load(board);
        var runtime = new PadaukRuntime();
        var files = runtime.Startup(target).Files.Concat(runtime.InterruptEntry(target).Files).ToList();
        var folder = Path.Combine(_scratch, board);
        Directory.CreateDirectory(folder);
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(folder, file.FileName), file.Content);
        }

        var assembler = new PdkAssembler(PadaukToolchain.CoreOf(target),
            name => files.FirstOrDefault(file => file.FileName == name)?.Content);
        var sdas = PdkOracle.Assembler(target.Setting("sdcc.port")!);
        var sources = files.Where(file => file.FileName.EndsWith(".s", StringComparison.Ordinal)).ToList();
        Assert.True(sources.Count > 30, $"{sources.Count} assembly files");

        var differences = new List<string>();
        var words = 0;
        foreach (var source in sources)
        {
            var mine = assembler.Assemble(source.FileName, source.Content);
            differences.AddRange(PdkOracle.Differences(mine, PdkOracle.Assemble(sdas, folder, source.FileName)));
            words += mine.Sections.Where(section => section.IsCode).Sum(section => section.Words.Count);
        }

        Assert.True(differences.Count == 0, $"{board}:\n{string.Join('\n', differences.Take(40))}");
        Assert.True(words > 2000, $"{words} words");
    }
}

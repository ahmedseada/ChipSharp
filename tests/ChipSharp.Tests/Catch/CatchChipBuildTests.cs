using ChipSharp.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Catch;

/// <summary>
/// Every program of <see cref="CatchPrograms"/> builds, as chipsharp build builds it, for every board with a heap: the
/// handler frames' assembly of each processor (ARMv6-M, ARMv7-M with and without an FPU, ARMv8-M, RV32, Xtensa with
/// register windows and with call0) and each chip's failures file in catch mode. What they print there the simulators'
/// tests check (CatchSimulatorTests).
/// </summary>
public sealed class CatchChipBuildTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The boards with a heap, one of each chip.</summary>
    public static TheoryData<string> Boards => new()
    {
        "pico", "rp2350-zero", "bluepill", "blackpill-f411", "nrf52840-supermini", "esp32c3-supermini", "esp32c5-devkitc",
        "esp32c6-supermini", "esp32-devkitc", "esp32s3-devkitc", "d1-mini", "weact-h743",
    };

    [Theory]
    [MemberData(nameof(Boards))]
    public void Every_program_builds_for_the_board(string board)
    {
        foreach (var (name, source) in CatchPrograms.All)
        {
            var dll = CSharpCompiler.CompileToFile(source, Path.Combine(_scratch, "dll", name + ".dll"));
            var result = ChipSharpBuilder.Build(dll, new BuildOptions
            {
                Target = board,
                TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
                OutputFolder = Path.Combine(_scratch, board, name),
            });

            Assert.True(File.Exists(result.OutputPath), $"{name} for {board}");
        }
    }
}

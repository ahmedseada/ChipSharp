using System.Text;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// C# samples built for esp32-devkitc and esp32s3-devkitc the whole way, as <c>chipsharp build</c> builds them (the llvm
/// code generator for xtensa, the runtime "xtensa" and its start-up, vectors and failures; <see cref="XtensaBuild"/>,
/// with the tests' console that keeps the text in RAM until wave 1's runtimes have UART0), run on chipsim's ESP32 and
/// ESP32-S3 from the ROM's hand-off: each finishes (the runtime's halt) and its console holds what dotnet prints.
/// </summary>
public sealed class Esp32SampleSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    public static TheoryData<string, string> BoardsAndSamples()
    {
        var data = new TheoryData<string, string>();
        foreach (var board in (string[])["esp32-devkitc", "esp32s3-devkitc"])
        {
            foreach (var sample in (string[])["Arithmetic", "BitOps", "Fibonacci", "FactorialLong", "Gcd", "ForLoops", "FloatMath"])
            {
                data.Add(board, sample);
            }
        }

        return data;
    }

    [XtensaTheory]
    [MemberData(nameof(BoardsAndSamples))]
    public void A_sample_built_for_the_board_prints_what_dotnet_prints_in_chipsim(string board, string sample)
    {
        var source = File.ReadAllText(Path.Combine(Samples.Folder, sample + ".cs"));
        var target = XtensaBuild.WithConsole(board);
        var program = XtensaBuild.Build(source, sample, _scratch, target);
        var console = program.File.Symbols["chipsharp_test_console"];
        var count = program.File.Symbols["chipsharp_test_console_count"];

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = board == "esp32-devkitc" ? "esp32" : "esp32s3",
            Image = program.Elf,
            Milliseconds = 5000,
        });

        var chip = (EspXtensaChip)run.Chip;
        var length = (int)Math.Min(chip.Read(count, 4), 4096);
        var text = Encoding.UTF8.GetString([.. Enumerable.Range(0, length).Select(i => (byte)chip.Read(console + (uint)i, 1))]);
        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            $"{run}\nconsole: {text}");
        Assert.Equal(Encoding.UTF8.GetString(Samples.ExpectedOutput(sample)).Replace("\r\n", "\n", StringComparison.Ordinal),
            text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}

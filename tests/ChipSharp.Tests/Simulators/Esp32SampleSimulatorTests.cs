using System.Text;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Esp32;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// C# samples built for esp32-devkitc and esp32s3-devkitc the whole way, as <c>chipsharp build</c> builds them (the llvm
/// code generator for xtensa, the runtime "xtensa" and its start-up, vectors and failures; <see cref="XtensaBuild"/>:
/// each console is its runtime's, the ESP32's on UART0, the S3's on UART0 and its USB Serial/JTAG port, the same text),
/// run on chipsim's ESP32 and ESP32-S3 from the ROM's hand-off: each finishes (the runtime's halt) and its console holds
/// what dotnet prints.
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

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = board == "esp32-devkitc" ? "esp32" : "esp32s3",
            Image = program.Elf,
            Milliseconds = 5000,
        });

        string text;
        if (program.File.Symbols.TryGetValue("chipsharp_test_console", out var console))
        {
            var chip = (EspXtensaChip)run.Chip;
            var length = (int)Math.Min(chip.Read(program.File.Symbols["chipsharp_test_console_count"], 4), 4096);
            text = Encoding.UTF8.GetString([.. Enumerable.Range(0, length).Select(i => (byte)chip.Read(console + (uint)i, 1))]);
        }
        else
        {
            text = Encoding.UTF8.GetString(run.SerialOf("UART0"));
            if (board == "esp32s3-devkitc")
            {
                // the S3's console writes its USB Serial/JTAG port the same
                Assert.Equal(text, Encoding.UTF8.GetString(run.SerialOf("USB")));
            }
        }
        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            $"{run}\nconsole: {text}");
        Assert.Equal(Encoding.UTF8.GetString(Samples.ExpectedOutput(sample)).Replace("\r\n", "\n", StringComparison.Ordinal),
            text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}

using System.Text;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;

namespace ChipSharp.Tests.Simulators;

/// <summary>
/// C# samples built for esp32-devkitc and esp32s3-devkitc the whole way, as <c>chipsharp build</c> builds them (the llvm
/// code generator for xtensa, the runtime "xtensa" and its start-up, vectors and failures; <see cref="XtensaBuild"/>:
/// the ESP32's console is its runtime's, UART0; the S3's the tests' console that keeps the text in RAM until its runtime
/// has one), run on chipsim's ESP32 and ESP32-S3 from the ROM's hand-off: each finishes (the runtime's halt) and its
/// console holds what dotnet prints.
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

        var run = XtensaBuild.Run(program, board, 5000);

        var text = run.Text;
        Assert.True(run.Ended, run.ToString());
        Assert.Equal(Encoding.UTF8.GetString(Samples.ExpectedOutput(sample)).Replace("\r\n", "\n", StringComparison.Ordinal),
            text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// The tests' console keeps 4 KB: each time it fills, the run's hook at chipsharp_test_console_flush takes the text
    /// out, so a longer text comes out whole and in order.
    /// </summary>
    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void A_text_longer_than_the_tests_console_comes_out_whole_in_chipsim(string board)
    {
        const string source = """
            using System;
            class Program
            {
                static void Main()
                {
                    for (int line = 0; line < 1000; line++) Console.WriteLine("line " + line + " of the text");
                }
            }
            """;
        var program = XtensaBuild.Build(source, "LongText", _scratch, XtensaBuild.WithConsole(board, XtensaBuild.Heap(board)));

        var run = XtensaBuild.Run(program, board, 5000);

        Assert.True(run.Ended, run.ToString());
        var expected = string.Concat(Enumerable.Range(0, 1000).Select(line => $"line {line} of the text\n"));
        Assert.True(expected.Length > 4 * XtensaBuild.ConsoleSize);
        Assert.Equal(expected, run.Text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}

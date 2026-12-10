using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' external memories on the simulated Pico (no heap), end to end on the simulators' models of the
/// chips (tools/rp2040-sim/devices), each part on two of its chips: what each test shows, its name says.
/// </summary>
public sealed partial class ExternalMemorySimulatorTests : IDisposable
{
    private const string Fill = """
            Span<byte> data = stackalloc byte[LENGTH];
            Span<byte> back = stackalloc byte[LENGTH];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 7 % 251 + 1);
            }

        """;

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    public async Task Sram23_on_a_23LC1024_and_a_23K256_sets_sequential_mode_and_reads_back_what_it_wrote()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 16_000_000, mode: 0);
            var big = new Sram23(bus: 0, cs: 17, size: 131_072);
            var small = new Sram23(bus: 0, cs: 20, size: 32_768);
            Console.WriteLine($"{big.Open()} {small.Open()} {big.Size} {small.Size}");
            """ + Fill.Replace("LENGTH", "300", StringComparison.Ordinal) + """
            Console.WriteLine($"{big.Write(0x1FF00, data.Slice(0, 256))} {big.Read(0x1FF00, back.Slice(0, 256))} {back.Slice(0, 256).SequenceEqual(data.Slice(0, 256))}");
            Console.WriteLine($"{small.Write(0x7ED4, data)} {small.Read(0x7ED4, back)} {back.SequenceEqual(data)} {small.Write(0x7FFF, data.Slice(0, 2))}");
            """, "Sram23Sim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=23lc1024@17", "--spi", "0=23k256@20");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True True 131072 32768\r\nTrue True True\r\nTrue True True False\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "SPI0 23LC1024 mode sequential",
                "SPI0 23K256 mode sequential",
                "SPI0 23LC1024 write 0x01ff00, 128 bytes",
                "SPI0 23LC1024 write 0x01ff80, 128 bytes",
                "SPI0 23K256 write 0x7ed4, 128 bytes",              // to the memory's last byte
                "SPI0 23K256 write 0x7f54, 128 bytes",
                "SPI0 23K256 write 0x7fd4, 44 bytes",
            ],
            After(run, "SPI0 23"));
    }

    private static List<string> Lines(SimulatorRun run) =>
        [.. run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success).Select(m => m.Groups[1].Value)];

    /// <summary>The lines that start with <paramref name="prefix"/>, without their times.</summary>
    private static List<string> After(SimulatorRun run, string prefix) =>
        [.. Lines(run).Where(line => line.StartsWith(prefix, StringComparison.Ordinal))];

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (.+)$")]
    private static partial Regex TimedLine();

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);
}

using System.Globalization;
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

    [SimulatorFact]
    public async Task Aps6404_resets_reads_its_ID_and_keeps_every_transfer_within_its_page_and_tCEM_at_33_and_62_5_MHz()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 33_000_000, mode: 0);
            var ram = new Aps6404(bus: 0, cs: 17, frequency: 33_000_000);
            var fast = new Aps6404(bus: 0, cs: 17, frequency: 62_500_000);
            Console.WriteLine($"{ram.Open()} {ram.Id:X6} {ram.Size} {fast.Open()}");
            """ + Fill.Replace("LENGTH", "600", StringComparison.Ordinal) + """
            Console.WriteLine($"{ram.Write(0x7FFB00, data)} {ram.Read(0x7FFB00, back)} {back.SequenceEqual(data)}");
            Console.WriteLine($"{ram.Read(0x7FFFFF, back.Slice(0, 2))} {ram.Write(-1, data.Slice(0, 1))}");

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 62_500_000, mode: 0);
            back.Clear();
            Console.WriteLine($"{fast.Read(0x7FFB00, back)} {back.SequenceEqual(data)} {fast.Write(0x10, data)} {fast.Read(0x10, back)} {back.SequenceEqual(data)}");
            """, "Aps6404Sim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 300, "--spi", "0=aps6404@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True 0D5D40 8388608 True\r\nTrue True True\r\nFalse False\r\nTrue True True True True\r\n",
            Encoding.UTF8.GetString(run.Uart0));
        var lines = After(run, "SPI0 APS6404L");
        Assert.Equal(["SPI0 APS6404L reset", "SPI0 APS6404L reset"], lines.Take(2));
        Assert.DoesNotContain(lines, line => line.Contains("crossed", StringComparison.Ordinal)
            || line.Contains("tCEM", StringComparison.Ordinal) || line.Contains("before the reset", StringComparison.Ordinal)
            || line.Contains("not modelled", StringComparison.Ordinal) || line.Contains("above its", StringComparison.Ordinal));

        // the summary: chip select low for less than tCEM, the processor's time per byte and the pin writes included
        var summary = Assert.Single(lines, line => line.Contains("at most", StringComparison.Ordinal));
        var longest = double.Parse(LowAtMost().Match(summary).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(longest, 1.0, 7.0);
        Assert.Contains(Lines(run), line => line.StartsWith("SPI0 mode 0, 31250000 Hz", StringComparison.Ordinal));
        Assert.Contains(Lines(run), line => line.StartsWith("SPI0 mode 0, 62500000 Hz", StringComparison.Ordinal));
    }

    private static List<string> Lines(SimulatorRun run) =>
        [.. run.Output.Split('\n').Select(line => TimedLine().Match(line.TrimEnd('\r'))).Where(m => m.Success).Select(m => m.Groups[1].Value)];

    /// <summary>The lines that start with <paramref name="prefix"/>, without their times.</summary>
    private static List<string> After(SimulatorRun run, string prefix) =>
        [.. Lines(run).Where(line => line.StartsWith(prefix, StringComparison.Ordinal))];

    [GeneratedRegex(@"^\[\s*[0-9.]+ ms\] (.+)$")]
    private static partial Regex TimedLine();

    [GeneratedRegex(@"low ([0-9.]+) us at most")]
    private static partial Regex LowAtMost();

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);
}

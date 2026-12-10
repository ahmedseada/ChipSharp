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

    [SimulatorFact]
    public async Task Mb85rs_on_an_MB85RS64_and_an_MB85RS2MTA_writes_after_WREN_and_reads_back()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
            var small = new Mb85rs(bus: 0, cs: 17, size: 8192);
            var big = new Mb85rs(bus: 0, cs: 20, size: 262_144);
            var none = new Mb85rs(bus: 0, cs: 21, size: 8192);
            Console.WriteLine($"{small.Open()} {big.Open()} {none.Open()}");
            """ + Fill.Replace("LENGTH", "200", StringComparison.Ordinal) + """
            Console.WriteLine($"{small.Write(0x1F00, data)} {small.Read(0x1F00, back)} {back.SequenceEqual(data)}");
            back.Clear();
            Console.WriteLine($"{big.Write(0x3FF00, data)} {big.Read(0x3FF00, back)} {back.SequenceEqual(data)} {none.Write(0, data)}");
            """, "Mb85rsSim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--spi", "0=mb85rs64@17", "--spi", "0=mb85rs2m@20");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True True False\r\nTrue True True\r\nTrue True True False\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "SPI0 MB85RS64 write 0x1f00, 128 bytes",
                "SPI0 MB85RS64 write 0x1f80, 72 bytes",
                "SPI0 MB85RS2M write 0x03ff00, 128 bytes",
                "SPI0 MB85RS2M write 0x03ff80, 72 bytes",
            ],
            After(run, "SPI0 MB85RS"));
    }

    [SimulatorFact]
    public async Task Eeprom25_on_a_25LC256_and_a_25LC040A_splits_at_the_pages_and_waits_for_each()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
            var big = new Eeprom25(bus: 0, cs: 17, size: 32_768);
            var small = new Eeprom25(bus: 0, cs: 20, size: 512, page: 16);
            Console.WriteLine($"{big.Open()} {small.Open()}");
            """ + Fill.Replace("LENGTH", "100", StringComparison.Ordinal) + """
            Console.WriteLine($"{big.Write(0x10F0, data)} {big.Read(0x10F0, back)} {back.SequenceEqual(data)}");
            back.Clear();
            Console.WriteLine($"{small.Write(0xF8, data.Slice(0, 20))} {small.Read(0xF8, back.Slice(0, 20))} {back.Slice(0, 20).SequenceEqual(data.Slice(0, 20))}");
            """, "Eeprom25Sim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 300, "--spi", "0=25lc256@17", "--spi", "0=25lc040@20");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True True\r\nTrue True True\r\nTrue True True\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "SPI0 25LC256 write 0x10f0, 16 bytes",
                "SPI0 25LC256 write 0x1100, 64 bytes",
                "SPI0 25LC256 write 0x1140, 20 bytes",
                "SPI0 25LC040 write 0x00f8, 8 bytes",
                "SPI0 25LC040 write 0x0100, 12 bytes",
            ],
            After(run, "SPI0 25LC"));
    }

    [SimulatorFact]
    public async Task At24c_drives_Fujitsus_I2C_FRAMs_the_MB85RC256V_both_halves_of_the_MB85RC1MT_and_the_MB85RC16()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
            var fram = new At24c(bus: 0, address: 0x50, size: 32768);           // an MB85RC256V
            var low = new At24c(bus: 0, address: 0x52, size: 65536);            // an MB85RC1MT (A2 A1 = 0 1): its lower 64 KB
            var high = new At24c(bus: 0, address: 0x53, size: 65536);           // and its upper 64 KB, A16 in the address
            Console.WriteLine($"{fram.Open()} {low.Open()} {high.Open()}");
            """ + Fill.Replace("LENGTH", "100", StringComparison.Ordinal) + """
            Console.WriteLine($"{fram.Write(0x7F00, data)} {fram.Read(0x7F00, back)} {back.SequenceEqual(data)}");
            Console.WriteLine($"{low.Write(0xFFF0, data.Slice(0, 16))} {high.Write(0, data.Slice(16, 16))} {high.Read(0, back.Slice(0, 16))} {back.Slice(0, 16).SequenceEqual(data.Slice(16, 16))} {low.Read(0xFFF0, back.Slice(0, 16))} {back.Slice(0, 16).SequenceEqual(data.Slice(0, 16))}");

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var small = new At24c(bus: 1, address: 0x50, size: 2048);           // an MB85RC16: A10-A8 in the address
            Console.WriteLine($"{small.Open()} {small.Write(0x5F0, data.Slice(0, 32))} {small.Read(0x5F0, back.Slice(0, 32))} {back.Slice(0, 32).SequenceEqual(data.Slice(0, 32))}");
            """, "FramI2cSim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 300,
            "--i2c", "0:0x50=mb85rc256", "--i2c", "0:0x52=mb85rc1m", "--i2c", "1:0x50=mb85rc16");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True True True\r\nTrue True True\r\nTrue True True True True True\r\nTrue True True True\r\n",
            Encoding.UTF8.GetString(run.Uart0));

        // each page written (the AT24C256's 64 bytes) is followed by one probe (a read of a byte), answered at once: no write
        // cycle to wait for
        var fram = After(run, "I2C0 0x50");
        Assert.Equal(
            ["read", "write 7f 00", "read", "write 7f 40", "read", "write 7f 00, read"],
            fram.Select(line => Shape().Match(line).Value));
        Assert.Contains(After(run, "I2C0 0x53"), line => line.StartsWith("I2C0 0x53 write 00 00 ", StringComparison.Ordinal));

        // the MB85RC16's 2 KB as eight blocks of 256: 0x5F0 at 0x55, 0x600 at 0x56
        Assert.Contains(After(run, "I2C1 0x55"), line => line.StartsWith("I2C1 0x55 write f0 ", StringComparison.Ordinal));
        Assert.Contains(After(run, "I2C1 0x56"), line => line.StartsWith("I2C1 0x56 write 00 ", StringComparison.Ordinal));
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

    // a transfer's kind and its first two bytes: "write 7f 00", "read" (a probe), "write 7f 00, read"
    [GeneratedRegex(@"(?<=0x[0-9a-f]{2} )(?:read|write(?: [0-9a-f]{2} [0-9a-f]{2})?(?:.*, read)?)")]
    private static partial Regex Shape();

    private PicoProgram Build(string source, string name) =>
        PicoBuild.Build(source, name, _scratch, NoHeap, [PicoBuild.ComponentsAssembly]);
}

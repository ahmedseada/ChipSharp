using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// Fat on the external memories, on the simulated Pico (no heap), end to end on the simulators' models of the chips
/// (tools/rp2040-sim/devices: spi-memory.mjs, mb85rc.mjs): a new MB85RS256 SPI FRAM through Mb85rsBlocks, which Fat
/// finds empty, formats FAT12 and writes a file across clusters to, read back after a remount, the FRAM's bytes (the
/// model's file after the run) whole by <see cref="FatImageView"/>; and a 25LC256 SPI EEPROM through Eeprom25Blocks and
/// an MB85RC256V I2C FRAM through At24cBlocks, two volumes at once, a log appended to on each and read back, the EEPROM
/// written only where the bytes changed.
/// </summary>
public sealed partial class MemoryBlocksSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    public async Task Fat_formats_a_new_MB85RS256_through_Mb85rsBlocks_writes_a_file_reads_it_back_and_the_FRAM_is_whole()
    {
        Directory.CreateDirectory(_scratch);
        var image = Path.Combine(_scratch, "fram.bin");
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
            var fram = new Mb85rs(bus: 0, cs: 17, size: 32768);
            Console.WriteLine(fram.Open());
            var blocks = new Mb85rsBlocks(fram);
            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<Mb85rsBlocks>(blocks, sector);
            var mounted = disk.Mount();
            Console.WriteLine($"{mounted} {(int)disk.Error}");
            if (!mounted && disk.Error == FatError.NoFileSystem)
            {
                mounted = disk.Format();
            }

            Console.WriteLine($"{mounted} {(int)disk.Type} {disk.Clusters} {blocks.BlockCount}");
            Span<byte> data = stackalloc byte[100];
            if (disk.CreateDirectory("LOGS") && disk.Create("LOGS/DATA.BIN", out var file))
            {
                for (var piece = 0; piece < 15; piece++)
                {
                    for (var i = 0; i < data.Length; i++)
                    {
                        data[i] = (byte)((piece * 100 + i) % 251);
                    }

                    disk.Write(ref file, data);
                }

                Console.WriteLine($"{file.Size} {disk.Close(ref file)}");
            }

            var again = new Fat<Mb85rsBlocks>(blocks, sector);
            var read = 0;
            var wrong = 0;
            if (again.Mount() && again.Open("LOGS/DATA.BIN", out var back))
            {
                int count;
                while ((count = again.Read(ref back, data)) > 0)
                {
                    for (var i = 0; i < count; i++)
                    {
                        if (data[i] != (byte)((read + i) % 251))
                        {
                            wrong++;
                        }
                    }

                    read += count;
                }
            }

            Console.WriteLine($"{read} {wrong} {again.FreeClusters()}");
            """, "FramFat");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 2000, "--spi", $"0=mb85rs256@17={image}");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal("True\r\nFalse 2\r\nTrue 12 61 64\r\n1500 True\r\n1500 0 57\r\n", Encoding.UTF8.GetString(run.Uart0));

        // the FRAM's bytes after the run, as the model wrote them back: a whole FAT12 volume with the file in it
        var view = new FatImageView(File.ReadAllBytes(image));
        Assert.True(view.Fat12);
        Assert.Empty(view.Problems());
        Assert.Equal(Enumerable.Range(0, 1500).Select(i => (byte)(i % 251)), view.Read("LOGS/DATA.BIN"));
        var lines = After(run, "SPI0 MB85RS256");
        Assert.Contains(lines, line => line.StartsWith("SPI0 MB85RS256 write 0x", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("refused", StringComparison.Ordinal)
            || line.Contains("not modelled", StringComparison.Ordinal));
    }

    [SimulatorFact]
    public async Task A_25LC256_through_Eeprom25Blocks_and_an_MB85RC256V_through_At24cBlocks_hold_two_volumes_at_once()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 4_000_000, mode: 0);
            I2c.Open(0, sda: 4, scl: 5, frequency: 400_000);
            var eeprom = new Eeprom25(bus: 0, cs: 17, size: 32768);
            var fram = new At24c(bus: 0, address: 0x50, size: 32768);
            Console.WriteLine($"{eeprom.Open()} {fram.Open()}");
            Span<byte> one = stackalloc byte[512];
            Span<byte> two = stackalloc byte[512];
            var spi = new Fat<Eeprom25Blocks>(new Eeprom25Blocks(eeprom), one);
            var i2c = new Fat<At24cBlocks>(new At24cBlocks(fram), two);
            Console.WriteLine($"{spi.Mount() || spi.Format()} {i2c.Mount() || i2c.Format()} {spi.Clusters} {i2c.Clusters}");

            Span<byte> line = stackalloc byte[8];
            "line 0\r\n"u8.CopyTo(line);
            for (var n = 1; n <= 3; n++)
            {
                line[5] = (byte)('0' + n);
                if (spi.Append("LOG.TXT", out var a))
                {
                    spi.Write(ref a, line);
                    spi.Close(ref a);
                }

                if (i2c.Append("LOG.TXT", out var b))
                {
                    i2c.Write(ref b, line);
                    i2c.Close(ref b);
                }
            }

            Span<byte> text = stackalloc byte[64];
            Span<byte> expected = stackalloc byte[24];                    // line 1 to line 3
            for (var n = 0; n < 3; n++)
            {
                "line 0\r\n"u8.CopyTo(expected.Slice(8 * n));
                expected[8 * n + 5] = (byte)('1' + n);
            }

            var spiRead = spi.Open("LOG.TXT", out var c) ? spi.Read(ref c, text) : -1;
            var spiSame = spiRead == expected.Length && text.Slice(0, expected.Length).SequenceEqual(expected);
            text.Clear();
            var i2cRead = i2c.Open("LOG.TXT", out var d) ? i2c.Read(ref d, text) : -1;
            var i2cSame = i2cRead == expected.Length && text.Slice(0, expected.Length).SequenceEqual(expected);
            Console.WriteLine($"{spiRead} {spiSame} {i2cRead} {i2cSame} {(int)spi.Error} {(int)i2c.Error}");
            """, "EepromFat");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 3000, "--spi", "0=25lc256@17", "--i2c", "0:0x50=mb85rc256");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("the program has finished", run.Stopped);
        Assert.Equal("True True\r\nTrue True 61 61\r\n24 True 24 True 0 0\r\n", Encoding.UTF8.GetString(run.Uart0));

        // the EEPROM's page writes, the model's array zeros at first: the format's 9 (the FAT's first three bytes, the boot
        // sector's 8 pages; the root is zeros already), the first line's 4 (its directory entry, its FAT entry, its 8 bytes,
        // its entry's cluster and size), then 2 a line (the data's page, the size's): 17 pages, where the 11 blocks
        // written whole would be 88
        var writes = After(run, "SPI0 25LC256 write");
        Assert.Equal(17, writes.Count);
        Assert.All(writes, line => Assert.DoesNotContain("wrapped", line, StringComparison.Ordinal));
        Assert.DoesNotContain(Lines(run), line => line.Contains("refused", StringComparison.Ordinal)
            || line.Contains("not modelled", StringComparison.Ordinal) || line.Contains("ignored", StringComparison.Ordinal));
        Assert.Contains(Lines(run), line => line.StartsWith("I2C0 0x50 write ", StringComparison.Ordinal));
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

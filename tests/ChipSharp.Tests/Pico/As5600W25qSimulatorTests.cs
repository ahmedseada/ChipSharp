using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Pico;

/// <summary>
/// ChipSharp.Components' As5600, W25q and W25qBlocks on the simulated Pico (no heap), end to end on the simulators' models
/// of the parts (tools/rp2040-sim/devices: as5600.mjs, w25q.mjs): the AS5600's raw angle, magnet, magnitude and start
/// position over I2C1 (a write of ZPOS keeping the register's upper four bits, never a write of BURN) and a sensor with no
/// magnet on I2C0; the W25Q32's JEDEC ID, an erase, a program across page ends read back with Read and Fast Read,
/// protection refusing a program and an erase, the status registers, a one-time bit refused, power-down and its
/// release, over SPI0; and Fat on the flash through W25qBlocks: an mkfs.fat FAT16 volume put on the model, a file read
/// and the sensor's angle appended to a log, the flash's bytes after the run whole by <see cref="FatImageView"/>.
/// </summary>
public sealed partial class As5600W25qSimulatorTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private TargetDescription NoHeap => new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
        ("pico-no-heap", """{ "inherits": "pico", "capabilities": { "heap": false } }"""))).Load("pico-no-heap");

    [SimulatorFact]
    public async Task As5600_reads_the_angle_magnet_and_magnitude_and_moves_its_start_keeping_ZPOS_upper_bits()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            var knob = new As5600(bus: 1);
            Console.WriteLine($"{knob.Open()} {(int)knob.Magnet()} {knob.Status():X2} {knob.RawAngle()} {knob.Angle()} {knob.Magnitude()}");
            Console.WriteLine($"{As5600.ToCentidegrees(knob.RawAngle())} {knob.ZeroPosition()} {knob.MaxPosition()}");
            Console.WriteLine($"{knob.SetZeroPosition(knob.RawAngle() - 100)} {knob.ZeroPosition()} {knob.Angle()}");
            Console.WriteLine($"{knob.SetMaxPosition(3000)} {knob.MaxPosition()} {knob.SetZeroPosition(4096)}");

            I2c.Open(0, sda: 4, scl: 5, frequency: 100_000);
            var empty = new As5600(bus: 0);
            Console.WriteLine($"{empty.Open()} {(int)empty.Magnet()} {empty.Status():X2} {empty.Magnitude()}");
            """, "As5600Sim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 200, "--i2c", "1:0x36=as5600@1024", "--i2c", "0:0x36=as5600@none");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("True 4 20 1024 1024 2000\r\n9000 0 0\r\nTrue 924 100\r\nTrue 3000 False\r\nTrue 1 00 0\r\n",
            Encoding.UTF8.GetString(run.Uart0));

        // the 12-bit registers read in pairs; ZPOS (924, 0x39C) and MPOS (3000, 0xBB8) read, then written with the upper
        // four bits of their first register as they were (the model's 0101)
        var bus = After(run, "I2C1 0x36 write");
        Assert.Contains("I2C1 0x36 write 0c, read 04 00", bus);
        Assert.Contains("I2C1 0x36 write 1b, read 07 d0", bus);
        Assert.Contains("I2C1 0x36 write 01, read 50 00", bus);
        Assert.Contains("I2C1 0x36 write 01 53 9c", bus);
        Assert.Contains("I2C1 0x36 write 03 5b b8", bus);
        Assert.DoesNotContain(Lines(run), line => line.Contains("write ff", StringComparison.Ordinal)
            || line.Contains("BURN", StringComparison.Ordinal));
    }

    [SimulatorFact]
    public async Task W25q_erases_programs_across_pages_reads_back_and_is_refused_while_protected_on_the_W25Q32_model()
    {
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
            var flash = new W25q(bus: 0, cs: 17);
            Console.WriteLine($"{flash.Open()} {flash.JedecId:X6} {flash.Size}");
            Span<byte> data = stackalloc byte[300];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i % 251);
            }

            Span<byte> back = stackalloc byte[300];
            Console.WriteLine($"{flash.EraseSector(0x1000)} {flash.Program(0x10F0, data)}");
            Console.WriteLine($"{flash.Read(0x10F0, back)} {back.SequenceEqual(data)} {flash.FastRead(0x10F0, back)} {back.SequenceEqual(data)}");
            Console.WriteLine($"{flash.Protect(true)} {flash.ReadStatus(1):X2} {flash.Program(0x2000, data.Slice(0, 4))} {flash.EraseSector(0x1000)}");
            Console.WriteLine($"{flash.Protect(false)} {flash.ReadStatus(1):X2} {flash.ReadStatus(2):X2} {flash.ReadStatus(3):X2}");
            Console.WriteLine($"{flash.WriteStatus(2, 0x0A)} {flash.IsBusy()}");
            flash.Sleep();
            Console.WriteLine($"{flash.Read(0, back)} {flash.Open()} {flash.Read(0x10F0, back.Slice(0, 4))} {back[3]}");
            """, "W25qSim");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 500, "--spi", "0=w25q32@17");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(
            "True EF4016 4194304\r\nTrue True\r\nTrue True True True\r\nTrue 1C False False\r\nTrue 00 02 60\r\nFalse False\r\n" +
            "False True True 3\r\n",
            Encoding.UTF8.GetString(run.Uart0));
        Assert.Equal(
            [
                "SPI0 W25Q32 erase sector 0x001000",
                "SPI0 W25Q32 program 0x0010f0, 16 bytes",           // up to the page's end, then whole pages
                "SPI0 W25Q32 program 0x001100, 256 bytes",
                "SPI0 W25Q32 program 0x001200, 28 bytes",
                "SPI0 W25Q32 status 1 = 1c",
                "SPI0 W25Q32 program 0x002000 refused: protected",
                "SPI0 W25Q32 erase sector 0x001000 refused: protected",
                "SPI0 W25Q32 status 1 = 00",
                "SPI0 W25Q32 power-down",
                "SPI0 W25Q32 released",
            ],
            After(run, "SPI0 W25Q32"));
    }

    [SimulatorFact]
    public async Task Fat_on_the_flash_through_W25qBlocks_reads_a_file_and_logs_the_sensors_angle_the_flash_whole_after()
    {
        var image = Path.Combine(_scratch, "flash.bin");
        Directory.CreateDirectory(_scratch);
        var original = FatImageDevice.Load("fat16-frag.img");
        File.WriteAllBytes(image, original);
        var program = Build("""
            using System;
            using ChipSharp.Components;
            using ChipSharp.Hardware;

            I2c.Open(1, sda: 26, scl: 27, frequency: 400_000);
            Spi.Open(0, sck: 18, tx: 19, rx: 16, frequency: 8_000_000, mode: 0);
            var knob = new As5600(bus: 1);
            var flash = new W25q(bus: 0, cs: 17);
            if (!knob.Open() || !flash.Open())
            {
                Console.WriteLine("no parts");
                return;
            }

            var blocks = new W25qBlocks(flash);
            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<W25qBlocks>(blocks, sector);
            Console.WriteLine($"{disk.Mount()} {(int)disk.Type} {blocks.BlockCount}");
            Span<byte> text = stackalloc byte[64];
            if (disk.Open("HELLO.TXT", out var hello))
            {
                var count = disk.Read(ref hello, text);
                for (var i = 0; i < count; i++)
                {
                    Console.Write((char)text[i]);
                }
            }

            // the angle in hundredths of a degree, as text, appended to LOG.TXT
            var centidegrees = As5600.ToCentidegrees(knob.RawAngle());
            var length = 0;
            for (var place = 10000; place > 0; place /= 10)
            {
                if (centidegrees >= place || place == 1 || length > 0)
                {
                    text[length++] = (byte)('0' + centidegrees / place % 10);
                }
            }

            text[length++] = (byte)'\r';
            text[length++] = (byte)'\n';
            if (disk.Append("LOG.TXT", out var log))
            {
                var written = disk.Write(ref log, text.Slice(0, length));
                Console.WriteLine($"{written} {disk.Close(ref log)} {blocks.Flush()}");
            }
            """, "FlashLog");

        var run = await Rp2040Simulator.RunAsync(program.Uf2, 3000, "--i2c", "1:0x36=as5600@1024", "--spi", $"0=w25q32@17={image}");

        Assert.True(run.ExitCode == 0, run.ToString());
        var hello = new FatImageView(original).Read("HELLO.TXT");
        var said = Encoding.UTF8.GetString(run.Uart0);
        Assert.StartsWith("True 16 8192\r\n", said, StringComparison.Ordinal);
        Assert.Contains(Encoding.ASCII.GetString(hello).TrimEnd('\r', '\n'), said, StringComparison.Ordinal);
        Assert.EndsWith("6 True True\r\n", said, StringComparison.Ordinal);

        // the flash's bytes after the run, written back by the model: a whole volume, with the log and the rest as it was
        var flash = File.ReadAllBytes(image);
        var view = new FatImageView(flash);
        Assert.Empty(view.Problems());
        Assert.Equal("9000\r\n"u8.ToArray(), view.Read("LOG.TXT"));
        Assert.Equal(hello, view.Read("HELLO.TXT"));

        // every sector written was erased first, then programmed, and none of it while protected
        var lines = After(run, "SPI0 W25Q32");
        Assert.Contains(lines, line => line.StartsWith("SPI0 W25Q32 erase sector", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("refused", StringComparison.Ordinal)
            || line.Contains("not modelled", StringComparison.Ordinal));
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

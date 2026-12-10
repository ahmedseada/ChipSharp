using System.Text;
using ChipSharp.Tests.Stm32h743;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// ChipSharp.Hardware's ExternalFlash on the WeAct MiniSTM32H743 in Renode, whose QUADSPI has a W25Q64 model behind it
/// (<see cref="RenodeMachine.H743"/>: Renode's GenericSpiFlash with the W25Q64's ID, its memory at 0x90000000): the
/// bring-up (the ID, the size), the memory-mapped window read through Registers.Read, a write, its refusal over bytes that
/// are not erased, an erase, sectors and a 64 KB block; ChipSharp.Components' FAT volume and settings over it
/// (ExternalFlashArea); and the example examples/h743-external-flash. The flash starts erased in each run.
/// </summary>
public sealed class H743ExternalFlashRenodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [RenodeFact]
    [RunsLong]
    public async Task ExternalFlash_writes_erases_and_reads_through_the_mapped_window()
    {
        const string Source = """
            using System;
            using ChipSharp.Hardware;

            Console.WriteLine("size " + ExternalFlash.Size + " at " + ExternalFlash.Address.ToString("X8"));
            Span<byte> bytes = stackalloc byte[300];
            ExternalFlash.Read(0, bytes);
            var erased = true;
            foreach (var b in bytes)
            {
                erased &= b == 0xFF;
            }

            Console.WriteLine("erased " + erased);
            Console.WriteLine("write " + ExternalFlash.Write(0, "hello"u8));
            Console.WriteLine("word " + Registers.Read(ExternalFlash.Address).ToString("X8"));
            Console.WriteLine("again " + ExternalFlash.Write(0, "jello"u8));
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)i;
            }

            // across a page's end (256 bytes): two page programs
            Console.WriteLine("pages " + ExternalFlash.Write(200, bytes));
            Span<byte> back = stackalloc byte[300];
            ExternalFlash.Read(200, back);
            Console.WriteLine("back " + back.SequenceEqual(bytes));
            Console.WriteLine("erase " + ExternalFlash.Erase(0, ExternalFlash.EraseSize));
            ExternalFlash.Read(0, back[..5]);
            Console.WriteLine("after " + back[0] + " " + back[4]);
            // a 64 KB block, then two sectors past it
            ExternalFlash.Write(0x10000 + 4096 + 7, "x"u8);
            Console.WriteLine("block " + ExternalFlash.Erase(0x10000, 0x12000));
            ExternalFlash.Read(0x10000 + 4096 + 7, back[..1]);
            Console.WriteLine("gone " + back[0]);
            ExternalFlash.Write(ExternalFlash.Size - 4, "last"u8);
            ExternalFlash.Read(ExternalFlash.Size - 4, back[..4]);
            Console.WriteLine("end " + (char)back[0] + (char)back[3]);
            """;

        var run = await RunAsync(Source, "FlashMapped", 400);

        Assert.Equal(
            "size 8388608 at 90000000\nerased True\nwrite True\nword 6C6C6568\nagain False\npages True\nback True\n" +
            "erase True\nafter 255 255\nblock True\ngone 255\nend lt\n",
            run);
    }

    [RenodeFact]
    [RunsLong]
    public async Task A_FAT_volume_and_settings_live_in_the_external_flash()
    {
        const string Source = """
            using System;
            using ChipSharp.Components;

            var blocks = new StorageBlocksCore<ExternalFlashArea>(default, blocks: 128);
            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<StorageBlocksCore<ExternalFlashArea>>(blocks, sector);
            Console.WriteLine($"blocks {blocks.BlockCount}");
            Console.WriteLine($"format {disk.Format()} {disk.Type}");
            if (disk.Create("LOG.TXT", out var log))
            {
                disk.Write(ref log, "hello from QUADSPI\n"u8);
                disk.Close(ref log);
            }

            Console.WriteLine($"flush {blocks.Flush()}");
            var settings = new SettingsCore<ExternalFlashArea>(default);
            Console.WriteLine($"setting {settings.SetInt(1, 42)}");
            var again = new Fat<StorageBlocksCore<ExternalFlashArea>>(
                new StorageBlocksCore<ExternalFlashArea>(default, blocks: 128), sector);
            Span<byte> text = stackalloc byte[32];
            var count = again.Mount() && again.Open("LOG.TXT", out var file) ? again.Read(ref file, text) : -1;
            Console.WriteLine($"read {count} {settings.GetInt(1)}");
            """;

        var run = await RunAsync(Source, "FlashFat", 4000, components: true);

        Assert.Equal("blocks 128\nformat True Fat12\nflush True\nsetting True\nread 19 42\n", run);
    }

    [RenodeFact]
    [RunsLong]
    public async Task The_example_writes_its_table_once_and_counts_its_boot()
    {
        var built = await H743ExampleTests.BuildAsync("h743-external-flash", _scratch);
        output.WriteLine(built.ToString());
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743, built.Elf, 400),
            Path.Combine(_scratch, "example", "renode"));
        output.WriteLine(run.ToString());

        var lines = run.Text().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.True(run.Stop == RenodeStop.Finished, run.ToString());
        Assert.Equal("External flash: 8 MB at 0x90000000", lines[0]);
        Assert.Equal("Table written: True", lines[1]);
        // every 8th step of the first quarter: 128 at 0, 255 at the quarter (step 64)
        Assert.Equal("128 ################", lines[2]);
        Assert.Equal("255 ###############################", lines[10]);
        Assert.Equal("Boot 1 of this sector", lines[^1]);
    }

    /// <summary>
    /// Builds <paramref name="source"/> for weact-h743 (with ChipSharp.Components when it needs them, copied beside the
    /// program as a project's output folder has them) and runs it in Renode; returns what the console printed.
    /// </summary>
    private async Task<string> RunAsync(string source, string name, double milliseconds, bool components = false)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        var componentsDll = typeof(ChipSharp.Components.Settings).Assembly.Location;
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source],
            components ? [typeof(ChipSharp.Hardware.Pin).Assembly.Location, componentsDll]
                : [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        if (components)
        {
            File.Copy(componentsDll, Path.Combine(folder, Path.GetFileName(componentsDll)));
        }

        var output1 = ChipSharp.Build.ChipSharpBuilder.Build(dll, new ChipSharp.Build.BuildOptions
        {
            Target = "weact-h743",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "weact-h743"),
        }).OutputPath;
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743, output1, milliseconds),
            Path.Combine(folder, "renode"));
        output.WriteLine(run.ToString());
        Assert.True(run.Stop == RenodeStop.Finished, run.ToString());
        return run.Text().ReplaceLineEndings("\n");
    }
}

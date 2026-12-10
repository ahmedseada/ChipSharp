using System.Text;
using ChipSharp.Tests.Conformance;
using ChipSharp.Tests.Support;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// ChipSharp.Components' StorageBlocks on the Blue Pill in Renode (its flash interface the overlay's Python model): a FAT12
/// volume formatted in the storage area after the program (64 blocks of its 1 KB pages, Settings' two units after them),
/// a file written, the blocks flushed, the volume mounted again and the file read back, and a value of Settings beside it.
/// </summary>
public sealed class StorageBlocksRenodeTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [RenodeFact]
    [RunsLong]
    public async Task Fat_formats_a_volume_in_the_Blue_Pills_storage_area_and_reads_its_file_back()
    {
        var chip = RenodeChipSimulator.BluePill;
        const string Source = """
            using System;
            using ChipSharp.Components;

            var blocks = new StorageBlocks(blocks: 64);
            Span<byte> sector = stackalloc byte[512];
            var disk = new Fat<StorageBlocks>(blocks, sector);
            Console.WriteLine($"blocks {blocks.BlockCount}");
            Console.WriteLine($"format {disk.Format()} {disk.Type}");
            if (disk.Create("LOG.TXT", out var log))
            {
                disk.Write(ref log, "hello from flash\n"u8);
                disk.Close(ref log);
            }

            Console.WriteLine($"flush {blocks.Flush()}");
            Console.WriteLine($"setting {Settings.SetInt(1, 42)}");
            var again = new Fat<StorageBlocks>(new StorageBlocks(blocks: 64), sector);
            Span<byte> text = stackalloc byte[32];
            var count = again.Mount() && again.Open("LOG.TXT", out var file) ? again.Read(ref file, text) : -1;
            Console.WriteLine($"read {count} {Settings.GetInt(1)}");
            """;
        // built as the adapter builds, with ChipSharp.Components referenced too and copied next to the program, where the
        // build finds it, as a project's output folder has it; Renode runs the .elf
        var folder = Path.Combine(_scratch, "StorageFat");
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "StorageFat.dll");
        var components = typeof(ChipSharp.Components.Settings).Assembly.Location;
        File.WriteAllBytes(dll, CSharpCompiler.Compile([Source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location, components],
            "StorageFat"));
        File.Copy(components, Path.Combine(folder, Path.GetFileName(components)));
        var output = ChipSharp.Build.ChipSharpBuilder.Build(dll, new ChipSharp.Build.BuildOptions
        {
            Target = chip.Target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, chip.Target),
            KeepIntermediates = true,
        }).OutputPath;
        var image = Path.ChangeExtension(output, ".elf");

        var run = await chip.RunAsync(image, new ChipStimulus(4000));

        Assert.True(run.Stop == ChipStop.Finished, run.ToString());
        Assert.Equal("blocks 64\nformat True Fat12\nflush True\nsetting True\nread 17 42\n",
            Encoding.ASCII.GetString(run.SerialOf(chip.ConsolePort)).ReplaceLineEndings("\n"));
    }
}

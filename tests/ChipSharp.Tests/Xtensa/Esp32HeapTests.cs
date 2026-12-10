using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Esp;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The bigger heap of the ESP32: its DRAM is SRAM2 from 0x3ffb0000 and all of SRAM1 (320 KB, one run of addresses on the
/// data bus), its heap 256 KB of it after the variables' 48 KB, the stack at the top of SRAM1. A program that keeps more
/// arrays than the heap it had (128 KB) and collects garbage around them runs in chipsim and in Espressif's QEMU, booted by
/// the ROM and behind ESP-IDF's bootloader. The ESP32-CAM, whose heap is its PSRAM, keeps SRAM2's 192 KB for its variables and stack.
/// </summary>
public sealed class Esp32HeapTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// What a board's program keeps: <paramref name="Arrays"/> arrays of <paramref name="Ints"/> ints, more than the heap
    /// the board had; then six rounds of <paramref name="Round"/> arrays more, garbage once checked.
    /// </summary>
    private sealed record Fill(int Arrays, int Ints, int Round)
    {
        /// <summary>The kept arrays (8 bytes of header and length each) and the array of them, in the heap's 8-byte blocks.</summary>
        public long Kept => Arrays * (8 + Ints * 4L) + ((8 + Arrays * 4 + 7) & ~7);

        /// <summary>
        /// The program: the arrays kept and checked; then the rounds, each garbage once checked, so the collector makes room
        /// in what the kept ones leave; then the kept ones checked again.
        /// </summary>
        public string Program => """
            using System;

            var kept = Fill(ARRAYS, 0);
            Console.WriteLine("wrong " + Wrong(kept, 0));
            Console.WriteLine("used " + GC.GetTotalMemory(false));
            var bad = 0;
            for (var round = 1; round <= 6; round++)
            {
                bad += Wrong(Fill(ROUND, round), round);
            }

            Console.WriteLine("rounds wrong " + bad);
            Console.WriteLine("after " + GC.GetTotalMemory(true));
            Console.WriteLine("kept wrong " + Wrong(kept, 0));

            static int[][] Fill(int count, int seed)
            {
                var arrays = new int[count][];
                for (var a = 0; a < arrays.Length; a++)
                {
                    arrays[a] = new int[INTS];
                    for (var i = 0; i < arrays[a].Length; i++)
                    {
                        arrays[a][i] = seed * 7 + a * 100_000 + i;
                    }
                }

                return arrays;
            }

            static int Wrong(int[][] arrays, int seed)
            {
                var wrong = 0;
                for (var a = 0; a < arrays.Length; a++)
                {
                    for (var i = 0; i < arrays[a].Length; i++)
                    {
                        if (arrays[a][i] != seed * 7 + a * 100_000 + i)
                        {
                            wrong++;
                        }
                    }
                }

                return wrong;
            }
            """.Replace("ARRAYS", Arrays.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("ROUND", Round.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("INTS", Ints.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// The ESP32: 10 arrays of 4096 ints (160 KB, of the 128 KB heap it had), rounds of 2 (32 KB).
    /// </summary>
    private static Fill FillOf(string board) => new(10, 4096, 2);

    [Fact]
    public void The_ESP32s_DRAM_is_SRAM2s_last_192_KB_and_SRAM1_with_a_heap_of_256_KB_and_the_stack_at_the_top_of_SRAM1()
    {
        var board = XtensaBuild.Board("esp32-devkitc");
        Assert.Equal(new MemoryRegion(0x3FFB_0000, 0x5_0000), board.Memory["dram"]);
        Assert.Equal(256UL << 10, board.HeapSize);

        // the variables' 48 KB first (what the image loads, below SRAM1 and the ROM's data and stack), then the heap, then
        // the stack's 16 KB, which ends at the top of SRAM1
        var script = LinkerScript.Write(board, ChipSettings.Read(board));
        Assert.Contains("dram (rwx) : ORIGIN = 0x3ffb0000, LENGTH = 0xc000", script);
        Assert.Contains("heap (rw) : ORIGIN = 0x3ffbc000, LENGTH = 0x40000", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x3fffc000, LENGTH = 0x4000", script);

        // the ESP32-CAM, whose heap is its PSRAM: the variables and the stack in SRAM2's 192 KB, as before
        var cam = XtensaBuild.Board("esp32-cam");
        Assert.Equal(new MemoryRegion(0x3FFB_0000, 0x3_0000), cam.Memory["dram"]);
        Assert.Contains("stack (rw) : ORIGIN = 0x3ffdc000, LENGTH = 0x4000", LinkerScript.Write(cam, ChipSettings.Read(cam)));
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    public void A_program_keeps_more_arrays_than_the_heap_it_had_and_collects_garbage_around_them_in_chipsim(string board)
    {
        var fill = FillOf(board);
        var program = XtensaBuild.Build(fill.Program, "Fill", _scratch, XtensaBuild.WithConsole(board));
        Assert.Equal(0x3FFB_C000u, program.File.Symbols["__chipsharp_heap_start"]);
        Assert.Equal(0x3FFF_C000u, program.File.Symbols["__chipsharp_heap_end"]);

        var run = XtensaBuild.Run(program, board, 3000);

        Assert.True(run.Ended, run.ToString());
        Check(run.Text, fill);
    }

    /// <summary>
    /// The program's ROM-direct image booted by the chip's ROM in QEMU, and its app behind ESP-IDF's bootloader (whose own
    /// data is in SRAM1 while it loads the app): the same lines.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData("esp32-devkitc", "rom")]
    [InlineData("esp32-devkitc", "espflash-4.7.0")]
    public async Task A_program_keeps_more_arrays_than_the_heap_it_had_and_collects_garbage_around_them_in_QEMU(string board,
        string route)
    {
        if (route != "rom" && XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        var fill = FillOf(board);
        var program = Build(board, fill);
        var s3 = board == "esp32s3-devkitc";
        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = s3 ? QemuMachine.Esp32s3 : QemuMachine.Esp32,
            Flash = route == "rom" ? program.Rom : AppFlash(program.App, IdfBootloader.Named(route), s3),
            Symbols = program.Elf,
            IcountShift = 6,
            Milliseconds = 30_000,
            Folder = Path.Combine(_scratch, "qemu-" + board + "-" + route),
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Check(run.Text, fill);
        output.WriteLine($"{board}, {route}: {run.Instructions} instructions, {run.Milliseconds:F0} ms");
    }

    [XtensaFact]
    public void Chipsharp_build_reports_each_boards_heap()
    {
        var esp32 = Build("esp32-devkitc", FillOf("esp32-devkitc")).Memory;
        Assert.Equal(256UL << 10, esp32.Heap);
        Assert.Null(esp32.HeapRegion);
        Assert.Contains(" + heap 256 KB of 320 KB (stack 16 KB reserved)", esp32.Text);
    }

    private void Check(string text, Fill fill)
    {
        var lines = text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        output.WriteLine(string.Join(" | ", lines));
        Assert.True(lines.Length == 5, text);
        Assert.Equal("wrong 0", lines[0]);
        Assert.InRange(long.Parse(lines[1]["used ".Length..], CultureInfo.InvariantCulture), fill.Kept, fill.Kept + 4096);
        Assert.Equal("rounds wrong 0", lines[2]);
        // the kept arrays alive, the rounds' garbage freed (the stack is read conservatively: a word left of the last round
        // may keep its arrays alive)
        var round = fill.Round * (8 + fill.Ints * 4L) + 16;
        Assert.InRange(long.Parse(lines[3]["after ".Length..], CultureInfo.InvariantCulture), fill.Kept, fill.Kept + 2 * round + 4096);
        Assert.Equal("kept wrong 0", lines[4]);
    }

    /// <summary>A program built as <c>chipsharp build</c> builds it: its .elf, its app (Name.bin), its ROM-direct image, the memory report.</summary>
    private sealed record FillBuild(string Elf, string App, string Rom, MemoryReport Memory);

    private FillBuild Build(string board, Fill fill)
    {
        var folder = Path.Combine(_scratch, "build-" + board);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Fill.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([fill.Program], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Fill"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = board,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, board),
            KeepIntermediates = true,
        });
        return new FillBuild(Path.ChangeExtension(result.OutputPath, ".elf"), result.OutputPath, result.FlashPath!, result.Memory);
    }

    /// <summary>
    /// The board's flash (erased: the ESP32's 4 MB, the S3's 8 MB) with ESP-IDF's bootloader where the ROM loads it (0x1000,
    /// 0x0), its partition table and the app at 0x10000.
    /// </summary>
    private string AppFlash(string app, IdfBootloader bootloader, bool s3)
    {
        var flash = new byte[(s3 ? 8 : 4) * 1024 * 1024];
        Array.Fill(flash, (byte)0xff);
        foreach (var (offset, file) in new[]
        {
            (s3 ? EspChip.Esp32s3.RomBootOffset : EspChip.Esp32.RomBootOffset, bootloader.File(s3 ? "esp32s3" : "esp32")),
            (0x8000u, XtensaImageTools.PartitionTable), (0x10000u, app),
        })
        {
            File.ReadAllBytes(file).CopyTo(flash, offset);
        }

        var path = Path.Combine(_scratch, (s3 ? "s3-" : "") + "flash.bin");
        File.WriteAllBytes(path, flash);
        return path;
    }
}

using System.Globalization;
using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Simulators;
using ChipSharp.Targets;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// The ESP32-C3's and C6's heaps take the ROM's stack and the memory its start-up alone uses, once it has jumped to the
/// program (bootloader.memory.ld.in's map: 0x3fcdc710-0x3fcdf060 on the C3, 0x4087c610-0x4087f564 on the C6): 266 KB and
/// 331 KB (256 KB and 320 KB before), one region each, what the image loads where it was. A program that keeps more
/// arrays than the old heap holds, built with --verify-heap, runs in chipsim and booted by the ROM in Espressif's QEMU.
/// </summary>
public sealed class EspRiscvHeapTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() => Scratch.Delete(_scratch);

    /// <summary>
    /// The program: <c>ARRAYS</c> arrays of 256 ints (1 KB each) kept and checked, more than the heap had room for; then six
    /// rounds of one more, each garbage once checked; then the kept ones checked again.
    /// </summary>
    private const string Program = """
        using System;

        var kept = Fill(ARRAYS, 0);
        Console.WriteLine("wrong " + Wrong(kept, 0));
        Console.WriteLine("used " + GC.GetTotalMemory(false));
        var bad = 0;
        for (var round = 1; round <= 6; round++)
        {
            bad += Wrong(Fill(1, round), round);
        }

        Console.WriteLine("rounds wrong " + bad);
        Console.WriteLine("after " + GC.GetTotalMemory(true));
        Console.WriteLine("kept wrong " + Wrong(kept, 0));

        static int[][] Fill(int count, int seed)
        {
            var arrays = new int[count][];
            for (var a = 0; a < arrays.Length; a++)
            {
                arrays[a] = new int[256];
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
        """;

    /// <summary>
    /// A board: its chip in chipsim, its QEMU machine, the arrays its program keeps (more than the old heap's blocks: 248 KB
    /// of the C3's 256 KB heap, 310 KB of the C6's 320 KB, whose bitmaps take 1/32), the heap and where the stack's top is.
    /// </summary>
    private sealed record Board(string Name, string Chip, QemuMachine Machine, int Arrays, ulong Heap, uint StackTop)
    {
        /// <summary>The kept arrays (8 bytes of header and length and 1 KB each) and the array of them.</summary>
        public long Kept => Arrays * (8 + 256 * 4L) + ((8 + Arrays * 4 + 7) & ~7);

        public string Source => Program.Replace("ARRAYS", Arrays.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static Board Of(string name) => name == "esp32c3-supermini"
        ? new(name, "esp32c3", QemuMachine.Esp32c3, 248, 266UL << 10, 0x3FCD_EF10)
        : new(name, "esp32c6", QemuMachine.Esp32c6, 310, 331UL << 10, 0x4087_F210);

    [Theory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    public void The_heap_takes_the_ROMs_stack_and_start_up_memory_and_stops_below_the_ROMs_data_its_functions_use(string name)
    {
        var board = Of(name);
        var target = new TargetLoader(Path.Combine(AppContext.BaseDirectory, "targets")).Load(name);
        Assert.Equal(board.Heap, target.HeapSize);
        Assert.Empty(target.HeapRegions);
        var data = target.Memory[target.Setting("link.data")!];
        Assert.Equal(board.StackTop, data.End);
        // the ROM's data that its functions use while a program runs starts at 0x3fcdf060 (C3) and 0x4087f564 (C6)
        Assert.True(data.End <= (name == "esp32c3-supermini" ? 0x3FCD_F060UL : 0x4087_F564UL));
    }

    [PicoTheory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    public void A_program_keeps_more_arrays_than_the_heap_had_room_for_with_the_verifier_on_in_chipsim(string name)
    {
        var board = Of(name);
        var elf = Build(board, board.Name);

        var run = Simulation.Run(new SimulationOptions { Chip = board.Chip, Image = elf, Milliseconds = 3000 });

        Assert.True(run.ExitCode == 0, run.Output);
        Check(Encoding.UTF8.GetString(run.SerialOf("USB")), board);
    }

    [RiscvQemuTheory]
    [InlineData("esp32c3-supermini")]
    [InlineData("esp32c6-supermini")]
    public async Task A_program_keeps_more_arrays_than_the_heap_had_room_for_with_the_verifier_on_booted_by_the_ROM_in_QEMU(
        string name)
    {
        var board = Of(name);
        var elf = Build(board, board.Machine.BuildTarget, board.Machine.TargetsFolder);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = board.Machine, Flash = Path.ChangeExtension(elf, ".rom.bin"), Symbols = elf, Milliseconds = 3000,
            BootMilliseconds = 3000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Check(Encoding.UTF8.GetString(run.UartOf(board.Machine.ConsoleSerial)), board);
        output.WriteLine($"{name}: {run.Instructions} instructions");
    }

    private void Check(string text, Board board)
    {
        var lines = text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        output.WriteLine(string.Join(" | ", lines));
        Assert.True(lines.Length == 5, text);
        Assert.Equal("wrong 0", lines[0]);
        Assert.InRange(long.Parse(lines[1]["used ".Length..], CultureInfo.InvariantCulture), board.Kept, board.Kept + 2048);
        Assert.Equal("rounds wrong 0", lines[2]);
        Assert.InRange(long.Parse(lines[3]["after ".Length..], CultureInfo.InvariantCulture), board.Kept, board.Kept + 4096);
        Assert.Equal("kept wrong 0", lines[4]);
    }

    /// <summary>The program built as <c>chipsharp build --verify-heap</c> builds it for <paramref name="target"/>: its .elf.</summary>
    private string Build(Board board, string target, string? targets = null)
    {
        var folder = Path.Combine(_scratch, target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, "Fill.dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([board.Source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], "Fill"));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = targets ?? Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
            KeepIntermediates = true,
            VerifyHeap = true,
        });
        Assert.Contains($" + heap {board.Heap >> 10} KB of ", result.Memory.Text);
        return Path.ChangeExtension(result.OutputPath, ".elf");
    }
}

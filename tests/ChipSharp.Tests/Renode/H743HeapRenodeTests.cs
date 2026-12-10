using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Tests.Stm32h743;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Renode;

/// <summary>
/// The STM32H743's heap in three regions ("link.heap": the AXI SRAM's 512 KB, then SRAM1-SRAM3's 288 KB and SRAM4's
/// 64 KB, whole): the settings, the linker script's regions and symbols, the flags that give the heap the regions after
/// the first (only such a build has them), the runtime's turning SRAM1-SRAM3 on, the build's report; and a program that
/// keeps 780 KB of arrays (more than the AXI SRAM) and collects garbage around them in Renode's STM32H743.
/// </summary>
public sealed class H743HeapRenodeTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// 195 arrays of 1024 ints (4 KB each, 780 KB) kept and checked; then six rounds of 4 arrays more, each garbage once
    /// checked, so the collector makes room in what the kept ones leave; then the kept ones checked again.
    /// </summary>
    public const string Program = """
        using System;

        var kept = Fill(195, 0);
        Console.WriteLine("wrong " + Wrong(kept, 0));
        Console.WriteLine("used " + GC.GetTotalMemory(false));
        var bad = 0;
        for (var round = 1; round <= 6; round++)
        {
            bad += Wrong(Fill(4, round), round);
        }

        Console.WriteLine("rounds wrong " + bad);
        Console.WriteLine("after " + GC.GetTotalMemory(true));
        Console.WriteLine("kept wrong " + Wrong(kept, 0));

        static int[][] Fill(int count, int seed)
        {
            var arrays = new int[count][];
            for (var a = 0; a < arrays.Length; a++)
            {
                arrays[a] = new int[1024];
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

    /// <summary>195 arrays of 1024 ints, each 8 bytes of header and length and 4 KB of elements, and the array of them.</summary>
    private const long Kept = 195 * (8 + 1024 * 4) + (8 + 195 * 4 + 4);

    [Fact]
    public void The_heap_is_the_AXI_SRAM_then_SRAM1_SRAM3_and_SRAM4_whole_864_KB_in_three_regions()
    {
        var board = Stm32h743Build.Board;
        Assert.Equal(["axisram", "sram123", "sram4"], board.HeapRegions);
        Assert.Equal(864UL << 10, board.HeapSize);
        Assert.Equal(new MemoryRegion(0x3000_0000, 288 << 10), board.Memory["sram123"]);
        Assert.Equal(new MemoryRegion(0x3800_0000, 64 << 10), board.Memory["sram4"]);

        var settings = ChipSettings.Read(board);
        Assert.Equal(512UL << 10, settings.HeapSize);
        Assert.Equal("axisram", settings.Heap!.Name);
        Assert.Equal(["sram123", "sram4"], settings.MoreHeapRegions.Select(region => region.Name));

        var script = LinkerScript.Write(board, settings);
        Assert.Contains("heap (rw) : ORIGIN = 0x24000000, LENGTH = 0x80000", script);
        Assert.Contains("heap1 (rw) : ORIGIN = 0x30000000, LENGTH = 0x48000", script);
        Assert.Contains("heap2 (rw) : ORIGIN = 0x38000000, LENGTH = 0x10000", script);
        Assert.Contains("__chipsharp_heap1_start = ORIGIN(heap1);", script);
        Assert.Contains("__chipsharp_heap2_end = ORIGIN(heap2) + LENGTH(heap2);", script);

        Assert.Equal(["-DCHIPSHARP_HEAP_REGIONS=3",
            "-DCHIPSHARP_HEAP_MORE=__chipsharp_heap1_start,__chipsharp_heap1_end,__chipsharp_heap2_start,__chipsharp_heap2_end"],
            LinkerScript.HeapRegionsFlags(settings));

        // a program without objects: no heap, none of its regions, no flags
        var none = ChipSettings.Read(board.WithoutHeap());
        Assert.Empty(none.MoreHeapRegions);
        Assert.Empty(LinkerScript.HeapRegionsFlags(none));
        Assert.DoesNotContain("heap1", LinkerScript.Write(board.WithoutHeap(), none));
    }

    [Fact]
    public void A_heap_whose_regions_after_the_first_take_all_of_it_or_overlap_another_is_a_build_error()
    {
        var small = Edited("small", "\"heap\": \"864K\"", "\"heap\": \"352K\"");
        Assert.Contains("no more than the 352 KB of the heap's regions after axisram (link.heap)",
            Assert.Throws<ChipSharpException>(() => small.Load("weact-h743")).Message);

        var overlap = Edited("overlap", "\"sram4\": { \"origin\": \"0x38000000\"", "\"sram4\": { \"origin\": \"0x24070000\"");
        Assert.Contains("'link.heap' lists \"sram4\" after \"axisram\": a region the heap takes whole, which holds nothing " +
            "else, but it is or overlaps \"axisram\"", Assert.Throws<ChipSharpException>(() =>
                ChipSettings.Read(overlap.Load("weact-h743"))).Message);
    }

    [Fact]
    public void Only_a_program_with_objects_turns_SRAM1_SRAM3_on_and_its_report_has_each_region()
    {
        var program = Build("Fill", Program);
        var elf = ElfFile.Read(program.Elf);
        Assert.Equal((0x3000_0000u, 0x3004_8000u), (elf.Symbols["__chipsharp_heap1_start"], elf.Symbols["__chipsharp_heap1_end"]));
        Assert.Equal((0x3800_0000u, 0x3801_0000u), (elf.Symbols["__chipsharp_heap2_start"], elf.Symbols["__chipsharp_heap2_end"]));

        // RCC_AHB2ENR (0x580244dc) |= SRAM1EN | SRAM2EN | SRAM3EN (bits 29-31)
        var on = Stm32h743Build.Function(Stm32h743Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf),
            "chipsharp_heap_regions_on");
        Assert.Contains("#0x44dc", on);
        Assert.Contains("#0x5802", on);
        Assert.Contains("orr\tr1, r1, #0xe0000000", on);

        Assert.Equal(512UL << 10, program.Memory.Heap);
        Assert.Equal([new RegionUse("sram123", 288 << 10, 288 << 10), new RegionUse("sram4", 64 << 10, 64 << 10)],
            program.Memory.MoreHeap);
        Assert.EndsWith("heap 512 KB in axisram (512 KB) + 288 KB in sram123 + 64 KB in sram4: 864 KB in all", program.Memory.Text);

        var blink = Build("Blink", "ChipSharp.Hardware.Pin.Output(67);");
        Assert.DoesNotContain("chipsharp_heap_regions_on", ElfFile.Read(blink.Elf).Symbols.Keys);
        Assert.DoesNotContain("__chipsharp_heap1_start", ElfFile.Read(blink.Elf).Symbols.Keys);
    }

    [RenodeFact]
    [RunsLong]
    public async Task A_program_keeps_780_KB_of_arrays_in_the_three_regions_and_collects_garbage_around_them_in_Renode()
    {
        var program = Build("Fill", Program);
        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743, program.Elf, 3000),
            Path.Combine(_scratch, "renode"));
        output.WriteLine(run.ToString());

        var lines = run.Text().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length == 5, run.ToString());
        Assert.Equal("wrong 0", lines[0]);
        Assert.InRange(long.Parse(lines[1]["used ".Length..], CultureInfo.InvariantCulture), Kept, Kept + 4096);
        Assert.Equal("rounds wrong 0", lines[2]);
        Assert.InRange(long.Parse(lines[3]["after ".Length..], CultureInfo.InvariantCulture), Kept, Kept + 2 * 4 * 4112 + 4096);
        Assert.Equal("kept wrong 0", lines[4]);
    }

    /// <summary>
    /// <see cref="Memory.MixedStressTests"/>'s program (classes, interfaces, generics, strings, delegates, events) in a
    /// heap of 18 KB in the three regions made small (8 KB of the AXI SRAM, 4 KB of SRAM1, 6 KB of SRAM4), built with
    /// --verify-heap: the collector runs hundreds of times, across the regions, and the whole heap is checked before and
    /// after each; it prints what .NET prints.
    /// </summary>
    [RenodeFact]
    [RunsLong]
    public async Task The_mixed_stress_program_in_three_small_regions_with_the_verifier_on_prints_what_dotnet_prints_in_Renode()
    {
        var bytes = CSharpCompiler.Compile([Memory.MixedStressTests.Program], [typeof(ChipSharp.Hardware.Pin).Assembly.Location],
            "Mixed");
        var dotnet = await Lowering.HostRun.RunOnDotnetAsync(bytes, "Mixed", Path.Combine(_scratch, "dotnet"));
        _ = Edited("small", "\"heap\": \"864K\"", "\"heap\": \"864K\""); // the targets, copied
        File.WriteAllText(Path.Combine(_scratch, "targets-small", "board", "weact-h743-small-heap.json"), """
            { "name": "weact-h743-small-heap", "inherits": "weact-h743",
              "memory": { "axisram": { "origin": "0x24000000", "size": "8K" }, "sram123": { "origin": "0x30000000", "size": "4K" },
                "sram4": { "origin": "0x38000000", "size": "6K" } },
              "capabilities": { "heap": "18K" } }
            """);
        var folder = Path.Combine(_scratch, "mixed");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "Mixed.dll"), bytes);
        var result = ChipSharpBuilder.Build(Path.Combine(folder, "Mixed.dll"), new BuildOptions
        {
            Target = "weact-h743-small-heap",
            TargetsFolder = Path.Combine(_scratch, "targets-small"),
            OutputFolder = Path.Combine(folder, "out"),
            VerifyHeap = true,
        });
        Assert.EndsWith("heap 8 KB in axisram (8 KB) + 4 KB in sram123 + 6 KB in sram4: 18 KB in all", result.Memory.Text);

        var run = await RenodeRun.RunAsync(new RenodeOptions(RenodeMachine.H743, result.OutputPath, 60_000),
            Path.Combine(_scratch, "renode-mixed"));
        output.WriteLine(run.ToString());

        Assert.True(run.Stop == RenodeStop.Finished, run.ToString());
        Assert.Equal(dotnet.Text.ReplaceLineEndings("\r\n"), run.Text());
    }

    /// <summary>A program built as <c>chipsharp build</c> builds it for weact-h743: its .elf and the memory report.</summary>
    private (string Elf, MemoryReport Memory) Build(string name, string source)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "weact-h743",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, "out"),
        });
        return (result.OutputPath, result.Memory);
    }

    /// <summary>The targets, copied, with the H743 chip file's <paramref name="from"/> made <paramref name="to"/>.</summary>
    private ChipSharp.Targets.TargetLoader Edited(string name, string from, string to)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(_scratch, "targets-" + name);
        foreach (var file in Directory.GetFiles(source, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            var text = File.ReadAllText(file);
            if (Path.GetFileNameWithoutExtension(file) == "stm32h743vi")
            {
                Assert.Contains(from, text);
                text = text.Replace(from, to, StringComparison.Ordinal);
            }

            File.WriteAllText(copy, text);
        }

        return new ChipSharp.Targets.TargetLoader(targets);
    }
}

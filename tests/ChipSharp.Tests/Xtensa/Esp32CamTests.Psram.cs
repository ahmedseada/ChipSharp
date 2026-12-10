using System.Globalization;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Esp;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Targets;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32-CAM's heap in its 4 MB of PSRAM and the chip's SRAM1: the board's settings (a "psram" region at 0x3f800000
/// and "sram1", "link.heap" both, a 4224 KB heap, the cache-bug fix in "clang.flags": no key of its own), the layout they
/// make (the heap the whole window and all of SRAM1, DRAM the variables and the stack), the runtime's files (esp32_psram.c and the header that leaves xtensa_heap.c's
/// chipsharp_heap_memory out, only for a program with objects on a board whose heap is there), the build's refusals,
/// and a program with 1 MB of arrays and 3 MB of garbage booted by the ROM in Espressif's QEMU with 4 MB of PSRAM (-m 4M,
/// which QEMU's esp32 machine answers on SPI1's CS1 and maps at 0x3f800000 once the cache is on); without PSRAM it stops
/// with the bring-up's fatal error. QEMU maps the PSRAM whatever the MMU's entries say, so the entries, the pins and
/// SPI0's commands are checked in its memory trace against the TRM and ESP-IDF's driver.
/// </summary>
public sealed partial class Esp32CamTests
{
    /// <summary>
    /// 1 MB of arrays, more than the ESP32's whole DRAM, checked; then 3 MB more, each round garbage once checked, so the
    /// collector makes room in the 4 MB (the heap's marks take 128 KB of it); then the first megabyte checked again.
    /// </summary>
    private const string PsramProgram = """
        using System;

        var kept = Fill(0);
        Console.WriteLine("wrong " + Wrong(kept, 0));
        Console.WriteLine("used " + GC.GetTotalMemory(false));
        var bad = 0;
        for (var round = 1; round <= 3; round++)
        {
            bad += Wrong(Fill(round), round);
        }

        Console.WriteLine("rounds wrong " + bad);
        Console.WriteLine("after " + GC.GetTotalMemory(true));
        Console.WriteLine("kept wrong " + Wrong(kept, 0));

        // 16 arrays of 16384 ints (1 MB), each element its own value
        static int[][] Fill(int seed)
        {
            var arrays = new int[16][];
            for (var a = 0; a < arrays.Length; a++)
            {
                arrays[a] = new int[16384];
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

    [Fact]
    public void The_heap_is_the_boards_4_MB_of_PSRAM_and_SRAM1_and_DRAM_keeps_the_variables_and_the_stack()
    {
        var board = XtensaBuild.Board(Target);
        var devkitc = XtensaBuild.Board("esp32-devkitc");

        Assert.Equal(new MemoryRegion(0x3F80_0000, 0x40_0000), board.Memory["psram"]);
        Assert.Equal(new MemoryRegion(0x3FFE_0000, 0x2_0000), board.Memory["sram1"]);
        Assert.Equal(["psram", "sram1"], board.HeapRegions);
        Assert.Equal(4224UL << 10, board.HeapSize); // the PSRAM's 4 MB and SRAM1's 128 KB
        Assert.True(Esp32Runtime.HeapInPsram(board));
        Assert.False(Esp32Runtime.HeapInPsram(devkitc));

        // the architecture's flags, then the fix for the PSRAM cache bug of revisions 0 to 2
        static List<string> Flags(TargetDescription target) =>
            [.. target.Settings["clang"]!["flags"]!.AsArray().Select(flag => (string)flag!)];
        Assert.Equal([.. Flags(devkitc), Esp32Runtime.PsramCacheFixFlag], Flags(board));

        // the heap the whole window; DRAM the variables and the stack's 16 KB, with no heap between them
        var script = LinkerScript.Write(board, ChipSettings.Read(board));
        Assert.Contains("heap (rw) : ORIGIN = 0x3f800000, LENGTH = 0x400000", script);
        Assert.Contains("heap1 (rw) : ORIGIN = 0x3ffe0000, LENGTH = 0x20000", script);
        Assert.Contains("dram (rwx) : ORIGIN = 0x3ffb0000, LENGTH = 0x2c000", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x3ffdc000, LENGTH = 0x4000", script);
        Assert.Contains("__chipsharp_heap_start = ORIGIN(heap);", script);
        Assert.Contains("__chipsharp_stack_bottom = __chipsharp_bss_end;", script);
        Assert.Contains("dram (rwx) : ORIGIN = 0x3ffb0000, LENGTH = 0xc000", LinkerScript.Write(devkitc, ChipSettings.Read(devkitc)));
    }

    [Fact]
    public void Only_a_program_with_objects_on_a_board_whose_heap_is_in_PSRAM_has_the_PSRAMs_bring_up()
    {
        static List<string> Files(TargetDescription target) =>
            [.. new Esp32Runtime().Startup(target).Files.Select(file => file.FileName)];

        var cam = XtensaBuild.Board(Target);
        Assert.Contains(Esp32Runtime.PsramFileName, Files(cam));
        Assert.Contains(XtensaRuntime.HeapMemoryHeaderFileName, Files(cam));
        Assert.Contains(XtensaRuntime.HeapChipFileName, Files(cam));
        foreach (var other in new[] { cam.WithoutHeap(), XtensaBuild.Board("esp32-devkitc").WithoutHeap() })
        {
            Assert.DoesNotContain(Esp32Runtime.PsramFileName, Files(other));
            Assert.DoesNotContain(XtensaRuntime.HeapMemoryHeaderFileName, Files(other));
        }

        // the DevKitC's PSRAM, which a WROOM-32 does not have: the same file, the probe's header, not this one
        // (OptionalPsramTests)
        Assert.DoesNotContain(XtensaRuntime.HeapMemoryHeaderFileName, Files(XtensaBuild.Board("esp32-devkitc")));

        // xtensa_heap.c leaves its own out where the header is, and only there (so every other build's object is as it was)
        var heap = XtensaRuntime.Source(XtensaRuntime.HeapChipFileName).Content.ReplaceLineEndings("\n");
        Assert.Contains("#if !__has_include(\"xtensa_heap_memory.h\")\nvoid chipsharp_heap_memory(char **start, char **end)", heap);
        Assert.Contains("void chipsharp_heap_memory(char **start, char **end)",
            Esp32Runtime.Source(Esp32Runtime.PsramFileName).Content);
    }

    [Fact]
    public void A_heap_region_the_ESP32_cannot_map_or_a_PSRAM_heap_without_the_cache_fix_is_a_build_error()
    {
        const string Region = "\"psram\": { \"origin\": \"0x3F800000\", \"size\": \"0x400000\" }";

        var elsewhere = Edited("elsewhere", Region, Region.Replace("0x3F800000", "0x3F900000", StringComparison.Ordinal));
        var error = Assert.Throws<ChipSharpException>(() => new Esp32Runtime().Startup(elsewhere));
        Assert.Contains("'link.heap' is \"psram\", at 0x3f900000", error.Message);
        Assert.Contains("the 4 MB the cache maps at 0x3f800000", error.Message);

        var large = Edited("large", Region, Region.Replace("0x400000", "0x800000", StringComparison.Ordinal));
        Assert.Throws<ChipSharpException>(() => new Esp32Runtime().Startup(large));

        var unfixed = Edited("unfixed", ", \"-mfix-esp32-psram-cache-issue\"", "");
        error = Assert.Throws<ChipSharpException>(() => new Esp32Runtime().Startup(unfixed));
        Assert.Contains("its 'clang.flags' must have \"-mfix-esp32-psram-cache-issue\"", error.Message);
        Assert.Contains("ESP32 revisions 0 to 2", error.Message);
        // and so for a program without objects too: the board is wrong, whatever the program
        Assert.Throws<ChipSharpException>(() => new Esp32Runtime().Startup(unfixed.WithoutHeap()));
    }

    /// <summary>
    /// The program built as chipsharp build builds it: the heap's symbols at the window's ends, the PSRAM's file linked in
    /// (its messages in the image), the build's report of the heap in psram, and the fix's MEMWs: more of them than the same
    /// program has built for the DevKitC.
    /// </summary>
    [XtensaFact]
    public void A_program_with_objects_has_its_heap_in_the_PSRAM_and_the_cache_fixs_MEMWs()
    {
        var cam = Build(PsramProgram, "Psram", Target);
        var devkitc = Build(PsramProgram, "Psram", "esp32-devkitc");

        var elf = ElfFile.Read(cam.Elf);
        Assert.Equal(0x3F80_0000u, elf.Symbols["__chipsharp_heap_start"]);
        Assert.Equal(0x3FC0_0000u, elf.Symbols["__chipsharp_heap_end"]);
        Assert.Contains("chipsharp_heap_memory", elf.Symbols.Keys);
        Assert.Contains("the PSRAM did not answer", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(cam.Rom)));
        Assert.DoesNotContain("the PSRAM did not answer", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(devkitc.Rom)));
        Assert.Equal(4UL << 20, cam.Memory.Heap);
        Assert.Equal(new RegionUse("psram", 0, 4UL << 20), cam.Memory.HeapRegion);
        Assert.EndsWith("heap 4096 KB in psram (4096 KB) + 128 KB in sram1: 4224 KB in all", cam.Memory.Text);
        Assert.Equal((0x3FFE_0000u, 0x4000_0000u), (elf.Symbols["__chipsharp_heap1_start"], elf.Symbols["__chipsharp_heap1_end"]));

        static int Memws(string elf) => XtensaBuild.Tool("llvm-objdump", "-d", "--no-show-raw-insn", "--mcpu=esp32", elf)
            .Split('\n').Count(line => line.Contains("\tmemw", StringComparison.Ordinal));
        var (fixedMemws, plainMemws) = (Memws(cam.Elf), Memws(devkitc.Elf));
        output.WriteLine($"MEMW: {fixedMemws} built for {Target}, {plainMemws} for esp32-devkitc");
        Assert.True(fixedMemws > plainMemws + 100, $"{fixedMemws} MEMWs for {Target}, {plainMemws} for esp32-devkitc");
    }

    /// <summary>
    /// The program's ROM-direct image booted by the ESP32's ROM in QEMU with 4 MB of PSRAM, or its app behind ESP-IDF's
    /// bootloader (which leaves the cache on, mapping the flash: the bring-up waits for it to be idle and turns it off
    /// first): the megabyte and the three after it come back as written, and the collector frees the garbage. In the ROM's
    /// run, QEMU's memory trace has the bring-up's writes: the PSRAM's CS (SPI CS1, signal 6) on GPIO16; its clock first
    /// through the matrix's loop (signal 225), then, the PSRAM not the first 32 Mbit version, SPICLK (0); the PSRAM out of
    /// QPI (0xF5 after two clocks of nothing), its ID (0x9F as the address's first byte), QPI (0x35); SPI0's quad read
    /// (0xEB) and write (0x38) for the cache; the PRO CPU's MMU entries 1152-1279 (0x3ff11200) pages 0-127; DRAM1 unmasked
    /// in CACHE_CTRL1 with 32 KB pages; the cache on.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData("rom")]
    [InlineData("espflash-4.7.0")]
    public async Task The_heap_in_4_MB_of_PSRAM_keeps_1_MB_of_arrays_and_collects_3_MB_of_garbage_in_QEMU(string route)
    {
        if (route != "rom" && XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        var program = Build(PsramProgram, "Psram", Target);
        var folder = Path.Combine(_scratch, "qemu-" + route);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = route == "rom" ? program.Rom : AppFlash(program.App, IdfBootloader.Named(route)),
            Symbols = program.Elf,
            PsramMegabytes = 4,
            IcountShift = 6,   // 64 ns an instruction: the ROM's own waits take long at 4 ns
            Milliseconds = 60_000,
            Folder = folder,
            Trace = route == "rom" ? ["memory_region_ops_write"] : [],
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        var lines = run.Text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        Assert.True(lines.Length == 5, run.ToString());
        Assert.Equal("wrong 0", lines[0]);
        var used = long.Parse(lines[1]["used ".Length..], CultureInfo.InvariantCulture);
        Assert.InRange(used, 1L << 20, (1L << 20) + 4096);
        Assert.Equal("rounds wrong 0", lines[2]);
        // the first megabyte alive, the rounds' garbage freed (the stack is scanned conservatively: a word left of the last
        // round may keep that one alive)
        var after = long.Parse(lines[3]["after ".Length..], CultureInfo.InvariantCulture);
        Assert.InRange(after, 1L << 20, (2L << 20) + 8192);
        Assert.Equal("kept wrong 0", lines[4]);
        output.WriteLine($"{route}: {string.Join(" | ", lines)}; {run.Instructions} instructions, {run.Milliseconds:F0} ms");
        if (route != "rom")
        {
            return;
        }

        var writes = Writes(folder);
        bool Wrote(uint address, uint value) => writes.Contains((address, value));
        uint Last(uint address) => writes.Last(write => write.Address == address).Value;
        Assert.True(Wrote(0x3ff44570, 6));                       // GPIO_FUNC16_OUT_SEL_CFG: SPICS1
        Assert.True(Wrote(0x3ff44574, 225));                     // GPIO_FUNC17_OUT_SEL_CFG: the loop's signal 225 first
        Assert.Equal(0u, Last(0x3ff44574));                      // then SPICLK
        Assert.True(Wrote(0x3ff44130 + 4 * 224, 28 | 0x80));     // signal 224's input from GPIO28 through the matrix
        Assert.True(Wrote(0x3ff42080, 0xf500));                  // SPI1_W0: 0x00, then 0xF5 (exit QPI)
        Assert.True(Wrote(0x3ff42004, 0x9f00_0000));             // SPI1_ADDR: read ID
        Assert.True(Wrote(0x3ff42004, 0x3500_0000));             // SPI1_ADDR: enter QPI
        Assert.Equal(0x7000_00ebu, Last(0x3ff4305c));            // SPI0_SRAM_DRD_CMD: 8 bits, 0xEB
        Assert.Equal(0x7000_0038u, Last(0x3ff43060));            // SPI0_SRAM_DWR_CMD: 8 bits, 0x38
        for (uint page = 0; page < 128; page++)
        {
            Assert.True(Wrote(0x3ff11200 + 4 * page, page), $"MMU entry {1152 + page}");
        }

        Assert.Equal(0u, Last(0x3ff00044) & 0x1e8u);             // PRO_CACHE_CTRL1: MASK_DRAM1, MASK_OPSDRAM, SRAM_PAGE_MODE 0
        Assert.Equal(0u, Last(0x3ff00040) & 0x10800u);           // PRO_CACHE_CTRL: DRAM_HL, DRAM_SPLIT clear: normal mode
        Assert.NotEqual(0u, Last(0x3ff00040) & 0x8u);            // and the cache on
    }

    /// <summary>Without PSRAM (QEMU without -m: nothing answers on CS1) the bring-up stops the program, saying so.</summary>
    [QemuFact]
    [RunsLong]
    public async Task Without_its_PSRAM_the_program_stops_with_a_fatal_error_saying_the_PSRAM_did_not_answer()
    {
        var program = Build(PsramProgram, "Psram", Target);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = program.Rom,
            Symbols = program.Elf,
            IcountShift = 6,
            Milliseconds = 2000,
        });

        Assert.True(run.Stop == QemuStop.Failed, run.ToString());
        Assert.Equal("Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: its ID read 0x000000 (a " +
            "PSRAM's is its maker, 0x5d, then its size). Is there one, CS on GPIO16 and CLK on GPIO17?\r\n", run.Text);
    }

    /// <summary>A program built as <c>chipsharp build</c> builds it: its .elf, its app (Name.bin), its ROM-direct image, the memory report.</summary>
    private sealed record PsramBuild(string Elf, string App, string Rom, MemoryReport Memory);

    private PsramBuild Build(string source, string name, string target)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, target),
            KeepIntermediates = true,
        });
        return new PsramBuild(Path.ChangeExtension(result.OutputPath, ".elf"), result.OutputPath, result.FlashPath!, result.Memory);
    }

    /// <summary>The board's 4 MB of flash (erased) with ESP-IDF's bootloader at 0x1000, its partition table and the app at 0x10000.</summary>
    private string AppFlash(string app, IdfBootloader bootloader)
    {
        var flash = new byte[4 * 1024 * 1024];
        Array.Fill(flash, (byte)0xff);
        foreach (var (offset, file) in new[]
        {
            (EspChip.Esp32.RomBootOffset, bootloader.File("esp32")), (0x8000u, XtensaImageTools.PartitionTable), (0x10000u, app),
        })
        {
            File.ReadAllBytes(file).CopyTo(flash, offset);
        }

        var path = Path.Combine(_scratch, "flash.bin");
        File.WriteAllBytes(path, flash);
        return path;
    }

    /// <summary>The board's targets, copied, with its file's <paramref name="from"/> made <paramref name="to"/>.</summary>
    private TargetDescription Edited(string name, string from, string to)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(_scratch, "targets-" + name);
        foreach (var file in Directory.GetFiles(source, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            var text = File.ReadAllText(file);
            if (Path.GetFileNameWithoutExtension(file) == Target)
            {
                Assert.Contains(from, text);
                text = text.Replace(from, to, StringComparison.Ordinal);
            }

            File.WriteAllText(copy, text);
        }

        return new TargetLoader(targets).Load(Target);
    }
}

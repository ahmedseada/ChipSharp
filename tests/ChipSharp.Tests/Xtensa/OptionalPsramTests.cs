using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.EspImages;
using ChipSharp.Tests.Qemu;
using ChipSharp.Tests.Support;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The PSRAM a board's module may not have, as a region of the heap the board lists after the first in "link.heap" (no
/// key of its own): the ESP32-S3-DevKitC-1 (N8, N8R2, N8R8, N16R8, N32R8, N32R16V: "dram", "romstack", "sram2", then the
/// data cache's window's first 16 MB, the MMU's entries 0-255; a flash build's code and constants from entry 256) and
/// the ESP32-DevKitC (a WROOM-32 or a WROVER: "dram", then the 4 MB window). A program
/// with objects brings the PSRAM up when its heap starts (chipsharp_heap_optional, esp32s3_psram.c and esp32_psram.c, with
/// chipsharp_heap_optional.h, which chipsharp_heap.c looks for): found, it joins the heap first, as much of it as it has;
/// not found, the program runs on the SRAM, without an error; the ESP32 takes it on revision 3 alone (the cache bug of
/// revisions 0 to 2 needs code built with the fix, which would change every image of the board). In Espressif's QEMU with
/// and without PSRAM (-m, octal on the S3), and on the ESP32 with revision 3's eFuses and without (QEMU's own are
/// revision 0), and a program whose code runs from the flash with the PSRAM found and not (Storage stops the cache for
/// either); the ESP32-CAM and the S3 N16R8, whose heap starts in the PSRAM, keep it required.
/// </summary>
public sealed class OptionalPsramTests(ITestOutputHelper output) : IDisposable
{
    private const string S3 = "esp32s3-devkitc";

    private const string Esp32 = "esp32-devkitc";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// Small objects (a list of 100 strings), then <paramref name="arrays"/> arrays of 64 KB (16: 1 MB, more than either
    /// chip's SRAM; 192: 12 MB, more than an 8 MB PSRAM), which fit only with the PSRAM in the heap; without, the program
    /// stops there with .NET's OutOfMemoryException message, having run.
    /// </summary>
    private static string BigHeap(int arrays) => BigHeapProgram.Replace("new int[16][]", $"new int[{arrays}][]", StringComparison.Ordinal);

    /// <summary><see cref="BigHeap"/> with 1 MB.</summary>
    private const string BigHeapProgram = """
        using System;
        using System.Collections.Generic;

        Console.WriteLine("start");
        var small = new List<string>();
        for (var i = 0; i < 100; i++)
        {
            small.Add("item " + i);
        }

        Console.WriteLine("small " + small.Count + " " + small[99]);
        var arrays = new int[16][];
        for (var a = 0; a < arrays.Length; a++)
        {
            arrays[a] = new int[16384];
            for (var i = 0; i < arrays[a].Length; i++)
            {
                arrays[a][i] = a * 100000 + i;
            }
        }

        var wrong = 0;
        for (var a = 0; a < arrays.Length; a++)
        {
            for (var i = 0; i < arrays[a].Length; i++)
            {
                wrong += arrays[a][i] == a * 100000 + i ? 0 : 1;
            }
        }

        Console.WriteLine("big wrong " + wrong);
        """;

    private const string Started = "start\r\nsmall 100 item 99\r\n";

    private const string OutOfMemory = "Unhandled exception. System.OutOfMemoryException: Exception of type 'System.OutOfMemoryException' was thrown.\r\n";

    [Fact]
    public void The_DevKitCs_list_their_PSRAM_after_the_SRAM_and_the_boards_with_a_PSRAM_of_their_own_keep_it_first()
    {
        var s3 = XtensaBuild.Board(S3);
        Assert.Equal(["dram", "romstack", "sram2", "psram"], s3.HeapRegions);
        Assert.Equal(new MemoryRegion(0x3C00_0000, 0x100_0000), s3.Memory["psram"]);
        Assert.Equal((309UL << 10) + (16UL << 20), s3.HeapSize);
        Assert.Equal(3, Esp32s3Runtime.OptionalPsram(s3));
        Assert.False(Esp32s3Runtime.HeapInPsram(s3));

        var esp32 = XtensaBuild.Board(Esp32);
        Assert.Equal(["dram", "psram"], esp32.HeapRegions);
        Assert.Equal(new MemoryRegion(0x3F80_0000, 0x40_0000), esp32.Memory["psram"]);
        Assert.Equal((256UL << 10) + (4UL << 20), esp32.HeapSize);
        Assert.Equal(1, Esp32Runtime.OptionalPsram(esp32));
        Assert.False(Esp32Runtime.HeapInPsram(esp32));

        // the boards whose heap starts in the PSRAM: required there, as before
        foreach (var (board, required) in new[] { ("esp32s3-n16r8", true), ("esp32-cam", false) })
        {
            var target = XtensaBuild.Board(board);
            Assert.Null(required ? Esp32s3Runtime.OptionalPsram(target) : Esp32Runtime.OptionalPsram(target));
            Assert.True(required ? Esp32s3Runtime.HeapInPsram(target) : Esp32Runtime.HeapInPsram(target));
        }
    }

    [Fact]
    public void Only_a_program_with_objects_has_the_PSRAMs_bring_up_and_the_header_that_makes_its_region_optional()
    {
        static IReadOnlyList<GeneratedFile> Files(IArchRuntime runtime, TargetDescription target) => runtime.Startup(target).Files;

        var s3 = Files(new Esp32s3Runtime(), XtensaBuild.Board(S3));
        Assert.Contains(s3, file => file.FileName == Esp32s3Runtime.PsramFileName);
        Assert.DoesNotContain(s3, file => file.FileName == XtensaRuntime.HeapMemoryHeaderFileName);
        Assert.Contains("#define CHIPSHARP_HEAP_OPTIONAL 3\n",
            Assert.Single(s3, file => file.FileName == XtensaRuntime.HeapOptionalHeaderFileName).Content);

        var esp32 = Files(new Esp32Runtime(), XtensaBuild.Board(Esp32));
        Assert.Contains(esp32, file => file.FileName == Esp32Runtime.PsramFileName);
        var header = Assert.Single(esp32, file => file.FileName == XtensaRuntime.HeapOptionalHeaderFileName).Content;
        Assert.Contains("#define CHIPSHARP_HEAP_OPTIONAL 1\n", header);
        // the DevKitC builds without the cache bug's fix: the PSRAM on revision 3 alone
        Assert.Contains("#define CHIPSHARP_PSRAM_ANY_REVISION 0\n", header);

        // a program without objects: neither
        foreach (var files in new[] { Files(new Esp32s3Runtime(), XtensaBuild.Board(S3).WithoutHeap()),
            Files(new Esp32Runtime(), XtensaBuild.Board(Esp32).WithoutHeap()) })
        {
            Assert.DoesNotContain(files, file => file.FileName is Esp32s3Runtime.PsramFileName or Esp32Runtime.PsramFileName
                or XtensaRuntime.HeapOptionalHeaderFileName);
        }

        // the boards whose PSRAM is required: the header that gives chipsharp_heap_memory, not this one
        foreach (var files in new[] { Files(new Esp32s3Runtime(), XtensaBuild.Board("esp32s3-n16r8")),
            Files(new Esp32Runtime(), XtensaBuild.Board("esp32-cam")) })
        {
            Assert.Contains(files, file => file.FileName == XtensaRuntime.HeapMemoryHeaderFileName);
            Assert.DoesNotContain(files, file => file.FileName == XtensaRuntime.HeapOptionalHeaderFileName);
        }
    }

    [Fact]
    public void A_region_after_the_first_in_the_PSRAMs_window_but_not_at_its_start_or_too_big_is_a_build_error()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("s3-off", """{ "inherits": "esp32s3-devkitc", "memory": { "psram": { "origin": "0x3C010000", "size": "0x800000" } }, "capabilities": { "heap": "8501K" } }"""),
            ("s3-pages", """{ "inherits": "esp32s3-devkitc", "memory": { "psram": { "origin": "0x3C000000", "size": "0x808000" } }, "capabilities": { "heap": "8533K" } }"""),
            ("esp32-off", """{ "inherits": "esp32-devkitc", "memory": { "psram": { "origin": "0x3F810000", "size": "0x100000" } }, "capabilities": { "heap": "1280K" } }"""),
            ("esp32-big", """{ "inherits": "esp32-devkitc", "memory": { "psram": { "origin": "0x3F800000", "size": "0x800000" } }, "capabilities": { "heap": "8448K" } }""")));

        var error = Assert.Throws<ChipSharpException>(() => Esp32s3Runtime.OptionalPsram(targets.Load("s3-off")));
        Assert.Contains("'link.heap' lists \"psram\", at 0x3c010000", error.Message);
        error = Assert.Throws<ChipSharpException>(() => Esp32s3Runtime.OptionalPsram(targets.Load("s3-pages")));
        Assert.Contains("whole 64 KB pages of the MMU", error.Message);
        error = Assert.Throws<ChipSharpException>(() => Esp32Runtime.OptionalPsram(targets.Load("esp32-off")));
        Assert.Contains("'link.heap' lists \"psram\", at 0x3f810000", error.Message);
        error = Assert.Throws<ChipSharpException>(() => Esp32Runtime.OptionalPsram(targets.Load("esp32-big")));
        Assert.Contains("4 MB at most", error.Message);
    }

    [XtensaFact]
    public void The_build_reports_the_PSRAM_as_up_to_its_window_when_it_answers()
    {
        var s3 = Build(BigHeapProgram, "Report", S3);
        var esp32 = Build(BigHeapProgram, "Report", Esp32);
        output.WriteLine($"{S3}: {s3.Memory.Text}\n{Esp32}: {esp32.Memory.Text}");

        Assert.EndsWith("heap 256 KB in dram + 21 KB in romstack + 32 KB in sram2: 309 KB in all, and up to 16384 KB in psram " +
            "when it answers", s3.Memory.Text);
        Assert.Equal(309UL << 10, s3.Memory.HeapInAll);
        Assert.EndsWith("heap 256 KB in dram: 256 KB in all, and up to 4096 KB in psram when it answers", esp32.Memory.Text);
        Assert.Contains("chipsharp_heap_optional", ChipSharp.Image.Uf2.ElfFile.Read(s3.Elf).Symbols.Keys);
        Assert.Contains("chipsharp_heap_optional", ChipSharp.Image.Uf2.ElfFile.Read(esp32.Elf).Symbols.Keys);
    }

    /// <summary>
    /// The S3 DevKitC's program in QEMU: with 8 MB of octal PSRAM (the region 16 MB: its MR2 says 8, the bring-up again for
    /// 8) or 4 MB the 1 MB of arrays fits; with none, or with a quad PSRAM (an N8R2's, which does not answer the octal
    /// commands), the program runs on the SRAM's 309 KB, until the 1 MB does not fit.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData(8, true, true)]
    [InlineData(4, true, true)]
    [InlineData(0, false, false)]
    [InlineData(2, false, false)]
    public async Task The_S3_DevKitCs_heap_takes_the_PSRAM_when_it_answers_and_runs_on_the_SRAM_when_not(int megabytes,
        bool octal, bool joins)
    {
        var program = Build(BigHeapProgram, "BigHeap", S3);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32s3,
            Flash = program.Rom,
            Symbols = program.Elf,
            PsramMegabytes = megabytes == 0 ? null : megabytes,
            PsramOctal = octal,
            Milliseconds = 20_000,
        });

        output.WriteLine(run.ToString());
        Expect(run, joins);
    }

    /// <summary>
    /// The tests' QEMU runs of an S3 DevKitC program with objects, which QEMU would load itself (-kernel: every segment in
    /// RAM) but which calls the ROM's functions (the probe), which QEMU loads no ROM for then: the ROM boots it, from its
    /// ROM-direct image (made from the ELF for one the tests linked themselves). The PSRAM found, and not.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData(8, true)]
    [InlineData(0, false)]
    public async Task The_tests_QEMU_runs_boot_an_S3_DevKitC_program_with_objects_through_the_ROM(int megabytes, bool joins)
    {
        var program = XtensaBuild.Build(BigHeapProgram, "BigHeapElf", _scratch, XtensaBuild.WithConsole(S3));
        Assert.True(EspQemu.CallsRom(QemuMachine.Esp32s3, program.File));

        var options = EspQemu.OptionsFor(QemuMachine.Esp32s3, program.Elf);
        Assert.Null(options.Kernel);
        var run = await EspQemu.RunAsync(options with
        {
            PsramMegabytes = megabytes == 0 ? null : megabytes,
            PsramOctal = megabytes != 0,
            Milliseconds = 20_000,
        });

        output.WriteLine(run.ToString());
        Expect(run, joins);

        // a program without objects: loaded by QEMU itself, as before
        var plain = XtensaBuild.Build("System.Console.WriteLine(\"plain\");", "PlainElf", _scratch, XtensaBuild.WithConsole(S3));
        Assert.False(EspQemu.CallsRom(QemuMachine.Esp32s3, plain.File));
        Assert.NotNull(EspQemu.OptionsFor(QemuMachine.Esp32s3, plain.Elf).Kernel);
    }

    /// <summary>
    /// The ESP32-DevKitC's program in QEMU: with 4 MB of PSRAM, or 2 MB (its ID says 16 Mbit: the bring-up again for 2 MB),
    /// on revision 3 (its eFuses) the 1 MB of arrays fits; on revision 0 (QEMU's own eFuses) the PSRAM is left out, and
    /// without one the bring-up finds nothing (and puts the flash's pins and SPI back): the program runs on DRAM.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData(4, true, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(0, true, false)]
    public async Task The_ESP32_DevKitCs_heap_takes_the_PSRAM_on_revision_3_when_it_answers_and_runs_on_DRAM_when_not(
        int megabytes, bool revision3, bool joins)
    {
        var program = Build(BigHeapProgram, "BigHeap", Esp32);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = QemuMachine.Esp32,
            Flash = program.Rom,
            Symbols = program.Elf,
            PsramMegabytes = megabytes == 0 ? null : megabytes,
            Efuse = revision3 ? QemuOptions.Esp32Revision3Efuse : null,
            Milliseconds = 20_000,
        });

        output.WriteLine(run.ToString());
        Expect(run, joins);
    }

    /// <summary>
    /// Storage with the optional PSRAM: in the heap (the cache stopped around each of the ROM's flash calls, the S3's data
    /// cache suspended, the ESP32's PRO CPU cache off), or not found (the ESP32's flash on its own pins again after the
    /// bring-up found nothing): the area's last sector erased, 600 bytes written from an array and read back into another.
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData(S3, 8)]
    [InlineData(S3, 0)]
    [InlineData(Esp32, 4)]
    [InlineData(Esp32, 0)]
    public async Task Storage_works_with_the_PSRAM_in_the_heap_and_without_it(string board, int megabytes)
    {
        var program = Build(StoragePsramProgram.Source, "StoragePsram", board);

        var run = await EspQemu.RunAsync(new QemuOptions
        {
            Machine = board == S3 ? QemuMachine.Esp32s3 : QemuMachine.Esp32,
            Flash = program.Rom,
            Symbols = program.Elf,
            PsramMegabytes = megabytes == 0 ? null : megabytes,
            PsramOctal = board == S3 && megabytes != 0,
            Efuse = board == Esp32 ? QemuOptions.Esp32Revision3Efuse : null,
            Milliseconds = 20_000,
        });

        Assert.True(run.Stop == QemuStop.Finished, run.ToString());
        Assert.Equal(StoragePsramProgram.Expected, run.Text.ReplaceLineEndings("\n").TrimEnd('\n'));
    }

    /// <summary>
    /// A program whose code runs from the flash (a DevKitC with "link.flash.use" "always": its code and constants mapped at
    /// start-up, on the S3 from the MMU's entry 256, after the PSRAM's 0-255), with the PSRAM found and not: Storage (the
    /// cache stopped around each of the ROM's calls, for the code in the flash, the PSRAM or both), then the heap's arrays.
    /// The S3's with 16 MB of octal PSRAM (an N32R16V's) and 12 MB of arrays, which fit only with all 16 MB in the heap; 8
    /// MB and none with 1 MB; the ESP32's with 4 MB on revision 3 and none. Booted by the ROM and behind both ESP-IDF
    /// bootloaders (which map the flash segments themselves).
    /// </summary>
    [QemuTheory]
    [RunsLong]
    [InlineData(S3, 16, 192, true)]
    [InlineData(S3, 8, 16, true)]
    [InlineData(S3, 0, 16, false)]
    [InlineData(Esp32, 4, 16, true)]
    [InlineData(Esp32, 0, 16, false)]
    public async Task With_its_code_in_the_flash_a_DevKitC_program_takes_the_PSRAM_when_it_answers_and_Storage_works(
        string board, int megabytes, int arrays, bool joins)
    {
        if (XtensaImageTools.MissingBootloaders is { } missing)
        {
            Assert.Fail(missing);
        }

        var flashBoard = board + "-flash";
        var program = Build(StorageThen + BigHeap(arrays)[BigHeapStart..], "FlashHeap", flashBoard,
            (flashBoard, $$"""{ "inherits": "{{board}}", "link": { "flash": { "use": "always" } } }"""));
        Assert.Equal(2, program.Memory.Flash.Count);
        if (board == S3)
        {
            // the code and the constants from the MMU's entry 256 on, past the PSRAM's 16 MB
            var symbols = ChipSharp.Image.Uf2.ElfFile.Read(program.Elf).Symbols;
            Assert.Equal(0x4300_0020UL, symbols["__chipsharp_flash_code_start"]);
            Assert.InRange(symbols["__chipsharp_flash_constants_start"], 0x3D01_0000UL, 0x3DFF_FFFFUL);
        }

        var (chip, machine, flashMegabytes) = board == S3 ? ("esp32s3", QemuMachine.Esp32s3, 8) : ("esp32", QemuMachine.Esp32, 4);
        foreach (var route in EspFlashCodeTests.Routes(chip))
        {
            var run = await EspQemu.RunAsync(new QemuOptions
            {
                Machine = machine,
                Flash = route == "rom" ? program.Rom
                    : EspFlashCodeTests.AppFlash(_scratch, program.App, IdfBootloader.Named(route), chip, flashMegabytes),
                Symbols = program.Elf,
                PsramMegabytes = megabytes == 0 ? null : megabytes,
                PsramOctal = board == S3 && megabytes != 0,
                Efuse = board == Esp32 ? QemuOptions.Esp32Revision3Efuse : null,
                Milliseconds = 60_000,
            });

            output.WriteLine($"{route}: {run}");
            Expect(run, joins, StoragePsramProgram.Expected.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n");
        }
    }

    /// <summary>
    /// The start of a program with Storage before <see cref="BigHeap"/>'s part from <see cref="BigHeapStart"/> on: the area's
    /// last sector erased, 600 bytes written from an array and read back into another (<see cref="StoragePsramProgram"/>).
    /// </summary>
    private const string StorageThen = """
        using System;
        using System.Collections.Generic;
        using ChipSharp.Hardware;

        Console.WriteLine("start");
        var from = new byte[600];
        var to = new byte[600];
        for (var i = 0; i < from.Length; i++)
        {
            from[i] = (byte)(i * 7 + 3);
        }

        var last = Storage.Size - Storage.EraseSize;
        Console.WriteLine($"erase {Storage.Erase(last, Storage.EraseSize)}");
        Console.WriteLine($"write {Storage.Write(last + 1, from)}");
        Console.WriteLine($"read {Storage.Read(last + 1, to)}");
        var same = 0;
        for (var i = 0; i < to.Length; i++)
        {
            same += to[i] == from[i] ? 1 : 0;
        }

        Console.WriteLine($"same {same} of {to.Length}");

        """;

    /// <summary>Where <see cref="BigHeapProgram"/>'s statements start, after its own "start".</summary>
    private static int BigHeapStart => BigHeapProgram.IndexOf("var small", StringComparison.Ordinal);

    /// <summary>
    /// The PSRAM joined: the arrays checked; not: the program ran, then ran out of memory, and no PSRAM error. Between its
    /// "start" and its small objects' line the program printed <paramref name="between"/>.
    /// </summary>
    private static void Expect(QemuRun run, bool joins, string between = "")
    {
        var started = Started.Insert("start\r\n".Length, between);
        if (joins)
        {
            Assert.True(run.Stop == QemuStop.Finished, run.ToString());
            Assert.Equal(started + "big wrong 0\r\n", run.Text);
        }
        else
        {
            Assert.True(run.Stop == QemuStop.Failed, run.ToString());
            Assert.Equal(started + OutOfMemory, run.Text);
        }
    }

    private sealed record OptionalBuild(string Elf, string Rom, string App, MemoryReport Memory);

    /// <summary>
    /// <paramref name="source"/> built for <paramref name="target"/>, from the shipped targets and, when given,
    /// <paramref name="boards"/> (names and texts) beside them.
    /// </summary>
    private OptionalBuild Build(string source, string name, string target, params (string Name, string Json)[] boards)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [typeof(ChipSharp.Hardware.Pin).Assembly.Location], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = boards.Length == 0
                ? Path.Combine(AppContext.BaseDirectory, "targets")
                : TargetFiles.WithShipped(Path.Combine(folder, "targets"), boards),
            OutputFolder = Path.Combine(folder, target),
            KeepIntermediates = true,
        });
        return new OptionalBuild(Path.ChangeExtension(result.OutputPath, ".elf"), result.FlashPath!, result.OutputPath, result.Memory);
    }
}

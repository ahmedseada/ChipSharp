using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32;
using ChipSharp.Runtime.Esp32s3;
using ChipSharp.Runtime.Xtensa;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Xtensa;

/// <summary>
/// The ESP32 and the ESP32-S3 (milestone Xtensa, wave 0) up to a linked .elf: the target files (xtensa, esp32, esp32s3 and
/// their boards) and what they inherit, Espressif's LLVM the clang toolchain finds for them, the flags and the linker
/// script, and the .elf of a program: the vectors 1 KB aligned at the start of IRAM, the code in IRAM and the constants
/// and variables in DRAM, every segment the ROM loads clear of its own memory, the S3's data after its code in the one
/// SRAM, the entry point chipsharp_reset; the windowed ABI's code and the start-up as llvm-objdump reads them.
/// </summary>
public sealed class XtensaLinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A program that only computes: the start-up, a loop, a division of longs, a float and a double, and the runtime's
    /// MathF.Sin and Math.Sqrt (C that LLVM cannot fold away: the FPU's instructions, and double in software).
    /// </summary>
    private const string Computes = """
        using System;

        static class Program
        {
            static long total;
            static int[] table = { 3, 1, 4, 1, 5, 9, 2, 6 };
            static readonly string Name = "computes";
            static float scale = 1.25f;

            static int Main()
            {
                for (int i = 0; i < table.Length; i++)
                {
                    total += (long)table[i] * 1000000007L / (i + 1);
                }

                float third = scale * table[2];
                double half = total / 2.0;
                return (int)(total % 97) + (half > 1 ? 1 : 0) + (third > 1 ? Name.Length : 0) + (int)(MathF.Sin(third) * 10)
                    + (int)(Math.Sqrt(half) / 3);
            }
        }
        """;

    /// <summary>The boards, the regions the ROM loads them into and where its own memory starts.</summary>
    public static TheoryData<string, uint, uint, uint, uint, uint> Layouts => new()
    {
        // board, IRAM's start and end, DRAM's start, the end of what the ROM loads a program into while it uses the rest,
        // and the top of the stack: on the ESP32 the top of SRAM1, which the ROM's data and stack leave free once it has
        // jumped to the program
        { "esp32-devkitc", 0x40080000, 0x400a0000, 0x3ffb0000, 0x3ffe0000, 0x40000000 },
        { "esp32s3-devkitc", 0x40378000, 0x403d9700, 0x3fc88000, 0x3fce9700, 0x3fce9700 },
    };

    [Fact]
    public void The_boards_get_their_values_from_the_chips_and_the_architecture()
    {
        var esp32 = Targets.Load("esp32-devkitc");
        var s3 = Targets.Load("esp32s3-devkitc");

        Assert.Equal(["esp32-devkitc", "esp32", "xtensa"], esp32.InheritanceChain);
        Assert.Equal(["esp32s3-devkitc", "esp32s3", "xtensa"], s3.InheritanceChain);
        foreach (var board in (TargetDescription[])[esp32, s3])
        {
            // from xtensa
            Assert.Equal(("llvm", "clang", "xtensa-esp-unknown-elf", 4), (board.Backend, board.Toolchain, board.Triple, board.PointerSize));
            Assert.Equal(Endianness.Little, board.Endian);
            Assert.True(board.HasCapability("hwMultiply"));
            Assert.True(board.HasCapability("hwDivide"));
            Assert.True(board.HasCapability("stackCheck"));
            Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
            Assert.Equal("1024", board.Setting("link.vectorAlign"));
            Assert.Equal("32", board.Setting("vectors"));
            Assert.Equal("CHIPSHARP_ESP_CLANG", board.Setting("clang.llvm.variable"));
            // from the chip
            Assert.Equal(board.Runtime, board.Cpu);
            Assert.True(board.HasCapability("fpu"));
            Assert.True(board.HasCapability("unalignedAccess"));
            Assert.Equal(("iram", "dram", "dram", "dram", "16K"), (board.Setting("link.code"), board.Setting("link.data"),
                board.Setting("link.constants"), board.Setting("link.dataLoad"), board.Setting("link.stack")));
            Assert.Equal("0x000637ff", board.Setting("xtensa.level1Interrupts"));
            // both chips' runtimes have the heap, the console, the clock and the events (wave 1)
            Assert.True(board.HasHeap);
            Assert.True(board.HasConsole);
            Assert.Equal(("esp", "esp-rom"), (board.Image, board.Flasher));   // ChipSharp's own (wave 6); esptool: --flasher esptool
            Assert.Equal(".esp_app_desc", HeadSection(board));
            // from the board
            Assert.Equal("40000000", board.Setting("clockHz"));
            Assert.True(board.IsComplete);
        }

        Assert.Equal(("esp32", "esp32s3"), (esp32.Runtime, s3.Runtime));
        // 256 KB of DRAM, and the 4 MB of PSRAM a WROVER module has (optional: OptionalPsramTests)
        Assert.Equal(4352UL * 1024, esp32.HeapSize);
        Assert.True(esp32.HasCapability("consoleInput") && esp32.HasCapability("clock") && esp32.HasCapability("pullDown"));
        Assert.Equal(("3", "chipsharp_clear_timer_event", "7", "chipsharp_clear_pin_event"), (esp32.Setting("interrupts.timer.irq"),
            esp32.Setting("interrupts.timer.clear"), esp32.Setting("interrupts.pin.irq"), esp32.Setting("interrupts.pin.clear")));
        // the S3's: the heap, the console on USB and UART0, its input, the clock, pulls both ways, the timer and pin
        // events on the core's level-1 interrupts 2 and 3
        // 256 KB of SRAM1, 21 KB of the ROM's stacks, 32 KB of SRAM2, and the first 16 MB of the window, for the PSRAM an R8 or R16 module has
        // (optional: OptionalPsramTests)
        Assert.Equal(16693UL * 1024, s3.HeapSize);
        Assert.All((string[])["consoleInput", "clock", "pullDown"], capability => Assert.True(s3.HasCapability(capability), capability));
        Assert.Equal(("2", "chipsharp_clear_timer_event", "3", "chipsharp_clear_pin_event"), (s3.Setting("interrupts.timer.irq"),
            s3.Setting("interrupts.timer.clear"), s3.Setting("interrupts.pin.irq"), s3.Setting("interrupts.pin.clear")));
        Assert.Equal(("0", "0x1000", "esp32", "4MB"), (esp32.Setting("esp.chipId"), esp32.Setting("esptool.offset"),
            esp32.Setting("esptool.chip"), esp32.Setting("esp.flashSize")));
        Assert.Equal(("9", "0x0", "esp32s3", "8MB"), (s3.Setting("esp.chipId"), s3.Setting("esptool.offset"),
            s3.Setting("esptool.chip"), s3.Setting("esp.flashSize")));
        Assert.Equal(new MemoryRegion(0x40080000, 0x20000), esp32.Memory["iram"]);
        Assert.Equal(new MemoryRegion(0x3ffb0000, 0x50000), esp32.Memory["dram"]);
        Assert.Null(esp32.Setting("link.dataAfterCode"));
        // the S3's SRAM1, through both buses: the same bytes 0x6f0000 apart
        Assert.Equal(new MemoryRegion(0x40378000, 0x61700), s3.Memory["iram"]);
        Assert.Equal(new MemoryRegion(0x3fc88000, 0x61700), s3.Memory["dram"]);
        Assert.Equal(0x6f0000UL, s3.Memory["iram"].Origin - s3.Memory["dram"].Origin);
        Assert.Equal("true", s3.Setting("link.dataAfterCode"));
        Assert.Equal("38", s3.Pins["RGB_LED"]);
    }

    /// <summary>The first "link.head" section's name.</summary>
    private static string? HeadSection(TargetDescription board) =>
        board.Settings["link"]?["head"]?[0]?["section"]?.GetValue<string>();

    [Fact]
    public void The_toolchain_takes_Espressifs_clang_for_Xtensa_from_the_variable_then_the_targets_folder()
    {
        var board = Targets.Load("esp32-devkitc");
        var llvm = TargetLlvm.Read(board)!;
        Assert.Equal(("Espressif's LLVM (esp-clang)", "CHIPSHARP_ESP_CLANG", @"D:\Tools\esp-clang\esp-clang\bin"),
            (llvm.Name, llvm.Variable, llvm.Folder));
        Assert.Null(TargetLlvm.Read(Targets.Load("esp32c5-devkitc")));

        var exe = OperatingSystem.IsWindows() ? ".exe" : "";
        var folder = Path.Combine(_scratch, "esp-clang", "bin");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "clang" + exe), "");

        // the variable, a folder or clang itself; not CHIPSHARP_CLANG, which is the installed LLVM's
        string Found(Dictionary<string, string> variables) =>
            new ClangToolchain(null, name => variables.GetValueOrDefault(name)).FindClang(board);
        var stock = Path.Combine(_scratch, "llvm", "clang" + exe);
        Assert.Equal(Path.Combine(folder, "clang" + exe),
            Found(new() { ["CHIPSHARP_ESP_CLANG"] = folder, ["CHIPSHARP_CLANG"] = stock }));
        Assert.Equal(Path.Combine(folder, "clang" + exe), Found(new() { ["CHIPSHARP_ESP_CLANG"] = Path.Combine(folder, "clang" + exe) }));
        var missing = Assert.Throws<ChipSharpException>(() => Found(new() { ["CHIPSHARP_ESP_CLANG"] = Path.Combine(_scratch, "nowhere") }));
        Assert.Contains("Espressif's LLVM (esp-clang)'s clang was not found at", missing.Message);
        Assert.Contains("(set by the environment variable CHIPSHARP_ESP_CLANG)", missing.Message);

        // without the variable, the target's folder; a target whose folder has none says where to get it
        var settings = board.Settings.DeepClone().AsObject();
        settings["clang"]!["llvm"]!["folder"] = Path.Combine(_scratch, "empty");
        var elsewhere = new TargetDescription
        {
            Name = board.Name, InheritanceChain = board.InheritanceChain, Backend = board.Backend, PointerSize = 4,
            Endian = Endianness.Little, Settings = settings,
        };
        var none = Assert.Throws<ChipSharpException>(() =>
            new ClangToolchain(null, _ => null).FindClang(elsewhere));
        Assert.StartsWith("Espressif's LLVM (esp-clang) was not found (looked in '", none.Message);
        Assert.Contains("github.com/espressif/llvm-project/releases", none.Message);
        Assert.Contains("set CHIPSHARP_ESP_CLANG to its clang", none.Message);
    }

    [Fact]
    public void The_linker_script_puts_the_code_in_IRAM_and_the_constants_and_variables_in_DRAM_where_they_load()
    {
        // a program without objects: no heap between the variables and the stack
        var esp32 = Targets.Load("esp32-devkitc").WithoutHeap();
        var settings = ChipSettings.Read(esp32);
        Assert.Equal(["-mcpu=esp32"], settings.ProcessorFlags(ClangDriver.Clang));
        Assert.True(settings.IsXtensa);
        Assert.False(settings.IsRiscV);
        Assert.Equal(("dram", "dram", false), (settings.ConstantsRegion.Name, settings.DataLoadRegion.Name, settings.DataAfterCode));

        var script = LinkerScript.Write(esp32, settings);
        Assert.Contains("iram (rx) : ORIGIN = 0x40080000, LENGTH = 0x20000", script);
        Assert.Contains("dram (rwx) : ORIGIN = 0x3ffb0000, LENGTH = 0x4c000", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x3fffc000, LENGTH = 0x4000", script);
        Assert.Contains(".vectors : ALIGN(0x400)", script);
        Assert.Contains("*(.literal .literal.* .text .text.*)", script);
        // the application description opens DRAM, then the constants
        Assert.Contains("  .esp_app_desc :\n  {\n    KEEP(*(.esp_app_desc))\n  } > dram\n", script);
        Assert.True(script.IndexOf(".esp_app_desc :", StringComparison.Ordinal) > script.IndexOf(".text :", StringComparison.Ordinal));
        Assert.Contains("  .rodata : ALIGN(4)\n  {\n    __chipsharp_constants_start = .;\n    *(.rodata .rodata.*)", script);
        Assert.Contains("  } > dram\n  __chipsharp_data_load = LOADADDR(.data);", script);
        Assert.DoesNotContain("AT >", script);
        Assert.DoesNotContain(".ARM.exidx", script);
        Assert.DoesNotContain(".chipsharp_live", script);
        Assert.DoesNotContain("__chipsharp_code_end", script);

        var s3 = Targets.Load("esp32s3-devkitc");
        var s3Settings = ChipSettings.Read(s3);
        Assert.Equal(["-mcpu=esp32s3"], s3Settings.ProcessorFlags(ClangDriver.Clang));
        Assert.True(s3Settings.DataAfterCode);
        var s3Script = LinkerScript.Write(s3, s3Settings);
        Assert.Contains("iram (rx) : ORIGIN = 0x40378000, LENGTH = 0x61700", s3Script);
        // the code and the variables in SRAM1's first 117.75 KB, then the heap's 256 KB, then the stack's 16 KB up to the ROM's
        Assert.Contains("dram (rwx) : ORIGIN = 0x3fc88000, LENGTH = 0x1d700", s3Script);
        Assert.Contains("heap (rw) : ORIGIN = 0x3fca5700, LENGTH = 0x40000", s3Script);
        Assert.Contains("stack (rw) : ORIGIN = 0x3fce5700, LENGTH = 0x4000", s3Script);
        // a program without objects has the heap's bytes for its code and variables
        var s3Bare = s3.WithoutHeap();
        Assert.Contains("dram (rwx) : ORIGIN = 0x3fc88000, LENGTH = 0x5d700", LinkerScript.Write(s3Bare, ChipSettings.Read(s3Bare)));
        Assert.Contains("    __chipsharp_code_end = .;\n  } > iram", s3Script);
        Assert.Contains("  .esp_app_desc ALIGN(ORIGIN(dram) + (__chipsharp_code_end - ORIGIN(iram)), 16) :", s3Script);
        Assert.Contains("  .rodata : ALIGN(4)", s3Script);

        // the settings say what they mean, or the build stops
        var wrong = s3.Settings.DeepClone().AsObject();
        wrong["link"]!["dataLoad"] = "rtc";
        var elsewhere = new TargetDescription
        {
            Name = "wrong", InheritanceChain = ["wrong"], Backend = "llvm", PointerSize = 4, Endian = Endianness.Little,
            Triple = s3.Triple, Settings = wrong,
            Memory = new Dictionary<string, MemoryRegion>(s3.Memory) { ["rtc"] = new(0x50000000, 0x2000) },
        };
        var error = Assert.Throws<ChipSharpException>(() => ChipSettings.Read(elsewhere));
        Assert.Contains("'link.dataLoad' is \"rtc\"", error.Message);
    }

    [XtensaTheory]
    [MemberData(nameof(Layouts))]
    public void A_program_links_with_the_vectors_first_in_IRAM_the_rest_in_DRAM_and_its_entry_point_the_reset_handler(
        string board, uint iramStart, uint iramEnd, uint dramStart, uint loadEnd, uint stackTop)
    {
        var program = XtensaBuild.Build(Computes, "Computes", _scratch, Targets.Load(board));
        var elf = program.File;

        Assert.Equal(94, elf.Machine); // EM_XTENSA
        Assert.Equal(elf.Symbols["chipsharp_reset"], elf.Entry);
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal(iramStart, vectors.Address);
        Assert.InRange(vectors.Size, 0x3c3u, 0x400u); // the double exception's vector at 0x3c0 last, and the failure stop
        Assert.Equal(vectors.Address, elf.Symbols["chipsharp_vectors"]);
        Assert.Equal(vectors.Address + 0x80, elf.Symbols["_WindowOverflow8"]);
        Assert.Equal(vectors.Address + 0x140, elf.Symbols["_WindowUnderflow12"]);

        // the code in IRAM; the constants and variables in DRAM, each loaded where it runs, below the ROM's memory
        var text = Assert.Single(elf.Sections, s => s.Name == ".text");
        Assert.InRange(text.Address, iramStart, iramEnd);
        Assert.InRange(elf.Symbols["chipsharp_reset"], text.Address, text.Address + text.Size);
        foreach (var name in (string[])[".rodata", ".data"])
        {
            var section = Assert.Single(elf.Sections, s => s.Name == name);
            Assert.InRange(section.Address, dramStart, loadEnd);
        }

        Assert.Equal(elf.Symbols["__chipsharp_data_start"], elf.Symbols["__chipsharp_data_load"]);
        Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
        {
            Assert.Equal(segment.VirtualAddress, segment.PhysicalAddress);
            var end = segment.PhysicalAddress + (uint)segment.Data.Length;
            Assert.True(segment.PhysicalAddress >= iramStart && end <= iramEnd || segment.PhysicalAddress >= dramStart && end <= loadEnd,
                $"a segment at 0x{segment.PhysicalAddress:x} to 0x{end:x}");
        });
        Assert.Equal(stackTop, elf.Symbols["__chipsharp_stack_top"]);

        // nothing loads the ELF's own headers (ld.lld puts them in the page below the lowest section unless the pages are
        // small: link.flags' max-page-size)
        Assert.DoesNotContain(elf.Segments, segment => segment.Data.AsSpan().StartsWith("ELF"u8));

        // ESP-IDF's application description opens the lowest-addressed segment: the first 256 bytes in DRAM
        var description = Assert.Single(elf.Sections, s => s.Name == ".esp_app_desc");
        Assert.Equal(256u, description.Size);
        Assert.Equal(elf.Symbols["chipsharp_esp_app_desc"], description.Address);
        var lowest = elf.Segments.Where(s => s.Data.Length > 0).MinBy(s => s.PhysicalAddress)!;
        Assert.Equal(description.Address, lowest.PhysicalAddress);
        Assert.True(Image.Esp.EspAppDescription.IsPresent(lowest.Data));
        Assert.Equal(elf.Symbols["__chipsharp_constants_start"], description.Address + 256);

        // the S3's one SRAM: the data-bus address of the description is past the code's bytes, and so is every segment
        // loaded through the data bus
        if (board != "esp32s3-devkitc")
        {
            Assert.Equal(dramStart, description.Address);
        }
        else
        {
            var codeEnd = elf.Symbols["__chipsharp_code_end"];
            Assert.Equal(text.Address + text.Size, codeEnd);
            Assert.InRange(description.Address, codeEnd - 0x6f0000, codeEnd - 0x6f0000 + 15);
            Assert.All(elf.Segments.Where(s => s.Data.Length > 0 && s.PhysicalAddress < iramStart), segment =>
                Assert.True(segment.PhysicalAddress >= codeEnd - 0x6f0000, $"a segment at 0x{segment.PhysicalAddress:x}"));
        }
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc", "esp32")]
    [InlineData("esp32s3-devkitc", "esp32s3")]
    public void The_code_is_the_windowed_ABIs_and_the_start_up_sets_VECBASE_the_windows_the_stack_the_FPU_and_PS(
        string board, string cpu)
    {
        var program = XtensaBuild.Build(Computes, "Computes", _scratch, Targets.Load(board));
        var code = XtensaBuild.Tool("llvm-objdump", "-d", "--no-show-raw-insn", $"--mcpu={cpu}", program.Elf);

        // llvm-objdump writes a call's target as its address
        string Call(string size, string function) => $"{size}	0x{program.File.Symbols[function]:x}";
        var reset = XtensaBuild.Function(code, "chipsharp_reset");
        Assert.Contains("wsr\ta0, vecbase", reset);
        Assert.Contains("wsr\ta0, intenable", reset);
        Assert.Contains("wsr\ta0, windowbase", reset);
        Assert.Contains("wsr\ta0, windowstart", reset);
        Assert.Contains("wsr\ta0, cpenable", reset);
        Assert.Contains("wsr\ta0, lcount", reset);
        Assert.Contains(Call("call4", "chipsharp_chip_boot"), reset);
        Assert.Contains(Call("call4", "chipsharp_start"), reset);

        // the windowed ABI: functions start with ENTRY and end with RETW; the window handlers return with RFWO, RFWU
        Assert.StartsWith("entry\ta1,", XtensaBuild.Function(code, "chipsharp_start").Split('\n')[1].Split(':')[1].Trim());
        Assert.Contains("call8", code);
        Assert.Contains("retw", code);
        Assert.Contains("rfwo", code);
        Assert.Contains("rfwu", code);
        Assert.Contains("s32e", code);
        Assert.Contains("rfe", XtensaBuild.Function(code, "chipsharp_user_exception"));
        Assert.Contains("rotw", XtensaBuild.Function(code, "chipsharp_user_exception")); // the windows spilled
        Assert.Contains("break\t1, 15", code);  // the failure stop
        Assert.Contains("waiti", code);         // the end

        // float in the FPU (the math functions' C), double in software
        Assert.Contains("mul.s", code);
        Assert.Contains("trunc.s", code);
        Assert.Contains("<__divdf3>:", code);

        // the chip's first steps: the watchdogs' write key, and core 1 kept in reset
        var boot = XtensaBuild.Function(code, "chipsharp_chip_boot");
        Assert.Contains("l32r", boot);
        var literals = XtensaBuild.Tool("llvm-objdump", "-s", "-j", ".text", program.Elf);
        Assert.Contains("a13ad850", literals); // 0x50d83aa1, little endian
        if (cpu == "esp32s3")
        {
            Assert.Contains("2a311d8f", literals); // the super watchdog's key, 0x8f1d312a
        }
    }

    [Fact]
    public void The_interrupt_dispatch_has_a_weak_handler_for_each_interrupt_and_runs_the_level_1_ones()
    {
        var dispatch = new Esp32Runtime().InterruptEntry(Targets.Load("esp32-devkitc")).Files
            .Single(f => f.FileName == XtensaRuntime.DispatchFileName).Content;

        Assert.Contains("CHIPSHARP_HANDLER(chipsharp_isr_irq31);\n", dispatch);
        Assert.DoesNotContain("chipsharp_isr_irq32", dispatch);
        Assert.Contains("static void (*const chipsharp_isr_handlers[32])(void) =", dispatch);
        Assert.Contains("pending &= enabled & 0x000637ffu;", dispatch);
        Assert.Equal(Frontend.TargetInterrupt.HandlerSymbol(6), XtensaRuntime.Handler(6));
        Assert.Equal(dispatch, new Esp32s3Runtime().InterruptEntry(Targets.Load("esp32s3-devkitc")).Files.Single().Content
            .Replace("esp32s3-devkitc", "esp32-devkitc", StringComparison.Ordinal));

        var error = Assert.Throws<ChipSharpException>(() => XtensaRuntime.Level1Mask(Targets.Load("xtensa")));
        Assert.StartsWith("Target 'xtensa': 'xtensa.level1Interrupts' is missing", error.Message);
        var cpu = Assert.Throws<ChipSharpException>(() => new XtensaRuntime().Startup(Targets.Load("xtensa")));
        Assert.StartsWith("Target 'xtensa': 'cpu' is missing", cpu.Message);
    }

    [Fact]
    public void Before_GC_Collect_the_code_clears_the_registers_a_frame_keeps_across_a_call8()
    {
        var clear = Backend.Llvm.LlvmCollectCalls.ForgetRegisters(Targets.Load("esp32-devkitc"))!;

        Assert.Equal("call void asm sideeffect \"movi a2, 0\\0Amovi a3, 0\\0Amovi a4, 0\\0Amovi a5, 0\\0Amovi a6, 0\\0Amovi a7, 0\", " +
            "\"~{a2},~{a3},~{a4},~{a5},~{a6},~{a7}\"()", clear);
        Assert.Equal(clear, Backend.Llvm.LlvmCollectCalls.ForgetRegisters(Targets.Load("esp32s3-devkitc")));
    }

    [XtensaFact]
    public void chipsharp_build_makes_the_elf_and_the_esp_images_for_the_board()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Computes, "Computes"));

        foreach (var board in XtensaBuild.Boards)
        {
            var result = ChipSharpBuilder.Build(dll, new BuildOptions
            {
                Target = board,
                TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
                OutputFolder = Path.Combine(_scratch, board),
                KeepIntermediates = true,
            });

            Assert.Equal(Path.Combine(_scratch, board, "Computes.bin"), result.OutputPath);
            var elf = ElfFile.Read(Path.Combine(_scratch, board, "Computes.elf"));
            Assert.Equal(94, elf.Machine);
            var app = Image.Esp.EspImage.Read(File.ReadAllBytes(result.OutputPath));
            var direct = Image.Esp.EspImage.Read(File.ReadAllBytes(result.FlashPath));
            Assert.Equal(Path.Combine(_scratch, board, "Computes.rom.bin"), result.FlashPath);
            Assert.Equal((elf.Entry, elf.Entry), (app.Entry, direct.Entry));
            Assert.Equal(board == "esp32-devkitc" ? 0 : 9, direct.ChipId);
            // the ROM-direct image: the program's segments alone, the description first, the code in IRAM
            Assert.Equal(2, direct.Segments.Count);
            Assert.Equal(elf.Symbols["chipsharp_esp_app_desc"], direct.Segments[0].Address);
            Assert.Equal(elf.Symbols["chipsharp_vectors"], direct.Segments[1].Address);
        }
    }

    [XtensaTheory]
    [InlineData("esp32-devkitc")]
    [InlineData("esp32s3-devkitc")]
    public void A_program_with_objects_links_with_the_heap_and_the_scan_spills_the_register_windows(string board)
    {
        const string source = """
            using System;
            using System.Collections.Generic;

            static class Program
            {
                static void Main()
                {
                    var list = new List<double>();
                    for (int i = 0; i < 10; i++)
                    {
                        list.Add(i * 1.5);
                    }

                    Console.WriteLine(list.Count);
                    Console.WriteLine(list[9]);
                    GC.Collect();
                }
            }
            """;

        var program = XtensaBuild.Build(source, "Objects", _scratch, XtensaBuild.WithConsole(board, "96K"));

        var elf = program.File;
        Assert.Equal(elf.Symbols["__chipsharp_stack_bottom"], elf.Symbols["__chipsharp_heap_end"]);
        Assert.Equal(96u * 1024, elf.Symbols["__chipsharp_heap_end"] - elf.Symbols["__chipsharp_heap_start"]);
        Assert.Contains("chipsharp_heap_check_thread", elf.Symbols.Keys);
        var cpu = board == "esp32-devkitc" ? "esp32" : "esp32s3";
        var code = XtensaBuild.Tool("llvm-objdump", "-d", "--no-show-raw-insn", $"--mcpu={cpu}", program.Elf);
        var spill = XtensaBuild.Function(code, "chipsharp_spill_registers");
        Assert.Equal(5, spill.Split('\n').Count(line => line.Contains("and\ta12, a12, a12", StringComparison.Ordinal)));
        Assert.Contains("rotw\t4", spill);
        Assert.Contains("wsr\ta3, epc1", spill);
        // the scan calls the spill first (through a literal, as clang calls every function), then scans from sp - 16
        var scan = XtensaBuild.Function(code, "chipsharp_scan_stack");
        Assert.Contains("callx8", scan);
        Assert.Contains(", -16", scan);
    }
}

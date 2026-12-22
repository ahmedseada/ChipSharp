using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32c6;
using ChipSharp.Runtime.Riscv32;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp32c6;

/// <summary>
/// The ESP32-C6 up to a linked .elf: the target files (riscv32, esp32c6, esp32c6-supermini) and what they inherit, the
/// chip's description against them, the flags and the linker script the clang toolchain makes of them, and the .elf of a
/// program: every segment the ROM loads in SRAM below its own buffers, stack and data (0x4087c610), the vector table of
/// mtvec's vectored mode 256-byte aligned after the application description with the trap entry behind it, the stack at
/// the end of the program's SRAM, the entry point chipsharp_reset, RV32IMAC code as llvm-objdump reads it, the start-up's
/// mtvec | 1 and PLIC_MX's registers.
/// </summary>
public sealed class Esp32c6LinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>A program that only computes and blinks nothing: the start-up, a loop, a division of longs, a double.</summary>
    private const string Computes = """
        static class Program
        {
            static long total;
            static int[] table = { 3, 1, 4, 1, 5, 9, 2, 6 };

            static int Main()
            {
                for (int i = 0; i < table.Length; i++)
                {
                    total += (long)table[i] * 1000000007L / (i + 1);
                }

                double half = total / 2.0;
                return (int)(total % 97) + (half > 1 ? 1 : 0);
            }
        }
        """;

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("esp32c6-supermini");

        Assert.Equal(["esp32c6-supermini", "esp32c6", "riscv32"], board.InheritanceChain);
        // from riscv32
        Assert.Equal(("llvm", "clang", "riscv32-unknown-elf", 4), (board.Backend, board.Toolchain, board.Triple, board.PointerSize));
        Assert.Equal("ilp32", board.Setting("mabi"));
        Assert.True(board.HasCapability("hwDivide"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // from esp32c6
        Assert.Equal("esp32c6", board.Runtime);
        Assert.Equal("rv32imac_zicsr_zifencei", board.Setting("march"));
        Assert.Equal(new MemoryRegion(0x40800000, 0x7f210), board.Memory["sram"]);
        Assert.Equal(("sram", "sram", "16K"), (board.Setting("link.code"), board.Setting("link.data"), board.Setting("link.stack")));
        Assert.Equal("256", board.Setting("link.vectorAlign")); // vectored mode: the table 256-byte aligned
        Assert.Equal("32", board.Setting("vectors"));
        Assert.Equal(("17", "18", "19"), (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"),
            board.Setting("interrupts.uart.irq")));
        Assert.Equal("331K", board.Capabilities["heap"]);
        Assert.True(board.HasConsole);
        // flashed by ChipSharp's own ROM loader client (esp-rom), esptool its fallback (--flasher esptool)
        Assert.Equal(("esp", "esp-rom"), (board.Image, board.Flasher));
        Assert.Equal(("13", "0x0", "esp32c6"), (board.Setting("esp.chipId"), board.Setting("esptool.offset"), board.Setting("esptool.chip")));
        Assert.Null(board.Setting("vm.stack")); // no interpreter engine on this chip
        // from the board
        Assert.Equal(("15", "8", "9"), (board.Pins["LED"], board.Pins["RGB_LED"], board.Pins["BOOT"]));
        Assert.Equal("4MB", board.Setting("esp.flashSize"));
        Assert.Equal("40000000", board.Setting("clockHz"));
        Assert.True(board.IsComplete);
    }

    /// <summary>
    /// The target file and the chip's description agree: the program's SRAM is the chip's up to where the ROM's buffers
    /// start; the dispatch has the CPU's 32 lines and the events are lines the runtime may use (16-21, clear of the
    /// CLINT's 3, 4 and 7 and the disabled 6); the pins are GPIO 0-30 and the board's LEDs are pins of them; PLIC_MX is
    /// where ESP-IDF's plic_reg.h has it; the description takes its registers from Espressif's SVD.
    /// </summary>
    [Fact]
    public void The_target_file_has_the_descriptions_SRAM_lines_and_pins()
    {
        var target = ChipFiles.Targets.Load("esp32c6-supermini");
        var chip = ChipFiles.Read("esp32c6-supermini");
        ulong Constant(string name) => chip.Constants.Single(c => c.Name == name).Value;

        Assert.Equal(Path.Combine(ChipFiles.Folder, "esp32c6.json"), ChipCatalog.FindFile(target, ChipFiles.Folder));
        var sram = chip.Memory.Single(m => m.Name == "sram");
        Assert.Equal((0x40800000ul, 512ul * 1024), (sram.Origin, sram.Size));
        Assert.Equal(sram.Origin, target.Memory["sram"].Origin);
        // SRAM goes 11 KB past where the ROM's stack starts while it boots: its stack and start-up memory, free once it has
        // jumped to the program, for the heap and the stack (EspRiscvHeapTests); what is loaded stays below
        Assert.Equal(Constant("ROM_RESERVED_START") + 11 * 1024, target.Memory["sram"].End);
        Assert.Equal(Constant("CPU_INTERRUPT_LINES").ToString(System.Globalization.CultureInfo.InvariantCulture), target.Setting("vectors"));
        Assert.Equal(77ul, Constant("INTERRUPT_SOURCES"));
        Assert.Equal(13ul, Constant("IMAGE_CHIP_ID"));
        Assert.Equal(0ul, Constant("BOOTLOADER_FLASH_OFFSET"));
        foreach (var (_, node) in target.Settings["interrupts"]!.AsObject())
        {
            Assert.InRange(node!["irq"]!.GetValue<int>(), 16, 21);
        }

        Assert.Equal(Enumerable.Range(0, 31), chip.Pins.Select(p => p.Number));
        Assert.Equal(16, chip.Pins.Single(p => p.Functions.Contains("U0TXD")).Number);
        Assert.Equal(17, chip.Pins.Single(p => p.Functions.Contains("U0RXD")).Number);
        Assert.Equal((12, 13), (chip.Pins.Single(p => p.Functions.Contains("USB_DM")).Number, chip.Pins.Single(p => p.Functions.Contains("USB_DP")).Number));
        ulong Address(string register) => chip.Register(register)!.Address;
        int Irq(string name) => chip.Interrupts.Single(i => i.Name == name).Number;
        Assert.Equal(0x20001000ul, chip.Peripheral("PLIC_MX")!.Base);
        Assert.Equal(32, chip.Peripheral("PLIC_MX")!.Registers.Count(r => r.Name.StartsWith("INT_PRI", StringComparison.Ordinal)));
        Assert.Equal((0x20001010ul, 0x2000108cul, 0x20001090ul),
            (Address("PLIC_MX_INT_PRI0"), Address("PLIC_MX_INT_PRI31"), Address("PLIC_MX_INT_THRESH")));
        Assert.StartsWith("RV32IMAC", Svd.Read(ChipFiles.Esp32c6Svd).Cpu, StringComparison.Ordinal);
        // the interrupt matrix of the SVD has each source's map register at 4 * the source's number; the GPIO block has the
        // C3's layout (not the C5's: ENABLE_W1TS 0x38, IN 0x64, PIN0 0xd4, FUNC0_IN_SEL_CFG 0x2d4); LEDC_CONF at 0x1f0
        Assert.Equal(0x60010000ul + 4 * 48, Address("INTERRUPT_CORE0_USB_INTR_MAP"));
        Assert.Equal(0x60010000ul + 4 * 57, Address("INTERRUPT_CORE0_SYSTIMER_TARGET0_INTR_MAP"));
        Assert.Equal(0x60010000ul + 4 * 43, Address("INTERRUPT_CORE0_UART0_INTR_MAP"));
        Assert.Equal((0x60091024ul, 0x6009103cul, 0x60091074ul, 0x60091154ul),
            (Address("GPIO_ENABLE_W1TS"), Address("GPIO_IN"), Address("GPIO_PIN0"), Address("GPIO_FUNC0_IN_SEL_CFG")));
        Assert.Equal(0x600071f0ul, Address("LEDC_CONF"));
        Assert.Equal((57, 48, 43, 30, 22), (Irq("SYSTIMER_TARGET0"), Irq("USB_DEVICE"), Irq("UART0"), Irq("GPIO"), Irq("FROM_CPU_INTR0")));
    }

    [Fact]
    public void Clang_gets_the_chips_march_and_the_linker_script_puts_everything_in_SRAM_below_the_ROMs_data()
    {
        var board = Targets.Load("esp32c6-supermini").WithoutHeap();
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-march=rv32imac_zicsr_zifencei", "-mabi=ilp32"], settings.ProcessorFlags(ClangDriver.Clang));
        var script = LinkerScript.Write(board, settings);

        // code and variables in one region, the stack its last 16 KB: everything ends at 0x4087f210, where the ROM's data its
        // functions use is (what is loaded stays below 0x4087c610, the ROM's stack while it boots: the image's check)
        Assert.Contains("sram (rwx) : ORIGIN = 0x40800000, LENGTH = 0x7b210", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x4087b210, LENGTH = 0x4000", script);
        Assert.Contains(".vectors : ALIGN(0x100)", script);
        Assert.Contains("__chipsharp_stack_top = ORIGIN(stack) + LENGTH(stack);", script);
    }

    [PicoFact]
    public void A_program_links_into_SRAM_with_the_vector_table_256_byte_aligned_and_the_trap_entry_behind_it()
    {
        var program = Esp32c6Build.Build(Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(243, elf.Machine); // EM_RISCV
        Assert.Equal(elf.Symbols["chipsharp_reset"], elf.Entry);

        // ESP-IDF's application description first, at SRAM's start; then the vector table, 256-byte aligned (its 32 jumps,
        // 128 bytes), then the trap entry, which the reset handler's direct-mode mtvec names: in vectored mode the core
        // takes mtvec & ~0xff, the table's first entry, a jump to it
        var description = Assert.Single(elf.Sections, s => s.Name == ".esp_app_desc");
        Assert.Equal((Esp32c6Build.SramStart, 256u), (description.Address, description.Size));
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal(description.Address + 256, vectors.Address);
        Assert.Equal(0u, vectors.Address % 256);
        Assert.Equal(elf.Symbols["chipsharp_vector_table"], vectors.Address);
        Assert.Equal(vectors.Address + 128, elf.Symbols["chipsharp_trap"]);
        Assert.Equal(vectors.Address, elf.Symbols["chipsharp_trap"] & ~0xffu);

        var loaded = elf.Segments.Where(s => s.Data.Length > 0).ToList();
        Assert.NotEmpty(loaded);
        Assert.All(loaded, segment =>
        {
            Assert.Equal(segment.VirtualAddress, segment.PhysicalAddress);
            Assert.InRange(segment.PhysicalAddress + (uint)segment.Data.Length, Esp32c6Build.SramStart, Esp32c6Build.LoadEnd);
        });
        Assert.Equal(Esp32c6Build.StackTop, elf.Symbols["__chipsharp_stack_top"]);
        Assert.Contains("chipsharp_chip_boot", elf.Symbols.Keys);
        Assert.Contains("chipsharp_trap_dispatch", elf.Symbols.Keys);
        Assert.Contains(LlvmCodeGenerator.EntrySymbol, elf.Symbols.Keys);
    }

    [PicoFact]
    public void The_code_is_RV32IMAC_the_table_jumps_to_the_trap_entry_and_the_start_up_sets_mtvec_in_vectored_mode()
    {
        var program = Esp32c6Build.Build(Computes, "Computes", _scratch);

        var attributes = Esp32c6Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        var arch = attributes.Split('\n').Single(line => line.Contains("Value: rv32", StringComparison.Ordinal));
        Assert.Matches(@"Value: rv32i2p1_m2p0_a2p1_c2p0_zicsr2p0_zifencei2p0(_zmmul1p0)?(_zaamo1p0_zalrsc1p0)?(_zca1p0)?\s*$", arch);

        var code = Esp32c6Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        string Function(string name)
        {
            var body = code[code.IndexOf($"<{name}>:", StringComparison.Ordinal)..];
            return body[..body.IndexOf("\n\n", StringComparison.Ordinal)];
        }

        // the table: 32 four-byte jumps, each to the trap entry
        var table = Function("chipsharp_vector_table");
        Assert.Equal(32, table.Split('\n').Count(line => line.Contains("\tj\t", StringComparison.Ordinal) && line.Contains("<chipsharp_trap>", StringComparison.Ordinal)));

        // the C6's first steps: the watchdogs' write key, and mtvec = the table | 1
        var boot = Function("chipsharp_chip_boot");
        Assert.Contains("0x50d84", boot);
        Assert.Contains("csrw\tmtvec,", boot);
        Assert.Matches(@"ori\t\w+, \w+, 0x1\s", boot);
        Assert.Contains("mret", code);
        Assert.DoesNotContain("fadd", code);
    }

    [Fact]
    public void The_dispatch_has_a_handler_for_each_of_the_32_lines_and_the_interrupt_entry_starts_with_the_table()
    {
        var files = new Esp32c6Runtime().InterruptEntry(Targets.Load("esp32c6-supermini")).Files;

        Assert.Equal([Riscv32Runtime.VectorTableFileName, Riscv32Runtime.TrapFileName, Riscv32Runtime.VectorsFileName],
            files.Select(f => f.FileName));
        var dispatch = files.Single(f => f.FileName == Riscv32Runtime.VectorsFileName).Content;
        Assert.Contains("CHIPSHARP_HANDLER(chipsharp_isr_irq31);\n", dispatch);
        Assert.DoesNotContain("chipsharp_isr_irq32", dispatch);
        Assert.Contains("if (id < 32u)", dispatch);
        var table = files[0].Content;
        Assert.Contains(".balign 256", table);
        Assert.Contains(".option norvc", table);
        Assert.Contains(".rept 32", table);
    }

    [Fact]
    public void The_build_takes_the_crystals_40_MHz_and_refuses_the_PLL()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("pll", """{ "inherits": "esp32c6-supermini", "clockHz": 160000000 }"""),
            ("odd", """{ "inherits": "esp32c6-supermini", "clockHz": 48000000 }""")));

        Esp32c6Runtime.CheckClock(Targets.Load("esp32c6-supermini"));
        Assert.Contains("pmu_init", Assert.Throws<ChipSharpException>(() => Esp32c6Runtime.CheckClock(targets.Load("pll"))).Message);
        Assert.Contains("40000000", Assert.Throws<ChipSharpException>(() => Esp32c6Runtime.CheckClock(targets.Load("odd"))).Message);
    }

    [PicoFact]
    public void Chipsharp_build_makes_the_elf_with_the_registered_runtimes_and_the_esp_images()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32c6-supermini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
            KeepIntermediates = true,
        });

        Assert.Equal(Path.Combine(_scratch, "out", "Computes.bin"), result.OutputPath);
        var elf = ElfFile.Read(Path.Combine(_scratch, "out", "Computes.elf"));
        Assert.Equal(elf.Entry, ChipSharp.Image.Esp.EspImage.Read(File.ReadAllBytes(result.OutputPath)).Entry);
        var rom = ChipSharp.Image.Esp.EspImage.Read(File.ReadAllBytes(Path.Combine(_scratch, "out", "Computes.rom.bin")));
        Assert.Equal(13, rom.ChipId);
        Assert.Equal(elf.Entry, rom.Entry);
    }
}

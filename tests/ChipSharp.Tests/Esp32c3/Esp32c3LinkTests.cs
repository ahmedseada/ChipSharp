using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.Esp32c3;
using ChipSharp.Runtime.Riscv32;
using ChipSharp.Targets;
using ChipSharp.Tests.Build;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Esp32c3;

/// <summary>
/// The ESP32-C3 up to a linked .elf: the target files (riscv32, esp32c3, esp32c3-supermini) and what they inherit, the
/// chip's description against them, the flags and the linker script the clang toolchain makes of them, and the .elf of a
/// program: the code in SRAM1 through the instruction bus and the rest through the data bus, after the code's bytes, all
/// below the ROM's stack and data (0x3fcdc710), the vector table of mtvec's vectored mode 256-byte aligned at the code's
/// start with the trap entry behind it, the application description first on the data bus, the stack at the end of the
/// program's SRAM, the entry point chipsharp_reset, RV32IMC code as llvm-objdump reads it (no A: no lr, sc or amo*; no
/// mie), the start-up's mtvec | 1 and INTC's registers.
/// </summary>
public sealed partial class Esp32c3LinkTests : IDisposable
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

    /// <summary>
    /// A program that takes everything that could need an atomic step: an event's add and remove (Interlocked's
    /// CompareExchange on a reference), objects and the collector, the events, the console both ways and UART0.
    /// </summary>
    private const string Everything = """
        using System;
        using ChipSharp.Hardware;

        static class Program
        {
            static event Action? Changed;
            static volatile int count;

            static void Main()
            {
                Changed += Count;
                Pin.Input(9, Pull.Up);
                Pin.WatchFalling(9);
                Timing.EveryMilliseconds(10);
                Uart.Open(0, 21, 20, 115200);
                Uart.Watch(0);
                Console.WriteLine("ready " + DateTime.Now.Second);
                var line = Console.ReadLine();
                Changed?.Invoke();
                Changed -= Count;
                Console.WriteLine(line + count);
            }

            static void Count() => count++;

            [Interrupt(Event.Pin)]
            static void Pressed() => count++;

            [Interrupt(Event.Timer)]
            static void Tick() => count++;

            [Interrupt(Event.Uart)]
            static void Received() => count += Uart.ReadByte(0);
        }
        """;

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("esp32c3-supermini");

        Assert.Equal(["esp32c3-supermini", "esp32c3", "riscv32"], board.InheritanceChain);
        // from riscv32
        Assert.Equal(("llvm", "clang", "riscv32-unknown-elf", 4), (board.Backend, board.Toolchain, board.Triple, board.PointerSize));
        Assert.Equal("ilp32", board.Setting("mabi"));
        Assert.True(board.HasCapability("hwDivide"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // from esp32c3: RV32IMC, no A
        Assert.Equal("esp32c3", board.Runtime);
        Assert.Equal("rv32imc_zicsr_zifencei", board.Setting("march"));
        Assert.Equal("none", board.Capabilities["atomics"]);
        Assert.Equal(new MemoryRegion(0x40380000, 0x5c710), board.Memory["iram"]);
        Assert.Equal(new MemoryRegion(0x3fc80000, 0x5ef10), board.Memory["dram"]);
        Assert.Equal(266UL << 10, board.HeapSize);
        Assert.Equal(("iram", "dram", "dram", "dram", "true"), (board.Setting("link.code"), board.Setting("link.data"),
            board.Setting("link.constants"), board.Setting("link.dataLoad"), board.Setting("link.dataAfterCode")));
        Assert.Equal("16K", board.Setting("link.stack"));
        Assert.Equal("256", board.Setting("link.vectorAlign")); // vectored mode: the table 256-byte aligned
        Assert.Equal("32", board.Setting("vectors"));
        Assert.Equal(("17", "18", "19"), (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"),
            board.Setting("interrupts.uart.irq")));
        Assert.Equal("266K", board.Capabilities["heap"]);
        Assert.Equal("usb", board.Setting(Esp32c3Runtime.ConsolePortSetting));
        Assert.True(board.HasConsole);
        // flashed by ChipSharp's own ROM loader client (esp-rom), esptool its fallback (--flasher esptool)
        Assert.Equal(("esp", "esp-rom"), (board.Image, board.Flasher));
        Assert.Equal(("5", "0x0", "esp32c3"), (board.Setting("esp.chipId"), board.Setting("esptool.offset"), board.Setting("esptool.chip")));
        Assert.Null(board.Setting("vm.stack")); // no interpreter engine on this chip
        // from the board
        Assert.Equal(("8", "9"), (board.Pins["LED"], board.Pins["BOOT"]));
        Assert.False(board.Pins.ContainsKey("RGB_LED")); // the standard SuperMini has a plain LED, no WS2812
        Assert.Equal("4MB", board.Setting("esp.flashSize"));
        Assert.Equal("40000000", board.Setting("clockHz"));
        Assert.True(board.IsComplete);
    }

    /// <summary>
    /// The target file and the chip's description agree: the program's SRAM1 is the chip's on both buses up to where the
    /// ROM's stack starts; the dispatch has the CPU's 32 lines and the events are lines the runtime may use (16-22, clear
    /// of ESP-IDF's Wi-Fi line 1 and disabled 6); the pins are GPIO 0-21; INTC's registers and the peripherals are where
    /// ESP-IDF's register headers have them; the description takes its registers from Espressif's SVD.
    /// </summary>
    [Fact]
    public void The_target_file_has_the_descriptions_SRAM_lines_pins_and_bases()
    {
        var target = ChipFiles.Targets.Load("esp32c3-supermini");
        var chip = ChipFiles.Read("esp32c3-supermini");
        ulong Constant(string name) => chip.Constants.Single(c => c.Name == name).Value;

        Assert.Equal(Path.Combine(ChipFiles.Folder, "esp32c3.json"), ChipCatalog.FindFile(target, ChipFiles.Folder));
        var iram = chip.Memory.Single(m => m.Name == "iram");
        var dram = chip.Memory.Single(m => m.Name == "dram");
        Assert.Equal((0x40380000ul, 384ul * 1024, 0x3fc80000ul, 384ul * 1024), (iram.Origin, iram.Size, dram.Origin, dram.Size));
        Assert.Equal(Constant("IRAM_DRAM_OFFSET"), iram.Origin - dram.Origin);
        Assert.Equal((iram.Origin, dram.Origin), (target.Memory["iram"].Origin, target.Memory["dram"].Origin));
        // the data region goes 10 KB past where the ROM's stack starts while it boots: its stack and start-up memory, free
        // once it has jumped to the program, for the heap and the stack (EspRiscvHeapTests); the code region stops there
        Assert.Equal(Constant("ROM_RESERVED_START") + 10 * 1024, target.Memory["dram"].End);
        Assert.Equal(Constant("ROM_RESERVED_START") + Constant("IRAM_DRAM_OFFSET"), target.Memory["iram"].End);
        Assert.Equal(Constant("CPU_INTERRUPT_LINES").ToString(System.Globalization.CultureInfo.InvariantCulture), target.Setting("vectors"));
        Assert.Equal(62ul, Constant("INTERRUPT_SOURCES"));
        Assert.Equal(5ul, Constant("IMAGE_CHIP_ID"));
        Assert.Equal(0ul, Constant("BOOTLOADER_FLASH_OFFSET"));
        foreach (var (_, node) in target.Settings["interrupts"]!.AsObject())
        {
            Assert.InRange(node!["irq"]!.GetValue<int>(), 16, 22);
        }

        Assert.Equal(Enumerable.Range(0, 22), chip.Pins.Select(p => p.Number));
        Assert.Equal(21, chip.Pins.Single(p => p.Functions.Contains("U0TXD")).Number);
        Assert.Equal(20, chip.Pins.Single(p => p.Functions.Contains("U0RXD")).Number);
        Assert.Equal((18, 19), (chip.Pins.Single(p => p.Functions.Contains("USB_DM")).Number, chip.Pins.Single(p => p.Functions.Contains("USB_DP")).Number));
        Assert.StartsWith("RV32IMC", Svd.Read(ChipFiles.Esp32c3Svd).Cpu, StringComparison.Ordinal);

        ulong Address(string register) => chip.Register(register)!.Address;
        ulong Base(string peripheral) => chip.Peripheral(peripheral)!.Base;
        int Irq(string name) => chip.Interrupts.Single(i => i.Name == name).Number;

        // INTC: INTERRUPT_CORE0's CPU registers (interrupt_core0_reg.h), in the SVD (no PLIC_MX), and the map registers at
        // 4 * the source's number
        Assert.Equal(0x600c2000ul, Base("INTERRUPT_CORE0"));
        Assert.Null(chip.Peripheral("PLIC_MX"));
        Assert.Equal((0x600c2104ul, 0x600c2108ul, 0x600c210cul, 0x600c2114ul, 0x600c2190ul, 0x600c2194ul),
            (Address("INTERRUPT_CORE0_CPU_INT_ENABLE"), Address("INTERRUPT_CORE0_CPU_INT_TYPE"),
                Address("INTERRUPT_CORE0_CPU_INT_CLEAR"), Address("INTERRUPT_CORE0_CPU_INT_PRI_0"),
                Address("INTERRUPT_CORE0_CPU_INT_PRI_31"), Address("INTERRUPT_CORE0_CPU_INT_THRESH")));
        Assert.Equal(0x600c2000ul + 0x54, Address("INTERRUPT_CORE0_UART_INTR_MAP"));
        Assert.Equal(0x600c2000ul + 4 * 21, Address("INTERRUPT_CORE0_UART_INTR_MAP"));
        Assert.Equal(0x600c2000ul + 4 * 26, Address("INTERRUPT_CORE0_USB_INTR_MAP"));
        Assert.Equal(0x600c2000ul + 4 * 37, Address("INTERRUPT_CORE0_SYSTIMER_TARGET0_INT_MAP"));
        Assert.Equal(0x600c2000ul + 4 * 16, Address("INTERRUPT_CORE0_GPIO_INTERRUPT_PRO_MAP"));
        Assert.Equal(0x600c2000ul + 4 * 50, Address("INTERRUPT_CORE0_CPU_INTR_FROM_CPU_0_MAP"));
        Assert.Equal((37, 38, 26, 21, 16, 50), (Irq("SYSTIMER_TARGET0"), Irq("SYSTIMER_TARGET1"), Irq("USB_DEVICE"),
            Irq("UART0"), Irq("GPIO"), Irq("FROM_CPU_INTR0")));

        // the peripherals' bases (reg_base.h), all of them other than the C5's and the C6's
        Assert.Equal(
            (0x60004000ul, 0x60009000ul, 0x60000000ul, 0x60010000ul, 0x60013000ul, 0x60019000ul, 0x60023000ul, 0x60024000ul),
            (Base("GPIO"), Base("IO_MUX"), Base("UART0"), Base("UART1"), Base("I2C0"), Base("LEDC"), Base("SYSTIMER"), Base("SPI2")));
        Assert.Equal((0x60040000ul, 0x60043000ul, 0x600c0000ul, 0x60026000ul, 0x60008000ul, 0x6001f000ul, 0x60020000ul),
            (Base("APB_SARADC"), Base("USB_DEVICE"), Base("SYSTEM"), Base("APB_CTRL"), Base("RTC_CNTL"), Base("TIMG0"), Base("TIMG1")));
        // SYSTEM's clocks and resets (no PCR), RTC_CNTL's watchdogs, the GPIO block's C3 layout
        Assert.Null(chip.Peripheral("PCR"));
        Assert.Equal((0x600c0010ul, 0x600c0018ul, 0x600c0058ul),
            (Address("SYSTEM_PERIP_CLK_EN0"), Address("SYSTEM_PERIP_RST_EN0"), Address("SYSTEM_SYSCLK_CONF")));
        Assert.Equal((0x60008090ul, 0x600080a8ul, 0x600080acul, 0x600080b0ul),
            (Address("RTC_CNTL_WDTCONFIG0"), Address("RTC_CNTL_WDTWPROTECT"), Address("RTC_CNTL_SWD_CONF"), Address("RTC_CNTL_SWD_WPROTECT")));
        Assert.Equal((0x60004024ul, 0x6000403cul, 0x6000405cul, 0x60004074ul, 0x60004154ul, 0x60004554ul, 0x60009004ul),
            (Address("GPIO_ENABLE_W1TS"), Address("GPIO_IN"), Address("GPIO_PCPU_INT"), Address("GPIO_PIN0"),
                Address("GPIO_FUNC0_IN_SEL_CFG"), Address("GPIO_FUNC0_OUT_SEL_CFG"), Address("IO_MUX_GPIO0")));
        // the USB Serial/JTAG port's EP1 and EP1_CONF at the C6's offsets
        Assert.Equal((0x60043000ul, 0x60043004ul), (Address("USB_DEVICE_EP1"), Address("USB_DEVICE_EP1_CONF")));
    }

    [Fact]
    public void Clang_gets_the_chips_march_and_the_linker_script_splits_the_code_and_the_data_over_SRAM1s_two_buses()
    {
        var board = Targets.Load("esp32c3-supermini").WithoutHeap();
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-march=rv32imc_zicsr_zifencei", "-mabi=ilp32"], settings.ProcessorFlags(ClangDriver.Clang));
        Assert.Equal(["--gc-sections", "-z", "max-page-size=4"], board.Settings["link"]!["flags"]!.AsArray().Select(f => (string)f!));
        var script = LinkerScript.Write(board, settings);

        // the code through the instruction bus, the rest through the data bus, after the code's bytes there; the stack the
        // data region's last 16 KB: the code ends at 0x403dc710, where the ROM's stack is while it boots; the data region at
        // 0x3fcdef10, where the ROM's data its functions use is (what is loaded stays below 0x3fcdc710: the image's check)
        Assert.Contains("iram (rx) : ORIGIN = 0x40380000, LENGTH = 0x5c710", script);
        Assert.Contains("dram (rwx) : ORIGIN = 0x3fc80000, LENGTH = 0x5af10", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x3fcdaf10, LENGTH = 0x4000", script);
        Assert.Contains(".vectors : ALIGN(0x100)", script);
        Assert.Contains("__chipsharp_code_end = .;", script);
        Assert.Contains(".esp_app_desc ALIGN(ORIGIN(dram) + (__chipsharp_code_end - ORIGIN(iram)), 16) :", script);
        // a RISC-V chip's small constants are constants too, on the data bus with the others
        Assert.Contains("*(.rodata .rodata.* .srodata .srodata.*)", script);
        Assert.Contains("__chipsharp_stack_top = ORIGIN(stack) + LENGTH(stack);", script);
    }

    [PicoFact]
    public void A_program_links_its_code_into_IRAM_and_the_rest_into_DRAM_after_it_with_the_vector_table_first()
    {
        var program = Esp32c3Build.Build(Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(243, elf.Machine); // EM_RISCV
        Assert.Equal(elf.Symbols["chipsharp_reset"], elf.Entry);

        // the vector table at the code's start, 256-byte aligned (its 32 jumps, 128 bytes), then the trap entry, which the
        // reset handler's direct-mode mtvec names: in vectored mode the core takes mtvec & ~0xff, the table's first entry
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal(Esp32c3Build.IramStart, vectors.Address);
        Assert.Equal(elf.Symbols["chipsharp_vector_table"], vectors.Address);
        Assert.Equal(vectors.Address + 128, elf.Symbols["chipsharp_trap"]);
        Assert.Equal(vectors.Address, elf.Symbols["chipsharp_trap"] & ~0xffu);

        // ESP-IDF's application description first on the data bus, where the code's bytes end there
        var codeEnd = elf.Symbols["__chipsharp_code_end"];
        var description = Assert.Single(elf.Sections, s => s.Name == ".esp_app_desc");
        Assert.Equal(((codeEnd - Esp32c3Build.IramDramOffset + 15) & ~15u, 256u), (description.Address, description.Size));

        var loaded = elf.Segments.Where(s => s.Data.Length > 0).ToList();
        Assert.Equal(2, loaded.Count);
        Assert.All(loaded, segment => Assert.Equal(segment.VirtualAddress, segment.PhysicalAddress));
        var code = Assert.Single(loaded, s => s.PhysicalAddress >= Esp32c3Build.IramStart);
        var data = Assert.Single(loaded, s => s.PhysicalAddress < Esp32c3Build.IramStart);
        Assert.InRange(code.PhysicalAddress + (uint)code.Data.Length, Esp32c3Build.IramStart, codeEnd);
        Assert.InRange(data.PhysicalAddress, codeEnd - Esp32c3Build.IramDramOffset, Esp32c3Build.DramEnd);
        Assert.InRange(data.PhysicalAddress + (uint)data.Data.Length, Esp32c3Build.DramStart, Esp32c3Build.DramEnd);
        Assert.Equal(Esp32c3Build.StackTop, elf.Symbols["__chipsharp_stack_top"]);
        Assert.Contains("chipsharp_chip_boot", elf.Symbols.Keys);
        Assert.Contains("chipsharp_trap_dispatch", elf.Symbols.Keys);
        Assert.Contains(LlvmCodeGenerator.EntrySymbol, elf.Symbols.Keys);
    }

    [PicoFact]
    public void The_code_is_RV32IMC_the_table_jumps_to_the_trap_entry_and_the_start_up_sets_mtvec_in_vectored_mode()
    {
        var program = Esp32c3Build.Build(Computes, "Computes", _scratch);

        var attributes = Esp32c3Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        var arch = attributes.Split('\n').Single(line => line.Contains("Value: rv32", StringComparison.Ordinal));
        Assert.Matches(@"Value: rv32i2p1_m2p0_c2p0_zicsr2p0_zifencei2p0(_zmmul1p0)?(_zca1p0)?\s*$", arch);

        var code = Esp32c3Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        string Function(string name)
        {
            var body = code[code.IndexOf($"<{name}>:", StringComparison.Ordinal)..];
            return body[..body.IndexOf("\n\n", StringComparison.Ordinal)];
        }

        // the table: 32 four-byte jumps, each to the trap entry
        var table = Function("chipsharp_vector_table");
        Assert.Equal(32, table.Split('\n').Count(line => line.Contains("\tj\t", StringComparison.Ordinal) && line.Contains("<chipsharp_trap>", StringComparison.Ordinal)));

        // the C3's first steps: the watchdogs' write keys (RTC_CNTL's and the super watchdog's), the CPU's clock in
        // SYSCLK_CONF, and mtvec = the table | 1
        var boot = Function("chipsharp_chip_boot");
        Assert.Contains("0x50d84", boot);
        Assert.Contains("0x8f1d3", boot);
        Assert.Contains("0x600c0", boot);
        Assert.Contains("csrw\tmtvec,", boot);
        Assert.Matches(@"ori\t\w+, \w+, 0x1\s", boot);
        Assert.Contains("mret", code);
        Assert.DoesNotContain("fadd", code);
    }

    /// <summary>
    /// The C3 has no A, and no mie: a program that takes an event's add and remove (Interlocked's CompareExchange on a
    /// reference: the heap's lock, interrupts off), the events, the console and UART0 has no lr, sc or amo* instruction,
    /// and names mie nowhere (the C3's ROM enables a line in INTC alone).
    /// </summary>
    [PicoFact]
    public void A_program_with_events_and_every_interrupt_has_no_atomic_instruction_and_never_names_mie()
    {
        var program = Esp32c3Build.Build(Everything, "Everything", _scratch);

        var code = Esp32c3Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        Assert.Contains("<chipsharp_heap_lock>:", code);
        Assert.DoesNotMatch(Atomic(), code);
        Assert.DoesNotMatch(Mie(), code);
        Assert.Contains("<chipsharp_isr_irq17>:", code); // the timer event
        Assert.Contains("<chipsharp_isr_irq18>:", code); // the pin event
        Assert.Contains("<chipsharp_isr_irq19>:", code); // the uart event
        Assert.Contains("<chipsharp_isr_irq21>:", code); // the USB console's receive
    }

    [Fact]
    public void The_dispatch_has_a_handler_for_each_of_the_32_lines_and_the_interrupt_entry_starts_with_the_table()
    {
        var files = new Esp32c3Runtime().InterruptEntry(Targets.Load("esp32c3-supermini")).Files;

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
            ("pll", """{ "inherits": "esp32c3-supermini", "clockHz": 160000000 }"""),
            ("odd", """{ "inherits": "esp32c3-supermini", "clockHz": 80000000 }""")));

        Esp32c3Runtime.CheckClock(Targets.Load("esp32c3-supermini"));
        Assert.Contains("rtc_clk_cpu_freq_set_config", Assert.Throws<ChipSharpException>(() => Esp32c3Runtime.CheckClock(targets.Load("pll"))).Message);
        Assert.Contains("40000000", Assert.Throws<ChipSharpException>(() => Esp32c3Runtime.CheckClock(targets.Load("odd"))).Message);
    }

    /// <summary>
    /// The console's port is the target's "consolePort": the USB Serial/JTAG port by default, UART0 when a board file says
    /// so (esp32c3_console.c then, and the shared layer leaves the USB port alone); anything else is a build error.
    /// </summary>
    [Fact]
    public void The_console_is_on_the_USB_port_unless_the_target_puts_it_on_UART0()
    {
        var targets = new TargetLoader(TargetFiles.WithShipped(Path.Combine(_scratch, "targets"),
            ("uart", """{ "inherits": "esp32c3-supermini", "consolePort": "uart0" }"""),
            ("odd", """{ "inherits": "esp32c3-supermini", "consolePort": "uart1" }""")));
        var runtime = new Esp32c3Runtime();
        var usb = Targets.Load("esp32c3-supermini");
        var uart = targets.Load("uart");

        Assert.Equal("usb", Esp32c3Runtime.ConsolePort(usb));
        Assert.Equal("uart0", Esp32c3Runtime.ConsolePort(uart));
        Assert.Contains("#define C3_CONSOLE_UART0 0\n", Esp32c3Runtime.ConfigHeader(usb).Content);
        Assert.Contains("#define C3_CONSOLE_UART0 1\n", Esp32c3Runtime.ConfigHeader(uart).Content);
        Assert.DoesNotContain(runtime.Startup(usb).Files, f => f.FileName == Esp32c3Runtime.ConsoleUartFileName);
        Assert.Contains(runtime.Startup(uart).Files, f => f.FileName == Esp32c3Runtime.ConsoleUartFileName);
        Assert.Contains(runtime.Startup(uart).Files, f => f.FileName == Esp32c3Runtime.ConfigFileName);
        Assert.Contains("\"uart1\"", Assert.Throws<ChipSharpException>(() => Esp32c3Runtime.ConsolePort(targets.Load("odd"))).Message);
    }

    [PicoFact]
    public void Chipsharp_build_makes_the_elf_with_the_registered_runtimes_and_the_esp_images()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "esp32c3-supermini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
            KeepIntermediates = true,
        });

        Assert.Equal(Path.Combine(_scratch, "out", "Computes.bin"), result.OutputPath);
        var elf = ElfFile.Read(Path.Combine(_scratch, "out", "Computes.elf"));
        Assert.Equal(elf.Entry, ChipSharp.Image.Esp.EspImage.Read(File.ReadAllBytes(result.OutputPath)).Entry);
        var rom = ChipSharp.Image.Esp.EspImage.Read(File.ReadAllBytes(Path.Combine(_scratch, "out", "Computes.rom.bin")));
        Assert.Equal(5, rom.ChipId);
        Assert.Equal(elf.Entry, rom.Entry);
    }

    /// <summary>An instruction of RISC-V's A: lr.w, sc.w or amo*.w, as llvm-objdump writes them.</summary>
    [GeneratedRegex(@"\t(lr\.w|sc\.w|amo[a-z]+\.w)\b")]
    private static partial Regex Atomic();

    /// <summary>The CSR mie (or mip), as llvm-objdump names it in a csr instruction.</summary>
    [GeneratedRegex(@"\tcsr\w*\t[^\n]*\bmi[ep]\b")]
    private static partial Regex Mie();
}

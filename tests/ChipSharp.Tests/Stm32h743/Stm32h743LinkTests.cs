using System.Buffers.Binary;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Stm32h743;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32h743;

/// <summary>
/// The STM32H743VI and the WeAct MiniSTM32H743 up to a linked .elf: the target files (armv7m, stm32h743vi, weact-h743)
/// and what the clang toolchain makes of them (thumbv7em, the Cortex-M7 with the double-precision FPU, hard float; the
/// linker script with the heap in a RAM of its own, "link.heap"), the chip's facts against its description (ST's SVD and
/// chips/stm32h743vi.json), and the .elf of a program: the vector table at the flash's start (the stack's top, the reset
/// handler, the core's exceptions, the chip's 150 interrupts, aligned to 1 KB), the variables and the stack in the DTCM,
/// the heap in the AXI SRAM, VFP code for doubles, and the chip's first steps (the supply, voltage scale 1, the clock
/// from the crystal at 400 MHz, the flash's wait states, the I-cache, SysTick, TIM5).
/// </summary>
public sealed partial class Stm32h743LinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A program that computes and keeps objects: a loop over a table, products and quotients of ints and longs, doubles,
    /// and a List on the heap; from a volatile seed, so that LLVM cannot work it all out first.
    /// </summary>
    internal const string Computes = """
        using System.Collections.Generic;

        static class Program
        {
            static volatile int seed = 7;
            static long total;
            static int[] table = { 3, 1, 4, 1, 5, 9, 2, 6 };

            static int Main()
            {
                var kept = new List<long>();
                int product = seed;
                for (int i = 0; i < table.Length; i++)
                {
                    total += (long)table[i] * (1000000007L + seed) / (i + seed);
                    product = product * (table[i] + seed) + (int)(total % (i + seed));
                    kept.Add(total);
                }

                double half = total / (2.0 + seed);
                double root = System.Math.Sqrt(half);
                return (int)(total % 97) + product / seed + kept.Count + (half > 1 ? 1 : 0) + (root > 1 ? 1 : 0);
            }
        }
        """;

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("weact-h743");

        Assert.Equal(["weact-h743", "stm32h743vi", "armv7m"], board.InheritanceChain);
        // from armv7m
        Assert.Equal(("llvm", "clang", 4), (board.Backend, board.Toolchain, board.PointerSize));
        Assert.True(board.HasCapability("hwMultiply") && board.HasCapability("hwDivide") && board.HasCapability("stackCheck"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // from stm32h743vi: the Cortex-M7 with doubles in its FPU, hard float
        Assert.Equal(("stm32h743", "cortex-m7", "thumbv7em-none-eabihf"), (board.Runtime, board.Cpu, board.Triple));
        Assert.Equal(("fpv5-d16", "hard"), (board.Setting("mfpu"), board.Setting("mfloatAbi")));
        Assert.Equal(new MemoryRegion(0x08000000, 2 * 1024 * 1024), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x20000000, 128 * 1024), board.Memory["dtcm"]);
        Assert.Equal(new MemoryRegion(0x24000000, 512 * 1024), board.Memory["axisram"]);
        Assert.Equal(new MemoryRegion(0x30000000, 288 * 1024), board.Memory["sram123"]);
        Assert.Equal(new MemoryRegion(0x38000000, 64 * 1024), board.Memory["sram4"]);
        Assert.Equal(("flash", "dtcm", "16K", "1024"), (board.Setting("link.code"), board.Setting("link.data"),
            board.Setting("link.stack"), board.Setting("link.vectorAlign")));
        Assert.Equal(["axisram", "sram123", "sram4"], board.HeapRegions);
        Assert.Equal(("150", "4"), (board.Setting("vectors"), board.Setting("nvicPriorityBits")));
        // the events past the NVIC's 150: the runtime's handlers call their methods
        Assert.Equal(("150", "151", "152"),
            (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"), board.Setting("interrupts.uart.irq")));
        Assert.Equal(864UL * 1024, board.HeapSize); // the AXI SRAM's 512 KB, SRAM1-SRAM3's 288 KB, SRAM4's 64 KB
        Assert.True(board.HasConsole && board.HasCapability("consoleInput") && board.HasCapability("clock"));
        Assert.True(board.HasCapability("pullDown") && board.HasCapability("i2c") && board.HasCapability("spi"));
        Assert.Equal(("1", "14", "16", "true"),
            (board.Capabilities["uart"], board.Capabilities["adc"], board.Capabilities["pwm"], board.Capabilities["adcTemperature"]));
        Assert.Equal("""{"sda":[23],"scl":[22]}""", board.Settings["i2c"]!["buses"]!.AsArray().Single()!.ToJsonString());
        Assert.Equal(["""{"sck":[19],"tx":[55],"rx":[20]}""", """{"sck":[76],"tx":[78],"rx":[77]}"""],
            board.Settings["spi"]!["buses"]!.AsArray().Select(bus => bus!.ToJsonString()));
        Assert.Equal(("[20000,400000]", "[390625,50000000]", "[1,100000000]", "[1526,6250000]"),
            (board.Settings["i2c"]!["frequency"]!.ToJsonString(), board.Settings["spi"]!["frequency"]!.ToJsonString(),
                board.Settings["pwm"]!["frequency"]!.ToJsonString(), board.Settings["uart"]!["baud"]!.ToJsonString()));
        // from the board: no image (the .elf is the program), ChipSharp's own ST-LINK client (stlink) through SWD, probe-rs its
        // fallback; the LED on PE3, K1 on PC13; not PC14
        // and PC15 (the 32.768 kHz crystal's)
        Assert.Null(board.Image);
        Assert.Equal(("stlink", "STM32H743VITx"), (board.Flasher, board.Setting("probeRs.chip")));   // probe-rs: --flasher probe-rs
        Assert.Equal("400000000", board.Setting("clockHz"));
        Assert.Equal(("67", "45"), (board.Pins["LED"], board.Pins["KEY"]));
        var pins = board.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToList();
        Assert.DoesNotContain(13, pins);
        Assert.DoesNotContain(14, pins);
        Assert.DoesNotContain(46, pins);
        Assert.DoesNotContain(47, pins);
        Assert.DoesNotContain(112, pins);
        Assert.Contains(45, pins);
        Assert.Contains(67, pins);
        Assert.True(board.IsComplete);
    }

    [Fact]
    public void Clang_gets_the_Cortex_M7_with_doubles_and_the_linker_script_puts_the_heap_in_the_AXI_SRAM()
    {
        var board = Targets.Load("weact-h743");
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-mcpu=cortex-m7", "-mfpu=fpv5-d16", "-mfloat-abi=hard"], settings.ProcessorFlags(ClangDriver.Clang));
        Assert.Equal(("axisram", 0UL), (settings.Heap!.Name, settings.HeapInData));

        var script = LinkerScript.Write(board, settings);

        Assert.Contains("flash (rx) : ORIGIN = 0x8000000, LENGTH = 0x200000", script);
        // the DTCM: the variables, then the stack's 16 KB at its end; the heap at the AXI SRAM's start, all 512 KB of it
        Assert.Contains("dtcm (rwx) : ORIGIN = 0x20000000, LENGTH = 0x1c000", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x2001c000, LENGTH = 0x4000", script);
        Assert.Contains("/* the heap (capabilities.heap), at the start of axisram (link.heap) */", script);
        Assert.Contains("heap (rw) : ORIGIN = 0x24000000, LENGTH = 0x80000", script);
        Assert.Contains(".vectors : ALIGN(0x400)", script);
        Assert.Contains("} > dtcm AT > flash", script);
        Assert.Contains("__chipsharp_stack_top = ORIGIN(stack) + LENGTH(stack);", script);
        // the heap is not below the stack: the stack may go down to the variables
        Assert.Contains("__chipsharp_stack_bottom = __chipsharp_bss_end;", script);
    }

    [Fact]
    public void Every_other_chip_keeps_its_heap_between_its_variables_and_its_stack()
    {
        // a heap in a RAM of its own (link.heap's first region not the data region) is the H743's (its Ethernet boards' too:
        // the NUCLEO-H743ZI2's chip and board, the WeAct with a LAN8720) and the PSRAM boards' alone (the ESP32-CAM, the
        // ESP32-S3 N16R8, the Pico Plus 2): every other target with a heap has it in its data
        // region, as before (the ESP32-S3's first region is its data region, its others its heap's whole: Esp32HeapTests)
        var root = Path.Combine(AppContext.BaseDirectory, "targets");
        var heaps = 0;
        foreach (var file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name is "stm32h743vi" or "weact-h743" or "weact-h743-usb" or "stm32h743zi" or "nucleo-h743zi2" or "weact-h743-lan8720"
                or "esp32-cam" or "esp32s3-n16r8" or "pico-plus2")
            {
                continue;
            }

            TargetDescription target;
            ChipSettings settings;
            try
            {
                target = Targets.Load(name);
                settings = ChipSettings.Read(target);
            }
            catch (ChipSharpException)
            {
                continue; // not a clang chip, or a target others complete
            }

            Assert.Null(settings.Heap);
            Assert.Equal(settings.HeapSize, settings.HeapInData);
            if (settings.HeapSize > 0)
            {
                heaps++;
                Assert.Contains("/* the heap (capabilities.heap), between the variables and the stack */",
                    LinkerScript.Write(target, settings));
            }
        }

        Assert.True(heaps >= 5, $"{heaps} targets with a heap");
    }

    [Fact]
    public void A_heap_too_big_for_its_RAM_and_a_heap_in_the_flash_are_refused()
    {
        Directory.CreateDirectory(_scratch);
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        File.WriteAllText(Path.Combine(targets, "board", "big-heap.json"),
            """{ "name": "big-heap", "inherits": "weact-h743", "capabilities": { "heap": "1M" } }""");
        File.WriteAllText(Path.Combine(targets, "board", "flash-heap.json"),
            """{ "name": "flash-heap", "inherits": "weact-h743", "link": { "heap": "flash" }, "capabilities": { "heap": "64K" } }""");
        var loader = new TargetLoader(targets);

        Assert.Contains("'capabilities.heap' is 1024 KB, more than the 512 KB of axisram (link.heap) it is kept in",
            Assert.Throws<ChipSharpException>(() => loader.Load("big-heap")).Message);
        Assert.Contains("'link.heap' is \"flash\"; it names the RAM the heap is in",
            Assert.Throws<ChipSharpException>(() => ChipSettings.Read(loader.Load("flash-heap"))).Message);
    }

    [Fact]
    public void The_target_files_facts_are_the_chips_description()
    {
        var target = Targets.Load("stm32h743vi");
        var chip = ChipFiles.Read("stm32h743vi");

        Assert.Equal(Path.Combine(ChipFiles.Folder, "stm32h743vi.json"), ChipCatalog.FindFile(target, ChipFiles.Folder));
        Assert.Equal(("stm32h743vi", "cortex-m7"), (chip.Name, chip.Cpu));
        ChipMemory Region(string name) => chip.Memory.Single(m => m.Name == name);
        foreach (var name in (string[])["flash", "dtcm", "axisram"])
        {
            Assert.Equal(target.Memory[name], new MemoryRegion(Region(name).Origin, Region(name).Size));
        }

        // the vector table's 150 interrupts are the SVD's, 0 (WWDG) to 149 (WAKEUP_PIN)
        Assert.Equal(150, int.Parse(target.Setting("vectors")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(150UL, chip.Constants.Single(c => c.Name == "STM32H743_VECTORS").Value);
        Assert.Equal(149, chip.Interrupts.Max(i => i.Number));
        // the interrupts the runtime takes
        int Irq(string name) => chip.Interrupts.Single(i => i.Name == name).Number;
        Assert.Equal((50, 37, 6, 23, 40), (Irq("TIM5"), Irq("USART1"), Irq("EXTI0"), Irq("EXTI9_5"), Irq("EXTI15_10")));
        Assert.Equal((31, 32, 35, 84), (Irq("I2C1_EV"), Irq("I2C1_ER"), Irq("SPI1"), Irq("SPI4")));

        // the pins: port * 16 + bit, the names the target's "pinNames" has, the functions its tables use
        var names = target.Settings["pinNames"]!.AsArray().Select(n => (string)n!).ToList();
        Assert.All(chip.Pins, pin => Assert.Equal(pin.Name, names[pin.Number]));
        Assert.Equal(82, chip.Pins.Count);
        int PinOf(string function) => chip.Pins.Single(p => p.Functions.Contains(function)).Number;
        Assert.Equal((9, 10), (PinOf("USART1_TX (AF7)"), PinOf("USART1_RX (AF7)")));
        Assert.Equal((23, 22), (PinOf("I2C1_SDA (AF4)"), PinOf("I2C1_SCL (AF4)")));
        Assert.Equal((19, 55, 20), (PinOf("SPI1_SCK (AF5)"), PinOf("SPI1_MOSI (AF5)"), PinOf("SPI1_MISO (AF5)")));
        Assert.Equal((76, 78, 77), (PinOf("SPI4_SCK (AF5)"), PinOf("SPI4_MOSI (AF5)"), PinOf("SPI4_MISO (AF5)")));
        Assert.Equal(target.Settings["pinFunctions"]!["pwm"]!.AsArray().Select(n => (int)n!),
            ((string[])["TIM1_CH1 (AF1)", "TIM1_CH2 (AF1)", "TIM1_CH3 (AF1)", "TIM1_CH4 (AF1)", "TIM2_CH1 (AF1)",
                "TIM2_CH2 (AF1)", "TIM2_CH3 (AF1)", "TIM2_CH4 (AF1)", "TIM3_CH1 (AF2)", "TIM3_CH2 (AF2)", "TIM3_CH3 (AF2)",
                "TIM3_CH4 (AF2)", "TIM4_CH1 (AF2)", "TIM4_CH2 (AF2)", "TIM4_CH3 (AF2)", "TIM4_CH4 (AF2)"]).Select(PinOf));
        Assert.Equal(target.Settings["pinFunctions"]!["adc"]!.AsArray().Select(n => (int)n!),
            ((string[])["ADC1_INP16", "ADC1_INP17", "ADC12_INP14", "ADC12_INP15", "ADC12_INP18", "ADC12_INP19", "ADC12_INP3",
                "ADC12_INP7", "ADC12_INP9", "ADC12_INP5", "ADC123_INP10", "ADC123_INP11", "ADC12_INP4", "ADC12_INP8"])
                .Select(PinOf));
        // the debug port's and the crystal's pins are left to them
        var usable = target.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToHashSet();
        Assert.Equal([13, 14, 112, 113], chip.Pins.Select(p => p.Number).Where(n => !usable.Contains(n)).Order());
        Assert.Equal(16, target.Settings["pinEvent"]!["lines"]!.AsArray().Count);
    }

    [PicoFact]
    public void A_program_links_with_the_vector_table_at_the_flashs_start_the_variables_in_the_DTCM_and_the_heap_in_the_AXI_SRAM()
    {
        var program = Stm32h743Build.Build(Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(40, elf.Machine); // EM_ARM
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, elf.Entry | 1);

        // the vector table: 16 + 150 words at 0x08000000, the stack's top, the reset handler (Thumb: bit 0 set), SysTick's
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal((Stm32h743Build.FlashStart, 4u * 166), (vectors.Address, vectors.Size));
        var words = Words(elf, Stm32h743Build.FlashStart, 166);
        Assert.Equal(elf.Symbols["__chipsharp_stack_top"], words[0]);
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, words[1]);
        Assert.Equal(elf.Symbols["chipsharp_isr_systick"] | 1, words[15]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq50"] | 1, words[16 + 50]); // TIM5: the alarm
        Assert.Equal(0u, words[7]);
        Assert.All(words.Skip(16), word => Assert.True((word & 1) == 1 && word > Stm32h743Build.FlashStart));

        // the code, constants and .data's starting values in flash; .data, .bss and the stack in the DTCM; the heap in the
        // AXI SRAM
        var text = Assert.Single(elf.Sections, s => s.Name == ".text");
        Assert.True(text.Address >= vectors.Address + vectors.Size);
        Assert.InRange(elf.Symbols["__chipsharp_data_load"], text.Address + text.Size, Stm32h743Build.FlashEnd);
        Assert.Equal(Stm32h743Build.DtcmStart, elf.Symbols["__chipsharp_data_start"]);
        Assert.Equal(Stm32h743Build.DtcmEnd, elf.Symbols["__chipsharp_stack_top"]);
        Assert.Equal((Stm32h743Build.AxiSramStart, Stm32h743Build.AxiSramEnd),
            (elf.Symbols["__chipsharp_heap_start"], elf.Symbols["__chipsharp_heap_end"]));
        Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
            Assert.InRange(segment.PhysicalAddress + (uint)segment.Data.Length, Stm32h743Build.FlashStart, Stm32h743Build.FlashEnd));

        // the chip's first steps and the base's are in; doubles in the FPU: no compiler-rt for their arithmetic
        Assert.Contains("chipsharp_chip_init", elf.Symbols.Keys);
        Assert.Contains("armv7m_systick_start", elf.Symbols.Keys);
        Assert.Contains(LlvmCodeGenerator.EntrySymbol, elf.Symbols.Keys);
        Assert.All((string[])["__aeabi_dadd", "__aeabi_ddiv", "__aeabi_dmul", "__aeabi_fdiv", "__aeabi_d2f", "__aeabi_idiv"],
            helper => Assert.DoesNotContain(helper, elf.Symbols.Keys));
        Assert.Contains("__aeabi_ldivmod", elf.Symbols.Keys);
    }

    [PicoFact]
    public void Chipsharp_build_writes_the_elf_with_the_registered_runtimes()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "weact-h743",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
        });

        // no image format: the linked program itself, which probe-rs writes (it says its own addresses)
        Assert.Equal(Path.Combine(_scratch, "out", "Computes.elf"), result.OutputPath);
        var elf = ElfFile.Read(result.OutputPath);
        Assert.Equal(Stm32h743Build.FlashStart, elf.Sections.Single(s => s.Name == ".vectors").Address);
        Assert.Equal("flash", result.Memory.Code!.Region);
    }

    [PicoFact]
    public void The_code_is_for_the_Cortex_M7_with_doubles_and_the_start_up_sets_the_supply_the_clock_the_cache_SysTick_and_TIM5()
    {
        var program = Stm32h743Build.Build(Computes, "Computes", _scratch);

        // the build attributes: ARMv7E-M, the FPv5 with doubles (ARMv8's FP architecture with 16 double registers, as the
        // attribute names it), the VFP calling convention
        var attributes = Stm32h743Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        Assert.Matches(@"TagName: CPU_arch\s+Description: ARM v7E-M", attributes);
        Assert.Matches(@"TagName: FP_arch\s+Description: ARMv8-a FP-D16", attributes);
        Assert.Matches(@"TagName: ABI_VFP_args\s+Description: AAPCS VFP", attributes);

        // llvm-objdump decodes the FPU's instructions only for the CPU named (else "<unknown>")
        var code = Stm32h743Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", "--mcpu=cortex-m7", program.Elf);
        Assert.Matches(@"\tvdiv\.f64\t", code);   // doubles in the FPU
        Assert.Matches(@"\tvcvt\.f64\.s32\t", code);
        Assert.DoesNotContain("<unknown>", code);

        // the reset handler turns the FPU on first (CPACR, 0xE000ED88) before anything compiled runs
        var reset = Stm32h743Build.Function(code, "chipsharp_reset");
        Assert.Contains("0xed88", reset);
        Assert.Contains("<chipsharp_start>", reset);

        // the chip's first steps: PWR and RCC (0x5802xxxx), the flash's ACR (0x52002000), ICIALLU (0xE000EF50), DBGMCU_CR
        // (0x5C001004), TIM5 (0x40000C00); six waits: ACTVOSRDY, VOSRDY, HSERDY, PLL1RDY, the flash's ACR read back, SWS
        var init = Stm32h743Build.Function(code, "chipsharp_chip_init");
        Assert.Contains("0x5802", init);
        Assert.Contains("0x5200", init);
        Assert.Contains("0xef50", init);
        Assert.Contains("0x5c00", init);
        Assert.Contains("<armv7m_systick_start>", init);
        Assert.Equal(6, LoopBack().Count(init));
    }

    [Fact]
    public void The_runtime_refuses_a_clock_other_than_its_400_MHz()
    {
        Directory.CreateDirectory(_scratch);
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        File.WriteAllText(Path.Combine(targets, "board", "fast-h743.json"),
            """{ "name": "fast-h743", "inherits": "weact-h743", "clockHz": 480000000 }""");

        Assert.Equal("Target 'fast-h743': 'clockHz' is \"480000000\"; the stm32h743 runtime runs the CPU at 400000000 (PLL1 " +
            "from the board's HSE, at voltage scale 1).",
            Assert.Throws<ChipSharpException>(() => new Stm32h743Runtime().Startup(new TargetLoader(targets).Load("fast-h743"))).Message);
    }

    [Fact]
    public void The_registered_runtimes_and_the_flasher_are_the_boards()
    {
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), Targets.Load("weact-h743"),
            "Program", Path.GetTempPath()));

        Assert.IsType<Stm32h743Runtime>(registry.Get<IArchRuntime>("stm32h743"));
        Assert.IsType<ArmV7MRuntime>(registry.Get<IArchRuntime>("armv7m"));
        Assert.IsType<ChipSharp.Flasher.ProbeRs.ProbeRsFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("probe-rs"));

        // the runtime's files: the base's, the chip's headers from its description, its own
        var files = new Stm32h743Runtime().Startup(Targets.Load("weact-h743")).Files.Select(f => f.FileName).ToList();
        Assert.Contains(ArmV7MRuntime.ConfigFileName, files);
        Assert.Contains(ArmV7MRuntime.ConsoleFailuresFileName, files);
        Assert.Contains(Stm32h743Runtime.RegistersFileName, files);
        Assert.Contains(Stm32h743Runtime.UsartFileName, files);
        Assert.Contains(Stm32h743Runtime.SpiFileName, files);
    }

    /// <summary><paramref name="count"/> words of the program's flash from <paramref name="address"/> on.</summary>
    private static uint[] Words(ElfFile elf, uint address, int count)
    {
        var segment = elf.Segments.Single(s => s.Data.Length > 0 && s.PhysicalAddress <= address
            && address + 4 * (uint)count <= s.PhysicalAddress + (uint)s.Data.Length);
        var offset = (int)(address - segment.PhysicalAddress);
        return [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(segment.Data.AsSpan(offset + 4 * i)))];
    }

    /// <summary>A branch back into chipsharp_chip_init (a negative offset): a loop that waits for a flag.</summary>
    [GeneratedRegex(@"\tb(ne|eq|lo|hs|mi|pl)(\.w)?\t[^\n]*<chipsharp_chip_init\+0x[0-9a-f]+> @ imm = #-")]
    private static partial Regex LoopBack();
}

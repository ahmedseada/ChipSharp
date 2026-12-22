using System.Buffers.Binary;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Flasher.ProbeRs;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Stm32f411;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32f411;

/// <summary>
/// The STM32F411CE and the Black Pill up to a linked .elf: the target files (armv7m, stm32f411ce, blackpill-f411) and
/// what the clang toolchain makes of them (thumbv7em, the Cortex-M4 with its single-precision FPU and the hard-float ABI;
/// the linker script), the chip's facts against its description (ST's SVD and chips/stm32f411ce.json), and the .elf of a
/// program: the vector table at the flash's start (the stack's top, the reset handler, the core's exceptions, the chip's
/// 86 interrupts), the code in the 512 KB of flash, the variables, the heap and the stack in the 128 KB of SRAM, the FPU
/// on at reset and floats in it, and the chip's first steps (the regulator, the clock from the crystal at 96 MHz, the
/// flash's wait states, SysTick, TIM5).
/// </summary>
public sealed partial class Stm32f411LinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("blackpill-f411");

        Assert.Equal(["blackpill-f411", "stm32f411ce", "armv7m"], board.InheritanceChain);
        // from armv7m
        Assert.Equal(("llvm", "clang", 4), (board.Backend, board.Toolchain, board.PointerSize));
        Assert.True(board.HasCapability("hwMultiply") && board.HasCapability("hwDivide") && board.HasCapability("stackCheck"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // from stm32f411ce: the Cortex-M4 with its FPU
        Assert.Equal(("stm32f411", "cortex-m4", "thumbv7em-none-eabihf"), (board.Runtime, board.Cpu, board.Triple));
        Assert.Equal(("fpv4-sp-d16", "hard"), (board.Setting("mfpu"), board.Setting("mfloatAbi")));
        Assert.True(board.HasCapability("fpu"));
        Assert.Equal(new MemoryRegion(0x08000000, 512 * 1024), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x20000000, 128 * 1024), board.Memory["sram"]);
        Assert.Equal(("flash", "sram", "8K", "512"),
            (board.Setting("link.code"), board.Setting("link.data"), board.Setting("link.stack"), board.Setting("link.vectorAlign")));
        Assert.Equal(("86", "4"), (board.Setting("vectors"), board.Setting("nvicPriorityBits")));
        // the events past the NVIC's 86: the runtime's handlers call their methods
        Assert.Equal(("86", "87", "88"),
            (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"), board.Setting("interrupts.uart.irq")));
        Assert.Equal(96UL * 1024, board.HeapSize);
        Assert.True(board.HasConsole && board.HasCapability("consoleInput") && board.HasCapability("clock"));
        Assert.True(board.HasCapability("pullDown") && board.HasCapability("i2c") && board.HasCapability("spi"));
        Assert.Equal(("1", "10", "16", "true"),
            (board.Capabilities["uart"], board.Capabilities["adc"], board.Capabilities["pwm"], board.Capabilities["adcTemperature"]));
        Assert.Equal("[0,1,2,3,4,5,6,7,16,17]", board.Settings["pinFunctions"]!["adc"]!.ToJsonString());
        Assert.Equal("[8,9,10,11,0,1,2,3,6,7,16,17,22,23,24,25]", board.Settings["pinFunctions"]!["pwm"]!.ToJsonString());
        Assert.Equal("""{"sda":[23],"scl":[22]}""", board.Settings["i2c"]!["buses"]!.AsArray().Single()!.ToJsonString());
        Assert.Equal("""{"sck":[5],"tx":[7],"rx":[6]}""", board.Settings["spi"]!["buses"]!.AsArray().Single()!.ToJsonString());
        Assert.Equal(("[5861,400000]", "[375000,48000000]", "[1,48000000]", "[1465,6000000]"),
            (board.Settings["i2c"]!["frequency"]!.ToJsonString(), board.Settings["spi"]!["frequency"]!.ToJsonString(),
                board.Settings["pwm"]!["frequency"]!.ToJsonString(), board.Settings["uart"]!["baud"]!.ToJsonString()));
        // from the board: no image (the .elf is the program), ChipSharp's own ST-LINK client (stlink) through SWD, probe-rs its
        // fallback; the LED on PC13, KEY on PA0; not PB11
        // (the package has none), PC14 and PC15 (the 32.768 kHz crystal's)
        Assert.Null(board.Image);
        Assert.Equal(("stlink", "STM32F411CE"), (board.Flasher, board.Setting("probeRs.chip")));   // probe-rs: --flasher probe-rs
        Assert.Equal(new ProbeRsSettings("STM32F411CE"), ProbeRsSettings.Read(board));
        Assert.Equal("96000000", board.Setting("clockHz"));
        Assert.Equal(("45", "0"), (board.Pins["LED"], board.Pins["KEY"]));
        var pins = board.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToList();
        Assert.All((int[])[13, 14, 27, 46, 47, 112, 113], pin => Assert.DoesNotContain(pin, pins));
        Assert.Contains(45, pins);
        Assert.Contains(0, pins);
        Assert.True(board.IsComplete);
    }

    [Fact]
    public void Clang_gets_the_Cortex_M4_with_its_FPU_and_the_linker_script_puts_the_vector_table_first_in_flash()
    {
        var board = Targets.Load("blackpill-f411");
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-mcpu=cortex-m4", "-mfpu=fpv4-sp-d16", "-mfloat-abi=hard"], settings.ProcessorFlags(ClangDriver.Clang));
        Assert.Equal(FloatHardware.Single, ArmV7MRuntime.FloatHardwareOf(board));

        var script = LinkerScript.Write(board, settings);

        Assert.Contains("flash (rx) : ORIGIN = 0x8000000, LENGTH = 0x80000", script);
        // the stack's 8 KB at the SRAM's end
        Assert.Contains("stack (rw) : ORIGIN = 0x2001e000, LENGTH = 0x2000", script);
        Assert.Contains(".vectors : ALIGN(0x200)", script);
        Assert.Contains("} > sram AT > flash", script);
    }

    [Fact]
    public void The_target_files_facts_are_the_chips_description()
    {
        var target = Targets.Load("stm32f411ce");
        var chip = ChipFiles.Read("stm32f411ce");

        Assert.Equal(Path.Combine(ChipFiles.Folder, "stm32f411ce.json"), ChipCatalog.FindFile(target, ChipFiles.Folder));
        Assert.Equal(("stm32f411ce", "cortex-m4"), (chip.Name, chip.Cpu));
        ChipMemory Region(string name) => chip.Memory.Single(m => m.Name == name);
        Assert.Equal(target.Memory["flash"], new MemoryRegion(Region("flash").Origin, Region("flash").Size));
        Assert.Equal(target.Memory["sram"], new MemoryRegion(Region("sram").Origin, Region("sram").Size));

        // the vector table's 86 interrupts, RM0383 Table 37's 57 of them: the SVD's 34 and the description's 23
        Assert.Equal(86, int.Parse(target.Setting("vectors")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(86UL, chip.Constants.Single(c => c.Name == "STM32F411_VECTORS").Value);
        Assert.Equal(57, chip.Interrupts.Select(i => i.Number).Distinct().Count());
        Assert.Equal(85, chip.Interrupts.Max(i => i.Number));
        // the interrupts the runtime takes
        int Irq(string name) => chip.Interrupts.First(i => i.Name == name).Number;
        Assert.Equal((50, 37, 6, 23, 40), (Irq("TIM5"), Irq("USART1"), Irq("EXTI0"), Irq("EXTI9_5"), Irq("EXTI15_10")));

        // the pins: port * 16 + bit, the names the target's "pinNames" has, the functions its tables use
        var names = target.Settings["pinNames"]!.AsArray().Select(n => (string)n!).ToList();
        Assert.All(chip.Pins, pin => Assert.Equal(pin.Name, names[pin.Number]));
        Assert.Equal(36, chip.Pins.Count);
        Assert.DoesNotContain(chip.Pins, pin => pin.Name == "PB11");
        int PinOf(string function) => chip.Pins.Single(p => p.Functions.Contains(function)).Number;
        IEnumerable<int> PinsOf(string function) => chip.Pins.Where(p => p.Functions.Contains(function)).Select(p => p.Number);
        Assert.Contains(9, PinsOf("USART1_TX"));
        Assert.Contains(10, PinsOf("USART1_RX"));
        Assert.Contains(23, PinsOf("I2C1_SDA"));
        Assert.Contains(22, PinsOf("I2C1_SCL"));
        Assert.Equal((5, 7, 6), (PinsOf("SPI1_SCK").First(), PinsOf("SPI1_MOSI").First(), PinsOf("SPI1_MISO").First()));
        Assert.Equal(target.Settings["pinFunctions"]!["adc"]!.AsArray().Select(n => (int)n!),
            Enumerable.Range(0, 10).Select(n => PinOf($"ADC1_IN{n}")));
        Assert.Equal(target.Settings["pinFunctions"]!["pwm"]!.AsArray().Select(n => (int)n!),
            ((string[])["TIM1_CH1", "TIM1_CH2", "TIM1_CH3", "TIM1_CH4", "TIM2_CH1_ETR", "TIM2_CH2", "TIM2_CH3", "TIM2_CH4",
                "TIM3_CH1", "TIM3_CH2", "TIM3_CH3", "TIM3_CH4", "TIM4_CH1", "TIM4_CH2", "TIM4_CH3", "TIM4_CH4"])
                .Select(function => PinsOf(function).First()));
        // the debug port's and the crystal's pins are left to them
        var usable = target.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToHashSet();
        Assert.Equal([13, 14, 112, 113], chip.Pins.Select(p => p.Number).Where(n => !usable.Contains(n)).Order());
        Assert.Equal(16, target.Settings["pinEvent"]!["lines"]!.AsArray().Count);
    }

    [Fact]
    public void The_runtimes_usable_pins_are_the_targets_and_its_clock_constants_the_descriptions()
    {
        var files = new Stm32f411Runtime().Startup(Targets.Load("blackpill-f411")).Files;
        var header = files.Single(f => f.FileName == Stm32f411Runtime.ChipHeaderFileName).Content;
        var mask = Convert.ToUInt64(Regex.Match(header, @"#define STM32_USABLE_PINS 0x([0-9a-f]+)ull").Groups[1].Value, 16);
        var usable = Targets.Load("stm32f411ce").Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!);
        Assert.Equal(usable.Aggregate(0UL, (all, pin) => all | 1UL << pin), mask);

        var chip = ChipFiles.Read("stm32f411ce");
        ulong Constant(string name) => chip.Constants.Single(c => c.Name == name).Value;
        Assert.Contains($"#define STM32_HCLK_HZ {Constant("STM32F411_HCLK_HZ")}u", header);
        Assert.Contains($"#define STM32_PCLK1_HZ {Constant("STM32F411_PCLK1_HZ")}u", header);
        Assert.Contains($"#define STM32_PCLK2_HZ {Constant("STM32F411_PCLK2_HZ")}u", header);
        Assert.Contains($"#define STM32_TIMER_HZ {Constant("STM32F411_TIMER_HZ")}u", header);
        // the PLL: 25 MHz / 25 * 192 / 2
        Assert.Equal(Constant("STM32F411_HCLK_HZ"),
            Constant("STM32F411_HSE_HZ") / Constant("STM32F411_PLLM") * Constant("STM32F411_PLLN") / 2);
        Assert.Equal(48_000_000UL,
            Constant("STM32F411_HSE_HZ") / Constant("STM32F411_PLLM") * Constant("STM32F411_PLLN") / Constant("STM32F411_PLLQ"));
    }

    [PicoFact]
    public void A_program_links_with_the_vector_table_at_the_flashs_start_and_the_variables_in_SRAM()
    {
        var program = Stm32f411Build.Build(Stm32f103LinkTests.Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(40, elf.Machine); // EM_ARM
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, elf.Entry | 1);

        // the vector table: 16 + 86 words at 0x08000000, the stack's top, the reset handler (Thumb: bit 0 set), SysTick's
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal((Stm32f411Build.FlashStart, 4u * 102), (vectors.Address, vectors.Size));
        var words = Words(elf, Stm32f411Build.FlashStart, 102);
        Assert.Equal(elf.Symbols["__chipsharp_stack_top"], words[0]);
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, words[1]);
        Assert.Equal(elf.Symbols["chipsharp_isr_systick"] | 1, words[15]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq50"] | 1, words[16 + 50]); // TIM5: the alarm
        Assert.Equal(0u, words[7]);
        Assert.All(words.Skip(16), word => Assert.True((word & 1) == 1 && word > Stm32f411Build.FlashStart));

        // the code and .data's starting values in flash; .data, .bss and the stack in SRAM
        var text = Assert.Single(elf.Sections, s => s.Name == ".text");
        Assert.True(text.Address >= vectors.Address + vectors.Size);
        Assert.InRange(elf.Symbols["__chipsharp_data_load"], text.Address + text.Size, Stm32f411Build.FlashEnd);
        Assert.Equal(Stm32f411Build.SramStart, elf.Symbols["__chipsharp_data_start"]);
        Assert.Equal(Stm32f411Build.SramEnd, elf.Symbols["__chipsharp_stack_top"]);
        Assert.Contains("chipsharp_chip_init", elf.Symbols.Keys);
        Assert.Contains("armv7m_systick_start", elf.Symbols.Keys);
        Assert.Contains(LlvmCodeGenerator.EntrySymbol, elf.Symbols.Keys);

        // floats in the FPU, doubles and the 64-bit division in the RTABI's helpers
        Assert.All((string[])["__aeabi_ldivmod", "__aeabi_ddiv"], helper => Assert.Contains(helper, elf.Symbols.Keys));
        Assert.All((string[])["__aeabi_fdiv", "__aeabi_idiv", "__aeabi_uidiv"],
            helper => Assert.DoesNotContain(helper, elf.Symbols.Keys));
    }

    [PicoFact]
    public void Chipsharp_build_writes_the_elf_with_the_registered_runtimes()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Stm32f103LinkTests.Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "blackpill-f411",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
        });

        Assert.Equal(Path.Combine(_scratch, "out", "Computes.elf"), result.OutputPath);
        var elf = ElfFile.Read(result.OutputPath);
        Assert.Equal(Stm32f411Build.FlashStart, elf.Sections.Single(s => s.Name == ".vectors").Address);
        Assert.Equal("flash", result.Memory.Code!.Region);
    }

    [PicoFact]
    public void The_code_is_ARMv7E_M_with_the_FPU_on_at_reset_and_the_start_up_sets_the_regulator_clock_flash_and_TIM5()
    {
        var program = Stm32f411Build.Build(Stm32f103LinkTests.Computes, "Computes", _scratch);

        // the build attributes: ARMv7E-M, Thumb-2, the FPU's registers for floats (the hard-float ABI)
        var attributes = Stm32f103Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        Assert.Matches(@"TagName: CPU_arch\s+Description: ARM v7E-M", attributes);
        Assert.Matches(@"TagName: ABI_VFP_args\s+Description: AAPCS VFP", attributes);

        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        Assert.Matches(@"\tudiv\t", code);
        Assert.Matches(@"\tv(div|mul|add|sub)\.f32\t", code);

        // the reset handler: CPACR (0xE000ED88) CP10 and CP11 on, ISB, then the start
        var reset = Stm32f103Build.Function(code, "chipsharp_reset");
        Assert.Contains("0xed88", reset);
        Assert.Contains("isb", reset);
        Assert.Contains("<chipsharp_start>", reset);

        // the chip's first steps: RCC (0x40023800), PWR (0x40007000), FLASH_ACR (0x40023c00), DBGMCU_CR (0xe0042004),
        // TIM5 (0x40000c00); five waits: HSERDY, PLLRDY, VOSRDY, the flash's LATENCY, SWS
        var init = Stm32f103Build.Function(code, "chipsharp_chip_init");
        Assert.Contains("0x4002", init);
        Assert.Contains("0xe004", init);
        Assert.Contains("<armv7m_systick_start>", init);
        Assert.Equal(5, LoopBack().Count(init));
    }

    [Fact]
    public void The_runtime_refuses_a_clock_other_than_its_96_MHz_and_a_vector_table_aligned_too_little()
    {
        Directory.CreateDirectory(_scratch);
        var fast = Stm32f411Build.With(_scratch, "fast-pill", """{ "clockHz": 100000000 }""");
        var crowded = Stm32f411Build.With(_scratch, "crowded-pill", """{ "link": { "vectorAlign": 256 } }""");

        Assert.Equal("Target 'fast-pill': 'clockHz' is \"100000000\"; the stm32f411 runtime runs the CPU at 96000000 (the " +
            "PLL from a 25 MHz crystal).", Assert.Throws<ChipSharpException>(() => new Stm32f411Runtime().Startup(fast)).Message);
        Assert.Equal("Target 'crowded-pill': 'link.vectorAlign' is 256; the vector table of 102 entries (the core's 16 and " +
            "its 86 interrupts) needs 512: VTOR takes a table aligned to its size rounded up to a power of two (ARMv7-M ARM " +
            "B3.2.5).", Assert.Throws<ChipSharpException>(() => new ArmV7MRuntime().InterruptEntry(crowded)).Message);
    }

    [Fact]
    public void The_registered_runtimes_and_the_flasher_are_the_boards()
    {
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), Targets.Load("blackpill-f411"),
            "Program", Path.GetTempPath()));

        Assert.IsType<Stm32f411Runtime>(registry.Get<IArchRuntime>("stm32f411"));
        Assert.IsType<ArmV7MRuntime>(registry.Get<IArchRuntime>("armv7m"));
        Assert.IsType<ProbeRsFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("probe-rs"));
        Assert.Equal(["download", "--chip", "STM32F411CE", "--verify", "--non-interactive", "--disable-progressbars", "Blink.elf"],
            ProbeRsFlasher.DownloadArguments(ProbeRsSettings.Read(Targets.Load("blackpill-f411")), "Blink.elf"));

        // the runtime's files: the base's, the chip's headers from its description, its own
        var files = new Stm32f411Runtime().Startup(Targets.Load("blackpill-f411")).Files.Select(f => f.FileName).ToList();
        Assert.Contains(ArmV7MRuntime.ConfigFileName, files);
        Assert.Contains(ArmV7MRuntime.ConsoleFailuresFileName, files);
        Assert.Contains(Stm32f411Runtime.RegistersFileName, files);
        Assert.Contains(Stm32f411Runtime.UsartFileName, files);
        Assert.Contains("#define CHIPSHARP_ARMV7M_TIMER_EVENT chipsharp_isr_irq86\n",
            ArmV7MRuntime.ConfigHeader(Targets.Load("blackpill-f411")));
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

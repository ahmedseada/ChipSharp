using System.Buffers.Binary;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Stm32f103;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Stm32f103;

/// <summary>
/// The STM32F103C8 and the Blue Pill up to a linked .elf: the target files (armv7m, stm32f103c8, bluepill) and what the
/// clang toolchain makes of them (thumbv7m, the Cortex-M3, soft float; the linker script), the chip's facts against its
/// description (ST's SVD and chips/stm32f103c8.json), and the .elf of a program: the vector table at the flash's start
/// (the stack's top, the reset handler, the core's exceptions, the chip's 43 interrupts), the code and .data's starting
/// values in the 64 KB of flash, the variables, the heap and the stack in the 20 KB of SRAM, Thumb-2 code that divides
/// with UDIV and SDIV, and the chip's first steps (the clock from the crystal at 72 MHz, SWD on, SysTick, TIM4).
/// </summary>
public sealed partial class Stm32f103LinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A program that only computes: a loop over a table, products, quotients and remainders of ints and longs, a double;
    /// from a volatile seed, so that LLVM cannot work it all out first.
    /// </summary>
    internal const string Computes = """
        static class Program
        {
            static volatile int seed = 7;
            static long total;
            static int[] table = { 3, 1, 4, 1, 5, 9, 2, 6 };

            static int Main()
            {
                int product = seed;
                for (int i = 0; i < table.Length; i++)
                {
                    total += (long)table[i] * (1000000007L + seed) / (i + seed);
                    product = product * (table[i] + seed) + (int)(total % (i + seed));
                }

                double half = total / (2.0 + seed);
                float third = (float)half / (3.0f + seed);
                return (int)(total % 97) + product / seed + product % (seed + 1) + (half > 1 ? 1 : 0) + (third > 1 ? 1 : 0);
            }
        }
        """;

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("bluepill");

        Assert.Equal(["bluepill", "stm32f103c8", "armv7m"], board.InheritanceChain);
        // from armv7m
        Assert.Equal(("llvm", "clang", "thumbv7m-none-eabi", 4), (board.Backend, board.Toolchain, board.Triple, board.PointerSize));
        Assert.Equal(Endianness.Little, board.Endian);
        Assert.Equal(("none", "soft"), (board.Setting("mfpu"), board.Setting("mfloatAbi")));
        Assert.True(board.HasCapability("hwMultiply") && board.HasCapability("hwDivide") && board.HasCapability("stackCheck"));
        Assert.False(board.HasCapability("fpu"));
        Assert.False(board.HasCapability("unalignedAccess"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // from stm32f103c8
        Assert.Equal(("stm32f103", "cortex-m3"), (board.Runtime, board.Cpu));
        Assert.Equal(new MemoryRegion(0x08000000, 64 * 1024), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x20000000, 20 * 1024), board.Memory["sram"]);
        Assert.Equal(("flash", "sram", "4K", "256"),
            (board.Setting("link.code"), board.Setting("link.data"), board.Setting("link.stack"), board.Setting("link.vectorAlign")));
        Assert.Equal(("43", "4"), (board.Setting("vectors"), board.Setting("nvicPriorityBits")));
        // the events past the NVIC's 43: the runtime's handlers call their methods
        Assert.Equal(("43", "44", "45"),
            (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"), board.Setting("interrupts.uart.irq")));
        Assert.Equal(12UL * 1024, board.HeapSize);
        Assert.True(board.HasConsole && board.HasCapability("consoleInput") && board.HasCapability("clock"));
        Assert.True(board.HasCapability("pullDown") && board.HasCapability("i2c") && board.HasCapability("spi"));
        Assert.Equal(("1", "10", "12", "true"),
            (board.Capabilities["uart"], board.Capabilities["adc"], board.Capabilities["pwm"], board.Capabilities["adcTemperature"]));
        Assert.Equal("[0,1,2,3,4,5,6,7,16,17]", board.Settings["pinFunctions"]!["adc"]!.ToJsonString());
        Assert.Equal("[8,9,10,11,0,1,2,3,6,7,16,17]", board.Settings["pinFunctions"]!["pwm"]!.ToJsonString());
        Assert.Equal("""{"sda":[23],"scl":[22]}""", board.Settings["i2c"]!["buses"]!.AsArray().Single()!.ToJsonString());
        Assert.Equal("""{"sck":[5],"tx":[7],"rx":[6]}""", board.Settings["spi"]!["buses"]!.AsArray().Single()!.ToJsonString());
        Assert.Equal(("[4396,400000]", "[281250,18000000]", "[1,36000000]", "[1099,4500000]"),
            (board.Settings["i2c"]!["frequency"]!.ToJsonString(), board.Settings["spi"]!["frequency"]!.ToJsonString(),
                board.Settings["pwm"]!["frequency"]!.ToJsonString(), board.Settings["uart"]!["baud"]!.ToJsonString()));
        // from the board: no image (the .elf is the program), ChipSharp's own ST-LINK client (stlink) through SWD, probe-rs its
        // fallback; the LED on PC13; not PC14 and PC15
        Assert.Null(board.Image);
        Assert.Equal(("stlink", "STM32F103C8"), (board.Flasher, board.Setting("probeRs.chip")));   // probe-rs: --flasher probe-rs
        Assert.Equal("72000000", board.Setting("clockHz"));
        Assert.Equal("45", board.Pins["LED"]);
        var pins = board.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToList();
        Assert.DoesNotContain(13, pins);
        Assert.DoesNotContain(14, pins);
        Assert.DoesNotContain(46, pins);
        Assert.Contains(45, pins);
        Assert.True(board.IsComplete);

        // the architecture alone: what every ARMv7-M chip starts from
        var armv7m = Targets.Load("armv7m");
        Assert.Equal(("armv7m", "thumbv7m-none-eabi", "cortex-m3", "128"),
            (armv7m.Runtime, armv7m.Triple, armv7m.Cpu, armv7m.Setting("link.vectorAlign")));
        Assert.Contains("-ffp-contract=off", armv7m.Settings["clang"]!["flags"]!.AsArray().Select(f => (string)f!));
        Assert.Null(armv7m.Setting("vectors"));
    }

    [Fact]
    public void Clang_gets_the_Cortex_M3_soft_float_and_the_linker_script_puts_the_vector_table_first_in_flash()
    {
        var board = Targets.Load("bluepill");
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-mcpu=cortex-m3", "-mfpu=none", "-mfloat-abi=soft"], settings.ProcessorFlags(ClangDriver.Clang));

        var script = LinkerScript.Write(board, settings);

        Assert.Contains("flash (rx) : ORIGIN = 0x8000000, LENGTH = 0x10000", script);
        // the heap's 12 KB below the stack's 4 KB at the SRAM's end
        Assert.Contains("stack (rw) : ORIGIN = 0x20004000, LENGTH = 0x1000", script);
        Assert.Contains(".vectors : ALIGN(0x100)", script);
        Assert.Contains("} > sram AT > flash", script);
        Assert.Contains("__chipsharp_stack_top = ORIGIN(stack) + LENGTH(stack);", script);
    }

    [Fact]
    public void The_target_files_facts_are_the_chips_description()
    {
        var target = Targets.Load("stm32f103c8");
        var chip = ChipFiles.Read("stm32f103c8");

        Assert.Equal(Path.Combine(ChipFiles.Folder, "stm32f103c8.json"), ChipCatalog.FindFile(target, ChipFiles.Folder));
        Assert.Equal(("stm32f103c8", "cortex-m3"), (chip.Name, chip.Cpu));
        ChipMemory Region(string name) => chip.Memory.Single(m => m.Name == name);
        Assert.Equal(target.Memory["flash"], new MemoryRegion(Region("flash").Origin, Region("flash").Size));
        Assert.Equal(target.Memory["sram"], new MemoryRegion(Region("sram").Origin, Region("sram").Size));

        // the vector table's 43 interrupts are the SVD's medium-density ones, 0 (WWDG) to 42 (USBWakeup); the SVD has the
        // high-density chips' too, past them
        Assert.Equal(43, int.Parse(target.Setting("vectors")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(43UL, chip.Constants.Single(c => c.Name == "STM32F103_VECTORS").Value);
        Assert.Equal(42, chip.Interrupts.Single(i => i.Name == "USB_FS_WKUP").Number);
        Assert.Equal(43, chip.Interrupts.Single(i => i.Name == "TIM8_BRK_TIM12").Number);
        // the interrupts the runtime takes
        Assert.Equal((30, 37, 6, 23, 40), (chip.Interrupts.Single(i => i.Name == "TIM4").Number,
            chip.Interrupts.Single(i => i.Name == "USART1").Number, chip.Interrupts.Single(i => i.Name == "EXTI0").Number,
            chip.Interrupts.Single(i => i.Name == "EXTI9_5").Number, chip.Interrupts.Single(i => i.Name == "EXTI15_10").Number));

        // the pins: port * 16 + bit, the names the target's "pinNames" has, the functions its tables use
        var names = target.Settings["pinNames"]!.AsArray().Select(n => (string)n!).ToList();
        Assert.All(chip.Pins, pin => Assert.Equal(pin.Name, names[pin.Number]));
        Assert.Equal(37, chip.Pins.Count);
        int PinOf(string function) => chip.Pins.Single(p => p.Functions.Contains(function)).Number;
        Assert.Equal((9, 10), (PinOf("USART1_TX"), PinOf("USART1_RX")));
        Assert.Equal((23, 22), (PinOf("I2C1_SDA"), PinOf("I2C1_SCL")));
        Assert.Equal((5, 7, 6), (PinOf("SPI1_SCK"), PinOf("SPI1_MOSI"), PinOf("SPI1_MISO")));
        Assert.Equal(target.Settings["pinFunctions"]!["adc"]!.AsArray().Select(n => (int)n!),
            Enumerable.Range(0, 10).Select(n => PinOf($"ADC12_IN{n}")));
        Assert.Equal(target.Settings["pinFunctions"]!["pwm"]!.AsArray().Select(n => (int)n!),
            ((string[])["TIM1_CH1", "TIM1_CH2", "TIM1_CH3", "TIM1_CH4", "TIM2_CH1_ETR", "TIM2_CH2", "TIM2_CH3", "TIM2_CH4",
                "TIM3_CH1", "TIM3_CH2", "TIM3_CH3", "TIM3_CH4"]).Select(PinOf));
        // the debug port's and the crystal's pins are left to them
        var usable = target.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToHashSet();
        Assert.Equal([13, 14, 48, 49], chip.Pins.Select(p => p.Number).Where(n => !usable.Contains(n)).Order());
        Assert.Equal(16, target.Settings["pinEvent"]!["lines"]!.AsArray().Count);
    }

    [PicoFact]
    public void A_program_links_with_the_vector_table_at_the_flashs_start_and_the_variables_in_SRAM()
    {
        var program = Stm32f103Build.Build(Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(40, elf.Machine); // EM_ARM
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, elf.Entry | 1);

        // the vector table: 16 + 43 words at 0x08000000, the stack's top, the reset handler (Thumb: bit 0 set), SysTick's
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal((Stm32f103Build.FlashStart, 4u * 59), (vectors.Address, vectors.Size));
        var words = Words(elf, Stm32f103Build.FlashStart, 59);
        Assert.Equal(elf.Symbols["__chipsharp_stack_top"], words[0]);
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, words[1]);
        Assert.Equal(elf.Symbols["chipsharp_isr_systick"] | 1, words[15]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq30"] | 1, words[16 + 30]); // TIM4: the alarm
        Assert.Equal(0u, words[7]);
        Assert.All(words.Skip(16), word => Assert.True((word & 1) == 1 && word > Stm32f103Build.FlashStart));

        // the code, constants and .data's starting values in flash; .data, .bss and the stack in SRAM
        var text = Assert.Single(elf.Sections, s => s.Name == ".text");
        Assert.True(text.Address >= vectors.Address + vectors.Size);
        Assert.InRange(elf.Symbols["__chipsharp_data_load"], text.Address + text.Size, Stm32f103Build.FlashEnd);
        Assert.Equal(Stm32f103Build.SramStart, elf.Symbols["__chipsharp_data_start"]);
        Assert.Equal(Stm32f103Build.SramEnd, elf.Symbols["__chipsharp_stack_top"]);
        Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
            Assert.InRange(segment.PhysicalAddress + (uint)segment.Data.Length, Stm32f103Build.FlashStart, Stm32f103Build.FlashEnd));

        // the chip's first steps and the base's are in
        Assert.Contains("chipsharp_chip_init", elf.Symbols.Keys);
        Assert.Contains("armv7m_systick_start", elf.Symbols.Keys);
        Assert.Contains(LlvmCodeGenerator.EntrySymbol, elf.Symbols.Keys);

        // what the Cortex-M3 has no instruction for: the 64-bit division (the RTABI's), compiler-rt's float and double;
        // and not what it has: no 32-bit division helper, no 64-bit multiply or shift helper
        Assert.All((string[])["__aeabi_ldivmod", "__aeabi_ddiv", "__aeabi_fdiv", "__aeabi_d2f"],
            helper => Assert.Contains(helper, elf.Symbols.Keys));
        Assert.All((string[])["__aeabi_idiv", "__aeabi_uidiv", "__aeabi_lmul", "__aeabi_llsl"],
            helper => Assert.DoesNotContain(helper, elf.Symbols.Keys));
    }

    [PicoFact]
    public void Chipsharp_build_writes_the_elf_with_the_registered_runtimes()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "bluepill",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
        });

        // no image format: the linked program itself, which probe-rs writes (it says its own addresses)
        Assert.Equal(Path.Combine(_scratch, "out", "Computes.elf"), result.OutputPath);
        var elf = ElfFile.Read(result.OutputPath);
        Assert.Equal(Stm32f103Build.FlashStart, elf.Sections.Single(s => s.Name == ".vectors").Address);
        Assert.Equal("flash", result.Memory.Code!.Region);
    }

    [PicoFact]
    public void The_code_is_Thumb_2_for_the_Cortex_M3_and_the_start_up_sets_the_clock_SWD_SysTick_and_TIM4()
    {
        var program = Stm32f103Build.Build(Computes, "Computes", _scratch);

        // the build attributes: ARMv7-M, Thumb-2, no FPU, the AAPCS's base (soft-float) variant
        var attributes = Stm32f103Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        Assert.Matches(@"TagName: CPU_arch\s+Description: ARM v7\b", attributes);
        Assert.Matches(@"TagName: CPU_arch_profile\s+Description: Microcontroller", attributes);
        Assert.DoesNotMatch(@"TagName: FP_arch\s+Description: VFP", attributes);

        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        Assert.Matches(@"\tudiv\t", code);
        Assert.Matches(@"\tsdiv\t", code);
        Assert.DoesNotMatch(@"\tv(add|mul|div|ldr|str|mov)\.f", code); // no FPU: no VFP instruction anywhere

        // the reset handler: no FPU to turn on on the M3, straight to the start
        var reset = Stm32f103Build.Function(code, "chipsharp_reset");
        Assert.Contains("<chipsharp_start>", reset);
        Assert.DoesNotContain("0xed88", reset);

        // the start: VTOR (0xE000ED08) at the table, the priorities (the NVIC's IPR, 0xE000E400) at 0xF0, then the chip's
        var start = Stm32f103Build.Function(code, "chipsharp_start");
        Assert.Contains("0xed08", start);
        Assert.Contains("0xe400", start);
        Assert.Contains("0xf0", start);
        Assert.Contains("<chipsharp_chip_init>", start);
        Assert.Contains("<chipsharp_halt>", start);

        // the chip's first steps: RCC (0x40021000), FLASH_ACR (0x40022000), AFIO_MAPR (0x40010004), DBGMCU_CR
        // (0xE0042004), TIM4 (0x40000800); three waits: HSERDY, PLLRDY, SWS
        var init = Stm32f103Build.Function(code, "chipsharp_chip_init");
        Assert.Contains("0x4002", init);
        Assert.Contains("0xe004", init);
        Assert.Contains("<armv7m_systick_start>", init);
        Assert.Equal(3, LoopBack().Count(init));
    }

    [Fact]
    public void The_runtime_refuses_a_clock_other_than_its_72_MHz_and_a_vector_table_aligned_too_little()
    {
        Directory.CreateDirectory(_scratch);
        var slow = Stm32f103Build.With(_scratch, "slow-pill", """{ "clockHz": 8000000 }""");
        var crowded = Stm32f103Build.With(_scratch, "crowded-pill", """{ "link": { "vectorAlign": 128 } }""");

        Assert.Equal("Target 'slow-pill': 'clockHz' is \"8000000\"; the stm32f103 runtime runs the CPU at 72000000 (the " +
            "PLL, 9 times an 8 MHz crystal).", Assert.Throws<ChipSharpException>(() => new Stm32f103Runtime().Startup(slow)).Message);
        Assert.Equal("Target 'crowded-pill': 'link.vectorAlign' is 128; the vector table of 59 entries (the core's 16 and its " +
            "43 interrupts) needs 256: VTOR takes a table aligned to its size rounded up to a power of two (ARMv7-M ARM " +
            "B3.2.5).", Assert.Throws<ChipSharpException>(() => new ArmV7MRuntime().InterruptEntry(crowded)).Message);
    }

    [Fact]
    public void The_registered_runtimes_and_the_flasher_are_the_boards()
    {
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), Targets.Load("bluepill"), "Program",
            Path.GetTempPath()));

        Assert.IsType<Stm32f103Runtime>(registry.Get<IArchRuntime>("stm32f103"));
        Assert.IsType<ArmV7MRuntime>(registry.Get<IArchRuntime>("armv7m"));
        Assert.IsType<ChipSharp.Flasher.ProbeRs.ProbeRsFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("probe-rs"));

        // the runtime's files: the base's, the chip's headers from its description, its own
        var files = new Stm32f103Runtime().Startup(Targets.Load("bluepill")).Files.Select(f => f.FileName).ToList();
        Assert.Contains(ArmV7MRuntime.ConfigFileName, files);
        Assert.Contains(ArmV7MRuntime.ConsoleFailuresFileName, files);
        Assert.Contains(Stm32f103Runtime.RegistersFileName, files);
        Assert.Contains(Stm32f103Runtime.UsartFileName, files);
        Assert.DoesNotContain("armv6m_helpers.c", files);
        Assert.DoesNotContain("armv6m_divmod.S", files);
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

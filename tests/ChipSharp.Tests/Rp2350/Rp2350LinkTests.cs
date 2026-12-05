using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV6M;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The RP2350 (its Arm cores) and the Waveshare RP2350-Zero up to a linked .elf and its .uf2: the target files (armv7m,
/// rp2350, rp2350-zero) and what the clang toolchain makes of them (thumbv8m.main, the Cortex-M33, its single-precision
/// FPU with the hard-float ABI; the linker script), the runtime's hand-written registers and interrupts against Raspberry
/// Pi's SVD, and the image: the vector table at the start of flash with the IMAGE_DEF the bootrom looks for right after
/// it, in the first 4 KB, the UF2 blocks of the RP2350's Arm Secure family, and the chip's first steps (the clocks at
/// 150 MHz, TIMER0's ticks, the time on TIMER0 rather than SysTick, the stack's limit).
/// </summary>
public sealed partial class Rp2350LinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>The program that only computes (the Blue Pill's: ints, longs, a double and a float).</summary>
    private const string Computes = Stm32f103LinkTests.Computes;

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("rp2350-zero");

        Assert.Equal(["rp2350-zero", "rp2350", "armv7m"], board.InheritanceChain);
        // from armv7m, and the chip's ARMv8-M Mainline core over it
        Assert.Equal(("llvm", "clang", "thumbv8m.main-none-eabihf", 4), (board.Backend, board.Toolchain, board.Triple,
            board.PointerSize));
        Assert.Equal(("rp2350", "cortex-m33", "fpv5-sp-d16", "hard"),
            (board.Runtime, board.Cpu, board.Setting("mfpu"), board.Setting("mfloatAbi")));
        Assert.Equal(FloatHardware.Single, ArmV7MRuntime.FloatHardwareOf(board));
        Assert.True(board.HasCapability("hwMultiply") && board.HasCapability("hwDivide") && board.HasCapability("stackCheck"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // the memory: XIP flash (the board's 4 MB), SRAM0-9 as one region of 520 KB
        Assert.Equal(new MemoryRegion(0x10000000, 4 * 1024 * 1024), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x20000000, 520 * 1024), board.Memory["ram"]);
        Assert.Equal(("flash", "ram", "8K", "512"),
            (board.Setting("link.code"), board.Setting("link.data"), board.Setting("link.stack"), board.Setting("link.vectorAlign")));
        Assert.Equal(("52", "4"), (board.Setting("vectors"), board.Setting("nvicPriorityBits")));
        // the events past the NVIC's 52: the runtime's handlers call their methods
        Assert.Equal(("52", "53", "54"),
            (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"), board.Setting("interrupts.uart.irq")));
        Assert.Equal(480UL * 1024, board.HeapSize);
        Assert.True(board.HasConsole && board.HasCapability("consoleInput") && board.HasCapability("clock"));
        Assert.True(board.HasCapability("pullDown") && board.HasCapability("i2c") && board.HasCapability("spi"));
        Assert.Equal(("2", "4", "16", "true"),
            (board.Capabilities["uart"], board.Capabilities["adc"], board.Capabilities["pwm"], board.Capabilities["adcTemperature"]));
        Assert.Equal("[26,27,28,29]", board.Settings["pinFunctions"]!["adc"]!.ToJsonString());
        Assert.Equal(("[2000,1000000]", "[2400,75000000]", "[9,75000000]", "[144,9375000]"),
            (board.Settings["i2c"]!["frequency"]!.ToJsonString(), board.Settings["spi"]!["frequency"]!.ToJsonString(),
                board.Settings["pwm"]!["frequency"]!.ToJsonString(), board.Settings["uart"]!["baud"]!.ToJsonString()));
        // the image and the flasher: a UF2 of the Arm Secure family, copied to the bootrom's drive RP2350
        Assert.Equal(("uf2", "0xe48bff59", "uf2-copy", "RP2350"),
            (board.Image, board.Setting("uf2FamilyId"), board.Flasher, board.Setting("uf2Drive")));
        // from the board: the clock, the WS2812 on GPIO 16 (no plain LED)
        Assert.Equal("150000000", board.Setting("clockHz"));
        Assert.Equal("16", board.Pins["WS2812"]);
        Assert.False(board.Pins.ContainsKey("LED"));
        Assert.True(board.IsComplete);
    }

    [Fact]
    public void Clang_gets_the_Cortex_M33_with_its_FPU_and_the_linker_script_puts_the_vector_table_first_in_flash()
    {
        var board = Targets.Load("rp2350-zero");
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-mcpu=cortex-m33", "-mfpu=fpv5-sp-d16", "-mfloat-abi=hard"], settings.ProcessorFlags(ClangDriver.Clang));

        var script = LinkerScript.Write(board, settings);

        Assert.Contains("flash (rx) : ORIGIN = 0x10000000, LENGTH = 0x400000", script);
        // the heap's 480 KB below the stack's 8 KB at the SRAM's end: SRAM8 and SRAM9, the scratch banks
        Assert.Contains("stack (rw) : ORIGIN = 0x20080000, LENGTH = 0x2000", script);
        Assert.Contains(".vectors : ALIGN(0x200)", script);
        Assert.Contains("} > ram AT > flash", script);
        Assert.DoesNotContain(".boot2", script);
    }

    [PicoFact]
    public void A_program_links_with_the_vector_table_at_the_images_start_and_the_IMAGE_DEF_right_after_it()
    {
        var program = Rp2350Build.Build(Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(40, elf.Machine); // EM_ARM
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, elf.Entry | 1);

        // the vector table: 16 + 52 words at 0x10000000, where the bootrom enters the image: the stack's top, the reset
        // handler (Thumb: bit 0 set), the runtime's interrupts (TIMER0_IRQ_0, IO_IRQ_BANK0, UART0_IRQ, UART1_IRQ)
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal(Rp2350Build.FlashStart, vectors.Address);
        var words = Rp2350Build.Words(elf, Rp2350Build.FlashStart, 68);
        Assert.Equal(Rp2350Build.SramEnd, words[0]);
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, words[1]);
        Assert.Equal(elf.Symbols["chipsharp_isr_hardfault"] | 1, words[3]); // the stack limit's handler
        Assert.Equal(elf.Symbols["chipsharp_isr_irq0"] | 1, words[16 + 0]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq21"] | 1, words[16 + 21]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq33"] | 1, words[16 + 33]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq34"] | 1, words[16 + 34]);
        Assert.All(words.Skip(16), word => Assert.True((word & 1) == 1 && word > Rp2350Build.FlashStart));

        // the IMAGE_DEF: right after the table, in the section .vectors too, inside the first 4 KB of flash, the
        // datasheet's minimum Arm one word for word
        var imageDef = elf.Symbols["chipsharp_rp2350_image_def"];
        Assert.Equal(Rp2350Build.FlashStart + 4u * 68, imageDef);
        Assert.Equal(4u * 68 + 20, vectors.Size);
        Assert.InRange(imageDef + 20, Rp2350Build.FlashStart, Rp2350Build.FlashStart + 4096);
        Assert.Equal(new uint[] { 0xffffded3, 0x10210142, 0x000001ff, 0x00000000, 0xab123579 }, Rp2350Build.Words(elf, imageDef, 5));
        Assert.Equal(Rp2350Runtime.ImageDef, Rp2350Build.Words(elf, imageDef, 5));

        // the code, constants and .data's starting values in flash; .data, .bss and the stack in SRAM
        Assert.Equal(Rp2350Build.SramStart, elf.Symbols["__chipsharp_data_start"]);
        Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
            Assert.InRange(segment.PhysicalAddress + (uint)segment.Data.Length, Rp2350Build.FlashStart, Rp2350Build.FlashEnd));

        // what the M33's single-precision FPU does not do: the doubles and the conversions between float and double, and
        // the 64-bit division (the RTABI's); not what it does: no float helper, no 32-bit division helper
        Assert.All((string[])["__aeabi_ldivmod", "__aeabi_ddiv", "__aeabi_d2f"],
            helper => Assert.Contains(helper, elf.Symbols.Keys));
        Assert.All((string[])["__aeabi_fdiv", "__aeabi_fmul", "__aeabi_idiv", "__aeabi_uidiv", "__aeabi_lmul"],
            helper => Assert.DoesNotContain(helper, elf.Symbols.Keys));
    }

    [PicoFact]
    public void Chipsharp_build_writes_a_uf2_of_the_RP2350s_Arm_Secure_family_that_starts_with_the_vector_table()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "rp2350-zero",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
        });

        Assert.Equal(Path.Combine(_scratch, "out", "Computes.uf2"), result.OutputPath);
        var uf2 = File.ReadAllBytes(result.OutputPath);
        var blocks = Enumerable.Range(0, uf2.Length / 512).Select(i => uf2.AsMemory(512 * i, 512)).ToList();
        Assert.Equal(0, uf2.Length % 512);
        uint Word(ReadOnlyMemory<byte> block, int at) => BinaryPrimitives.ReadUInt32LittleEndian(block.Span[at..]);
        Assert.All(blocks, block =>
        {
            Assert.Equal((Uf2ImageFormat.MagicStart0, Uf2ImageFormat.MagicStart1, Uf2ImageFormat.MagicEnd),
                (Word(block, 0), Word(block, 4), Word(block, 508)));
            Assert.Equal((Uf2ImageFormat.FamilyIdPresent, 0xe48bff59u), (Word(block, 8), Word(block, 28)));
            Assert.InRange(Word(block, 12), Rp2350Build.FlashStart, Rp2350Build.FlashEnd - 256);
        });

        // the first block: the vector table at 0x10000000; the second: the IMAGE_DEF at 0x10000110, 0x10 into it
        var (first, second) = (blocks[0], blocks[1]);
        Assert.Equal((Rp2350Build.FlashStart, Rp2350Build.FlashStart + 256), (Word(first, 12), Word(second, 12)));
        Assert.Equal(Rp2350Build.SramEnd, Word(first, 32));
        Assert.Equal(Rp2350Runtime.ImageDef, Enumerable.Range(0, 5).Select(i => Word(second, 32 + 0x10 + 4 * i)));
        Assert.Equal("flash", result.Memory.Code!.Region);
    }

    [PicoFact]
    public void The_code_is_ARMv8_M_Mainline_with_the_FPU_and_the_start_up_sets_the_clocks_TICKS_TIMER0_and_MSPLIM()
    {
        var program = Rp2350Build.Build(Computes, "Computes", _scratch);

        // the build attributes: ARMv8-M Mainline, the FPU's registers for floats (the hard-float ABI)
        var attributes = Stm32f103Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        Assert.Matches(@"TagName: CPU_arch\s+Description: ARM v8-M Mainline", attributes);
        Assert.Matches(@"TagName: ABI_VFP_args\s+Description: AAPCS VFP", attributes);

        // (llvm-objdump decodes the M33's FPU only when told the CPU)
        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", "--mcpu=cortex-m33", program.Elf);
        Assert.Matches(@"\tvdiv\.f32\t", code); // the float's division, in hardware
        Assert.Matches(@"\tudiv\t", code);

        // the reset handler turns the FPU on first (CPACR, 0xE000ED88), then the start (VTOR, the priorities, the chip's)
        var reset = Stm32f103Build.Function(code, "chipsharp_reset");
        Assert.Contains("0xed88", reset);
        Assert.Contains("<chipsharp_start>", reset);
        Assert.Contains("<chipsharp_chip_init>", Stm32f103Build.Function(code, "chipsharp_start"));

        // the chip's first steps: CLOCKS (0x40010000), XOSC (0x40048000), PLL_SYS (0x40050000), TICKS (0x40108000), RESETS
        // (0x40020000), TIMER0 (0x400b0000); MSPLIM, and interrupts on. No SysTick: the time is TIMER0's
        var init = Stm32f103Build.Function(code, "chipsharp_chip_init");
        Assert.DoesNotContain("<armv7m_systick_start>", init);
        Assert.DoesNotContain("<armv7m_systick_start>", code);
        Assert.Contains("msplim", init);
        Assert.Contains("cpsie", init);
        Assert.All((string[])["0x4001", "0x4004", "0x4005", "0x4010", "0x4002", "0x400b"],
            address => Assert.Contains(address, init, StringComparison.Ordinal));

        // the HardFault's handler: a stack past MSPLIM (CFSR's STKOF) is a stack overflow, anything else unhandled
        var hardfault = Stm32f103Build.Function(code, "chipsharp_isr_hardfault");
        Assert.Contains("0xed28", hardfault);
        Assert.Contains("<chipsharp_stack_overflow>", hardfault);
        Assert.Contains("<chipsharp_unhandled_exception>", hardfault);
    }

    [Fact]
    public void The_runtime_refuses_a_clock_other_than_its_150_MHz_and_links_the_IMAGE_DEF_after_the_vector_table()
    {
        Directory.CreateDirectory(_scratch);
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        File.WriteAllText(Path.Combine(targets, "board", "slow-zero.json"),
            """{ "name": "slow-zero", "inherits": "rp2350-zero", "clockHz": 125000000 }""");
        var slow = new TargetLoader(targets).Load("slow-zero");

        Assert.Equal("Target 'slow-zero': 'clockHz' is \"125000000\"; the rp2350 runtime runs the CPU at 150000000 (PLL_SYS, " +
            "125 times a 12 MHz crystal / 10).", Assert.Throws<ChipSharpException>(() => new Rp2350Runtime().Startup(slow)).Message);
        Assert.Equal([ArmV7MRuntime.VectorsFileName, Rp2350Runtime.ImageDefFileName],
            new Rp2350Runtime().InterruptEntry(Targets.Load("rp2350-zero")).Files.Select(f => f.FileName));
    }

    [Fact]
    public void The_registered_runtimes_and_the_flasher_are_the_boards()
    {
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(), Targets.Load("rp2350-zero"),
            "Program", Path.GetTempPath()));

        Assert.IsType<Rp2350Runtime>(registry.Get<IArchRuntime>("rp2350"));
        Assert.IsType<ArmV7MRuntime>(registry.Get<IArchRuntime>("armv7m"));
        Assert.IsType<ChipSharp.Flasher.Uf2Copy.Uf2CopyFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("uf2-copy"));
        // native only: the interpreter's live loader is not the RP2350's
        Assert.Null(DefaultComponents.LiveLoader("rp2350"));

        var files = new Rp2350Runtime().Startup(Targets.Load("rp2350-zero")).Files.Select(f => f.FileName).ToList();
        Assert.Contains(ArmV7MRuntime.ConfigFileName, files);
        Assert.Contains(ArmV7MRuntime.ConsoleFailuresFileName, files);
        Assert.Contains(Rp2350Runtime.ChipHeaderFileName, files);
        Assert.Contains(Rp2350Runtime.UartFileName, files);
        // the time is TIMER0's (rp2350_runtime.c's armv7m_microseconds): the base's SysTick time is left out
        Assert.Contains(ArmV7MRuntime.TimeFileName, files);
        Assert.DoesNotContain(ArmV7MRuntime.SysTickFileName, files);
        Assert.DoesNotContain("rp2040_boot2.S", files);
        Assert.DoesNotContain("armv6m_helpers.c", files);
    }

    [GeneratedRegex(@"^#define (?<name>[A-Z][A-Z0-9_]*) 0x(?<value>[0-9a-f]+)u\r?$", RegexOptions.Multiline)]
    private static partial Regex Address();

    /// <summary>
    /// The registers rp2350_chip.h defines by hand are Raspberry Pi's SVD's (pico-sdk 2.2.0's RP2350.svd), name and
    /// address; and its interrupts, and the target's 52 vectors, are the SVD's.
    /// </summary>
    [Fact]
    public void The_register_addresses_and_interrupts_the_runtime_defines_by_hand_are_the_SVDs()
    {
        var target = Targets.Load("rp2350-zero");
        var svdFile = Path.Combine(ChipFiles.Folder, "svd", "RP2350.svd");
        Assert.Equal(Path.GetFullPath(svdFile), Path.GetFullPath(ChipCatalog.FindFile(target, ChipFiles.Folder)!));
        var rp2350 = Svd.Read(svdFile);
        Assert.Equal(("RP2350", "Raspberry Pi"), (rp2350.Name, rp2350.Vendor));

        var header = File.ReadAllText(Path.Combine(Repository.Root, "src", "ChipSharp.Runtime.Rp2350", Rp2350Runtime.ChipHeaderFileName));
        var checkedNames = new List<string>();
        foreach (Match match in Address().Matches(header))
        {
            if (rp2350.Register(match.Groups["name"].Value) is { } register)
            {
                Assert.True(register.Address == ulong.Parse(match.Groups["value"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    $"{match.Value.Trim()}, but the SVD says 0x{register.Address:x}");
                checkedNames.Add(register.FullName);
            }
        }

        Assert.All((string[])["RESETS_RESET", "RESETS_RESET_DONE", "CLOCKS_CLK_SYS_CTRL", "CLOCKS_CLK_REF_DIV", "XOSC_CTRL",
                "PLL_SYS_CS", "PLL_USB_PRIM", "TICKS_TIMER0_CTRL", "TICKS_TIMER0_CYCLES", "TIMER0_ALARM0", "TIMER0_TIMERAWL",
                "TIMER0_INTR", "TIMER0_INTE", "IO_BANK0_GPIO0_CTRL", "IO_BANK0_INTR0", "IO_BANK0_PROC0_INTE0",
                "IO_BANK0_PROC0_INTS0", "PADS_BANK0_GPIO0", "SIO_GPIO_IN", "SIO_GPIO_OUT_SET", "SIO_GPIO_OE_CLR", "UART0_UARTDR",
                "UART1_UARTDR", "SPI0_SSPCR0", "SPI1_SSPCR0", "I2C0_IC_CON", "I2C1_IC_CON", "ADC_CS", "ADC_RESULT", "PWM_CH0_CSR"],
            name => Assert.Contains(name, checkedNames));
        Assert.True(checkedNames.Distinct().Count() >= 40, string.Join(", ", checkedNames.Distinct()));

        // the interrupts: the runtime's by number, the vector table's 52 the SVD's (TIMER0_IRQ_0 to SPARE_IRQ_5)
        int Irq(string name) => rp2350.Interrupts.Single(i => i.Name == name).Number;
        Assert.Equal((0, 21, 33, 34), (Irq("TIMER0_IRQ_0"), Irq("IO_IRQ_BANK0"), Irq("UART0_IRQ"), Irq("UART1_IRQ")));
        Assert.Equal(52, rp2350.Interrupts.Max(i => i.Number) + 1);
        Assert.Equal("52", target.Setting("vectors"));
        foreach (var (name, number) in new[] { ("TIMER0_IRQ_0", 0), ("IO_IRQ_BANK0", 21), ("UART0_IRQ", 33), ("UART1_IRQ", 34) })
        {
            Assert.Contains($"#define RP2350_IRQ_{name} {number}u", header, StringComparison.Ordinal);
        }
    }
}

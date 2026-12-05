using System.Buffers.Binary;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Chips;
using ChipSharp.Flasher.Uf2Copy;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Nrf52840;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Stm32f103;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Nrf52840;

/// <summary>
/// The nRF52840 and the nRF52840 SuperMini up to a linked .elf and its .uf2: the target files (armv7m, nrf52840,
/// nrf52840-supermini) and what the clang toolchain makes of them (thumbv7em, the Cortex-M4F, the hard-float ABI; the
/// linker script after the SoftDevice), the chip's facts against its description (Nordic's SVD and
/// chips/nrf52840.json), the .elf of a program (the vector table at 0x26000, nothing loaded below it, the variables after
/// the MBR's 8 bytes of RAM, the time on TIMER1 in place of SysTick), the chip's first steps (the FPU, Nordic's
/// workarounds, the crystal), every part of the hardware contract linked, the .uf2 the bootloader takes (family
/// 0xADA52840) and the flasher that copies it onto the NICENANO drive.
/// </summary>
public sealed partial class Nrf52840LinkTests : IDisposable
{
    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>A program that uses every part of the hardware the board has, so that each of the runtime's files links.</summary>
    private const string EveryPart = """
        using System;
        using ChipSharp.Hardware;

        static class Program
        {
            static volatile int events;

            static int Main()
            {
                Pin.Output(15);
                Pin.Input(22, Pull.Up);
                Pin.Input(24, Pull.Down);
                Pin.Write(15, true);
                Pin.Toggle(15);
                Pin.Low(11);
                Pin.Release(11);
                Pin.WatchFalling(22);
                Timing.EveryMilliseconds(100);
                Timing.DelayMicroseconds(50);
                Uart.Open(0, 6, 8, 115200);
                Uart.Watch(0);
                Uart.WriteByte(0, (byte)'A');
                Console.WriteLine("every part");
                I2c.Open(0, 17, 20, 400000);
                var read = new byte[2];
                I2c.WriteRead(0, 0x68, "\u0075"u8, read);
                Spi.Open(0, 45, 47, 43, 8000000, 0);
                Spi.Write(0, "spi"u8);
                Adc.Input(2);
                var reading = Adc.Read(2);
                var celsius = Adc.Temperature();
                Pwm.Output(38, 1000);
                Pwm.Duty(38, 0.25);
                Pwm.PulseMicroseconds(38, 100);
                Pwm.Stop(38);
                var pulse = Pin.PulseIn(22, true, 1000);
                return Console.Read() + reading + (int)celsius + pulse + events + Uart.ReadByte(0) + Uart.Available(0)
                    + (Pin.Read(22) ? 1 : 0);
            }

            [Interrupt(Event.Pin)]
            static void Pressed() => events++;

            [Interrupt(Event.Timer)]
            static void Ticked() => events++;

            [Interrupt(Event.Uart)]
            static void Received() => events++;
        }
        """;

    [Fact]
    public void The_board_gets_its_values_from_the_chip_and_the_architecture()
    {
        var board = Targets.Load("nrf52840-supermini");

        Assert.Equal(["nrf52840-supermini", "nrf52840", "armv7m"], board.InheritanceChain);
        // from armv7m, and the chip's core: the M4F with its FPU, the hard-float ABI
        Assert.Equal(("llvm", "clang", "thumbv7em-none-eabihf", 4), (board.Backend, board.Toolchain, board.Triple,
            board.PointerSize));
        Assert.Equal(("cortex-m4", "fpv4-sp-d16", "hard"), (board.Cpu, board.Setting("mfpu"), board.Setting("mfloatAbi")));
        Assert.True(board.HasCapability("fpu") && board.HasCapability("hwDivide") && board.HasCapability("stackCheck"));
        Assert.Equal("chipsharp_reset", board.Setting("link.entry"));
        // from nrf52840: after the SoftDevice, below the bootloader's application data; the RAM after the MBR's 8 bytes
        Assert.Equal("nrf52840", board.Runtime);
        Assert.Equal(new MemoryRegion(Nrf52840Build.FlashStart, Nrf52840Build.FlashEnd - Nrf52840Build.FlashStart),
            board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(Nrf52840Build.RamStart, Nrf52840Build.RamEnd - Nrf52840Build.RamStart),
            board.Memory["ram"]);
        Assert.Equal(("flash", "ram", "8K", "256"),
            (board.Setting("link.code"), board.Setting("link.data"), board.Setting("link.stack"), board.Setting("link.vectorAlign")));
        Assert.Equal(("48", "3"), (board.Setting("vectors"), board.Setting("nvicPriorityBits")));
        Assert.Equal(("48", "49", "50"),
            (board.Setting("interrupts.timer.irq"), board.Setting("interrupts.pin.irq"), board.Setting("interrupts.uart.irq")));
        Assert.Equal(224UL * 1024, board.HeapSize);
        Assert.True(board.HasConsole && board.HasCapability("consoleInput") && board.HasCapability("clock"));
        Assert.True(board.HasCapability("pullDown") && board.HasCapability("i2c") && board.HasCapability("spi"));
        Assert.Equal(("1", "8", "16", "true"),
            (board.Capabilities["uart"], board.Capabilities["adc"], board.Capabilities["pwm"], board.Capabilities["adcTemperature"]));
        Assert.Equal("[2,3,4,5,28,29,30,31]", board.Settings["pinFunctions"]!["adc"]!.ToJsonString());
        Assert.Equal(("[100000,400000]", "[125000,8000000]", "[4,5333333]", "[1200,1000000]"),
            (board.Settings["i2c"]!["frequency"]!.ToJsonString(), board.Settings["spi"]!["frequency"]!.ToJsonString(),
                board.Settings["pwm"]!["frequency"]!.ToJsonString(), board.Settings["uart"]!["baud"]!.ToJsonString()));
        // from the board: the .uf2 for Adafruit's bootloader, copied onto NICENANO; the LED on P0.15; the pins but the
        // crystal's (P0.00, P0.01) and the reset pin (P0.18), the NFC pads GPIOs
        Assert.Equal(("uf2", "0xADA52840", "uf2-copy", "NICENANO"),
            (board.Image, board.Setting("uf2FamilyId"), board.Flasher, board.Setting("uf2Drive")));
        Assert.StartsWith("double-tap the board's reset button", board.Setting("uf2Enter"));
        Assert.Equal("nRF52840_xxAA", board.Setting("probeRs.chip"));
        Assert.Equal("64000000", board.Setting("clockHz"));
        Assert.Equal("15", board.Pins["LED"]);
        var pins = board.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToList();
        Assert.Equal([0, 1, 18], Enumerable.Range(0, 48).Except(pins));
        foreach (var bus in (string[])["sda", "scl"])
        {
            Assert.Equal(pins, board.Settings["i2c"]!["buses"]![0]![bus]!.AsArray().Select(n => (int)n!));
        }

        Assert.True(board.IsComplete);

        // the chip alone, as it leaves the factory: the NFC pads are the antenna's, P0.18 a GPIO
        var chip = Targets.Load("nrf52840");
        var chipPins = chip.Settings["pinFunctions"]!["pin"]!.AsArray().Select(n => (int)n!).ToList();
        Assert.Equal([9, 10], Enumerable.Range(0, 48).Except(chipPins));
        Assert.Equal(["--gc-sections", "-z", "max-page-size=4"],
            chip.Settings["link"]!["flags"]!.AsArray().Select(f => (string)f!));
    }

    [Fact]
    public void Clang_gets_the_Cortex_M4F_hard_float_and_the_linker_script_puts_the_program_after_the_SoftDevice()
    {
        var board = Targets.Load("nrf52840-supermini");
        var settings = ChipSettings.Read(board);

        Assert.Equal(["-mcpu=cortex-m4", "-mfpu=fpv4-sp-d16", "-mfloat-abi=hard"], settings.ProcessorFlags(ClangDriver.Clang));

        var script = LinkerScript.Write(board, settings);

        Assert.Contains("flash (rx) : ORIGIN = 0x26000, LENGTH = 0xc4000", script);
        // the heap's 224 KB below the stack's 8 KB at the RAM's end
        Assert.Contains("stack (rw) : ORIGIN = 0x2003e000, LENGTH = 0x2000", script);
        Assert.Contains(".vectors : ALIGN(0x100)", script);
        Assert.Contains("} > ram AT > flash", script);
        Assert.Contains("__chipsharp_stack_top = ORIGIN(stack) + LENGTH(stack);", script);
    }

    [Fact]
    public void The_target_files_facts_are_the_chips_description()
    {
        var target = Targets.Load("nrf52840");
        var chip = ChipFiles.Read("nrf52840");

        Assert.Equal(Path.Combine(ChipFiles.Folder, "nrf52840.json"), ChipCatalog.FindFile(target, ChipFiles.Folder));
        Assert.Equal(("nrf52840", "cortex-m4", "Nordic Semiconductor"), (chip.Name, chip.Cpu, chip.Vendor));
        ChipMemory Region(string name) => chip.Memory.Single(m => m.Name == name);
        Assert.Equal((0x0UL, 1024UL * 1024), (Region("flash").Origin, Region("flash").Size));
        Assert.Equal((0x20000000UL, 256UL * 1024), (Region("ram").Origin, Region("ram").Size));
        // the target's regions are the chip's less what the MBR, the SoftDevice and the bootloader keep
        Assert.InRange(target.Memory["flash"].Origin, Region("flash").Origin, Region("flash").Origin + Region("flash").Size);
        Assert.Equal(Region("ram").Origin + Region("ram").Size, target.Memory["ram"].End);

        // the vector table's 48 interrupts are the SVD's, 0 (CLOCK_POWER) to 47 (SPIM3)
        Assert.Equal(48, int.Parse(target.Setting("vectors")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(48UL, chip.Constants.Single(c => c.Name == "NRF52840_VECTORS").Value);
        Assert.Equal(47, chip.Interrupts.Max(i => i.Number));
        Assert.Equal(3UL, chip.Constants.Single(c => c.Name == "NRF52840_PRIORITY_BITS").Value);
        // the interrupts the runtime takes
        int Irq(string name) => chip.Interrupts.Single(i => i.Name == name).Number;
        Assert.Equal((9, 6, 2, 35), (Irq("TIMER1"), Irq("GPIOTE"), Irq("UART0_UARTE0"), Irq("SPI2_SPIM2_SPIS2")));
        // the peripherals at the addresses the PS's instantiation table has
        ulong Base(string name) => chip.Peripherals.Single(p => p.Name == name).Base;
        Assert.Equal((0x40002000UL, 0x40003000UL, 0x40023000UL, 0x40009000UL),
            (Base("UARTE0"), Base("TWIM0"), Base("SPIM2"), Base("TIMER1")));
        Assert.Equal((0x4001C000UL, 0x40021000UL, 0x40022000UL, 0x4002D000UL),
            (Base("PWM0"), Base("PWM1"), Base("PWM2"), Base("PWM3")));
        Assert.Equal((0x50000000UL, 0x50000300UL), (Base("P0"), Base("P1")));

        // the pins: port * 32 + bit, the names the target's "pinNames" has, the SAADC's inputs its "adc" list
        var names = target.Settings["pinNames"]!.AsArray().Select(n => (string)n!).ToList();
        Assert.Equal(48, chip.Pins.Count);
        Assert.All(chip.Pins, pin => Assert.Equal(pin.Name, names[pin.Number]));
        Assert.All(chip.Pins, pin => Assert.Equal(pin.Number, (pin.Port == "P1" ? 32 : 0) + pin.Bit!.Value));
        int PinOf(string function) => chip.Pins.Single(p => p.Functions.Contains(function)).Number;
        Assert.Equal(target.Settings["pinFunctions"]!["adc"]!.AsArray().Select(n => (int)n!),
            Enumerable.Range(0, 8).Select(n => PinOf($"AIN{n}")));
        Assert.Equal((9, 10, 18, 0, 1), (PinOf("NFC1"), PinOf("NFC2"), PinOf("NRESET"), PinOf("XL1"), PinOf("XL2")));
    }

    [PicoFact]
    public void A_program_links_with_the_vector_table_at_0x26000_and_its_variables_after_the_MBRs_8_bytes()
    {
        var program = Nrf52840Build.Build(Stm32f103LinkTests.Computes, "Computes", _scratch);
        var elf = program.File;

        Assert.Equal(40, elf.Machine); // EM_ARM
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, elf.Entry | 1);

        // the vector table: 16 + 48 words at 0x26000, the stack's top, the reset handler (Thumb: bit 0 set), TIMER1's
        var vectors = Assert.Single(elf.Sections, s => s.Name == ".vectors");
        Assert.Equal((Nrf52840Build.FlashStart, 4u * 64), (vectors.Address, vectors.Size));
        var words = Words(elf, Nrf52840Build.FlashStart, 64);
        Assert.Equal(Nrf52840Build.RamEnd, words[0]);
        Assert.Equal(elf.Symbols["chipsharp_reset"] | 1, words[1]);
        Assert.Equal(elf.Symbols["chipsharp_isr_irq9"] | 1, words[16 + 9]); // TIMER1: the time and the alarm
        Assert.All(words.Skip(16), word => Assert.True((word & 1) == 1 && word > Nrf52840Build.FlashStart));

        // nothing loaded outside the program's flash (the MBR, the SoftDevice, the bootloader are not touched), not even
        // the ELF's headers (ld.lld's 4-byte pages); .data, .bss and the stack in RAM after the MBR's 8 bytes
        Assert.All(elf.Segments.Where(s => s.Data.Length > 0), segment =>
        {
            Assert.InRange(segment.PhysicalAddress, Nrf52840Build.FlashStart, Nrf52840Build.FlashEnd);
            Assert.InRange(segment.PhysicalAddress + (uint)segment.Data.Length, Nrf52840Build.FlashStart, Nrf52840Build.FlashEnd);
        });
        Assert.Equal(Nrf52840Build.RamStart, elf.Symbols["__chipsharp_data_start"]);
        Assert.Equal(Nrf52840Build.RamEnd, elf.Symbols["__chipsharp_stack_top"]);

        // the time is TIMER1's: the base's SysTick time is not in the program, the chip runtime's microseconds are
        Assert.Contains("armv7m_microseconds", elf.Symbols.Keys);
        Assert.DoesNotContain("armv7m_systick_start", elf.Symbols.Keys);
        Assert.Contains("chipsharp_chip_init", elf.Symbols.Keys);
        Assert.Contains(LlvmCodeGenerator.EntrySymbol, elf.Symbols.Keys);

        // the M4F: floats in the FPU, doubles (and the 64-bit division) compiler-rt's
        Assert.All((string[])["__aeabi_ldivmod", "__aeabi_ddiv"], helper => Assert.Contains(helper, elf.Symbols.Keys));
        Assert.All((string[])["__aeabi_fdiv", "__aeabi_idiv", "__aeabi_uidiv"],
            helper => Assert.DoesNotContain(helper, elf.Symbols.Keys));
    }

    [PicoFact]
    public void The_start_up_turns_the_FPU_on_applies_Nordics_workarounds_and_starts_the_crystal_and_TIMER1()
    {
        var program = Nrf52840Build.Build(Stm32f103LinkTests.Computes, "Computes", _scratch);

        var attributes = Stm32f103Build.Tool("llvm-readobj", "--arch-specific", program.Elf);
        Assert.Matches(@"TagName: CPU_arch\s+Description: ARM v7E-M", attributes);
        Assert.Matches(@"TagName: ABI_VFP_args\s+Description: AAPCS VFP", attributes);

        var code = Stm32f103Build.Tool("llvm-objdump", "-d", "--no-show-raw-insn", program.Elf);
        Assert.Matches(@"\tv(div|mul|add|sub)\.f32\t", code);

        // the reset handler: CPACR (0xE000ED88), CP10 and CP11 on, then DSB and ISB, before the start
        var reset = Stm32f103Build.Function(code, "chipsharp_reset");
        Assert.Contains("0xed88", reset);
        Assert.Contains("0xf00000", reset);
        Assert.Contains("<chipsharp_start>", reset);

        // the start: VTOR (0xE000ED08) at the table, the priorities (the NVIC's IPR, 0xE000E400) at 0xE0 (3 bits)
        var start = Stm32f103Build.Function(code, "chipsharp_start");
        Assert.Contains("0xed08", start);
        Assert.Contains("0xe400", start);
        Assert.Contains("0xe0", start);
        Assert.Contains("<chipsharp_chip_init>", start);

        // the chip's first steps: FICR's part (0x10000130) for the workarounds, the crystal's wait (EVENTS_HFCLKSTARTED,
        // a loop back), TIMER1 (0x40009000) started and its interrupt (IRQ 9) on
        var init = Stm32f103Build.Function(code, "chipsharp_chip_init");
        Assert.Contains("0x130", init);
        Assert.Contains("0x1000", init);
        Assert.Matches(@"movw\t\w+, #0x9[0-9a-f]{3}\n[^\n]*movt\t\w+, #0x4000", init);
        Assert.True(LoopBack().Count(init) >= 1, init);
    }

    [PicoFact]
    public void A_program_that_uses_every_part_of_the_hardware_links_with_the_runtimes_files()
    {
        var program = Nrf52840Build.Build(EveryPart, "EveryPart", _scratch);
        var symbols = program.File.Symbols;

        Assert.All(
            (string[])
            [
                "ChipSharp_Runtime_PinWatchFalling", "ChipSharp_Runtime_PinPulseIn", "ChipSharp_Runtime_UartOpen",
                "ChipSharp_Runtime_ConsoleRead", "ChipSharp_Runtime_I2cWrite", "ChipSharp_Runtime_I2cRead",
                "ChipSharp_Runtime_SpiWrite", "ChipSharp_Runtime_AdcRead", "ChipSharp_Runtime_AdcTemperature",
                "ChipSharp_Runtime_PwmDuty", "ChipSharp_Runtime_PwmPulse", "ChipSharp_Runtime_PwmStop",
                "chipsharp_isr_irq2", "chipsharp_isr_irq6", "chipsharp_isr_irq9", "chipsharp_isr_irq48",
                "chipsharp_isr_irq49", "chipsharp_isr_irq50",
            ],
            name => Assert.True(symbols.ContainsKey(name), $"{name} is not in the program"));
    }

    [PicoFact]
    public void Chipsharp_build_writes_a_uf2_of_family_0xADA52840_from_0x26000_up()
    {
        var dll = Path.Combine(_scratch, "Computes.dll");
        Directory.CreateDirectory(_scratch);
        File.WriteAllBytes(dll, CSharpCompiler.Compile(Stm32f103LinkTests.Computes, "Computes"));

        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = "nrf52840-supermini",
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(_scratch, "out"),
        });

        // the blocks Adafruit's bootloader writes: the family flag and id, 256 bytes each at a multiple of 256, all within
        // the program's flash, the first the vector table at 0x26000
        Assert.Equal(Path.Combine(_scratch, "out", "Computes.uf2"), result.OutputPath);
        var image = File.ReadAllBytes(result.OutputPath);
        Assert.Equal(0, image.Length % Uf2ImageFormat.BlockSize);
        var blocks = Enumerable.Range(0, image.Length / Uf2ImageFormat.BlockSize)
            .Select(i => image.AsSpan(i * Uf2ImageFormat.BlockSize, Uf2ImageFormat.BlockSize).ToArray()).ToList();
        uint Word(byte[] block, int at) => BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(at));
        Assert.All(blocks, block =>
        {
            Assert.Equal((Uf2ImageFormat.MagicStart0, Uf2ImageFormat.FamilyIdPresent, 256u, 0xADA52840u),
                (Word(block, 0), Word(block, 8), Word(block, 16), Word(block, 28)));
            Assert.Equal(0u, Word(block, 12) % 256);
            Assert.InRange(Word(block, 12), Nrf52840Build.FlashStart, Nrf52840Build.FlashEnd - 256);
        });
        Assert.Equal(Nrf52840Build.FlashStart, Word(blocks[0], 12));
        Assert.Equal(Nrf52840Build.RamEnd, Word(blocks[0], 32)); // the stack's top, the table's first word
        Assert.Equal("flash", result.Memory.Code!.Region);
    }

    [Fact]
    public void The_runtime_refuses_a_clock_other_than_its_64_MHz_and_builds_the_base_without_its_SysTick_time()
    {
        Directory.CreateDirectory(_scratch);
        var slow = With("slow-mini", """{ "clockHz": 16000000 }""");

        Assert.Equal("Target 'slow-mini': 'clockHz' is \"16000000\"; the nrf52840 runtime runs the CPU at 64000000, the " +
            "only clock it has.", Assert.Throws<ChipSharpException>(() => new Nrf52840Runtime().Startup(slow)).Message);

        var files = new Nrf52840Runtime().Startup(Targets.Load("nrf52840-supermini")).Files.Select(f => f.FileName).ToList();
        Assert.DoesNotContain(ArmV7MRuntime.SysTickFileName, files);
        Assert.Contains(ArmV7MRuntime.TimeFileName, files);
        Assert.Contains(ArmV7MRuntime.ConsoleFailuresFileName, files);
        Assert.Contains(Nrf52840Runtime.RegistersFileName, files);
        Assert.Contains(Nrf52840Runtime.UarteFileName, files);
        Assert.Contains("#define CHIPSHARP_ARMV7M_PRIORITY_BITS 3u\n",
            ArmV7MRuntime.ConfigHeader(Targets.Load("nrf52840-supermini")));
    }

    [Fact]
    public void The_registered_runtimes_image_and_flasher_are_the_boards()
    {
        var registry = DefaultComponents.CreateRegistry(new BuildContext(new BuildOptions(),
            Targets.Load("nrf52840-supermini"), "Program", Path.GetTempPath()));

        Assert.IsType<Nrf52840Runtime>(registry.Get<IArchRuntime>("nrf52840"));
        Assert.IsType<ArmV7MRuntime>(registry.Get<IArchRuntime>("armv7m"));
        Assert.IsType<Uf2ImageFormat>(registry.Get<IImageFormat>("uf2"));
        Assert.IsType<Uf2CopyFlasher>(DefaultComponents.CreateFlasherRegistry().Get<IFlasher>("uf2-copy"));
    }

    [Fact]
    public async Task Flashing_copies_the_uf2_onto_NICENANO_and_says_to_double_tap_reset_when_it_is_not_there()
    {
        var board = Targets.Load("nrf52840-supermini");
        var uf2 = Path.Combine(Folder("program"), "Blink.uf2");
        File.WriteAllBytes(uf2, new byte[1024]);

        var none = await Assert.ThrowsAsync<ChipSharpException>(() => new Uf2CopyFlasher(() => [new Uf2Drive(@"C:\",
            "Windows")]).FlashAsync(uf2, board, new FlashOptions(), null, CancellationToken.None));
        Assert.StartsWith("No drive named NICENANO was found: double-tap the board's reset button (RST to GND twice within " +
            "half a second), and its boot loader shows as a drive of that name; or give the drive with --port", none.Message);

        var notBoot = Folder("documents");
        var wrong = await Assert.ThrowsAsync<ChipSharpException>(() => new Uf2CopyFlasher(() => [])
            .FlashAsync(uf2, board, new FlashOptions(notBoot), null, CancellationToken.None));
        Assert.Equal($"'{notBoot}' is not a UF2 boot loader's drive (it has no INFO_UF2.TXT): give the board's (NICENANO), " +
            "which shows when you double-tap the board's reset button (RST to GND twice within half a second).",
            wrong.Message);

        var drive = Folder("nicenano");
        File.WriteAllText(Path.Combine(drive, Uf2CopyFlasher.InfoFile), "UF2 Bootloader 0.6.0\nModel: nice!nano\n");
        await new Uf2CopyFlasher(() => [new Uf2Drive(drive, "NICENANO")])
            .FlashAsync(uf2, board, new FlashOptions(), null, CancellationToken.None);
        Assert.Equal(File.ReadAllBytes(uf2), File.ReadAllBytes(Path.Combine(drive, "Blink.uf2")));
    }

    /// <summary>The SuperMini with the settings of <paramref name="changes"/>, in a folder of target files of its own.</summary>
    private TargetDescription With(string name, string changes)
    {
        var targets = Path.Combine(_scratch, "targets");
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "targets"), "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "targets"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        var settings = System.Text.Json.Nodes.JsonNode.Parse(changes)!.AsObject();
        settings["name"] = name;
        settings["inherits"] = "nrf52840-supermini";
        File.WriteAllText(Path.Combine(targets, "board", name + ".json"), settings.ToJsonString());
        return new TargetLoader(targets).Load(name);
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_scratch, name);
        Directory.CreateDirectory(path);
        return path;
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

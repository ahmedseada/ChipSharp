using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ChipSharp.Abstractions;
using ChipSharp.Backend.Llvm;
using ChipSharp.Build;
using ChipSharp.Frontend.Il;
using ChipSharp.Frontend.Lowering;
using ChipSharp.Image.Uf2;
using ChipSharp.Runtime.ArmV7M;
using ChipSharp.Runtime.Rp2350;
using ChipSharp.Targets;
using ChipSharp.Tests.Chips;
using ChipSharp.Tests.Pico;
using ChipSharp.Tests.Support;
using ChipSharp.Tests.Xtensa;
using ChipSharp.Toolchain.Clang;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ChipSharp.Tests.Rp2350;

/// <summary>
/// The heap in a PSRAM on the RP2350's QMI chip select 1, on the Pimoroni Pico Plus 2 (board "pico-plus2": an RP2350B,
/// 16 MB of flash, an 8 MB APS6404L with its CS on GPIO47): the board's settings (a "psram" region at 0x11000000 first in
/// "link.heap", then "sram", 8672 KB; no analog inputs, which are GPIO 40-47 on the B; no pin past 29), the layout they make,
/// the runtime's files (rp2350_psram.c and rp2350_psram.h, and the header that leaves armv7m_heap.c's chipsharp_heap_memory
/// out, only for a program with objects on such a board), the build's refusals, the registers by hand against the SVD,
/// and in rp2350js with tools/rp2350-sim's PSRAM model (psram.mjs: the window answers only once the bring-up is right):
/// 1 MB of arrays kept and 8 MB of garbage collected, the bring-up's settings, the fatal error without a PSRAM, Storage
/// keeping the PSRAM through its flash writes, and the model stopping the bring-ups and flash writes that leave a step out.
/// </summary>
public sealed class Rp2350PsramTests(ITestOutputHelper output) : IDisposable
{
    private const string Board = "pico-plus2";

    private static readonly TargetLoader Targets = new(Path.Combine(AppContext.BaseDirectory, "targets"));

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// 1 MB of arrays, more than the RP2350's whole SRAM, checked; then 8 MB more, each round of 2 MB garbage once checked,
    /// so that the collector makes room in the heap's 8672 KB (its marks take 271 KB of it); then the first megabyte
    /// checked again.
    /// </summary>
    private const string PsramProgram = """
        using System;

        var kept = Fill(0, 16);
        Console.WriteLine("wrong " + Wrong(kept, 0));
        Console.WriteLine("used " + GC.GetTotalMemory(false));
        var bad = 0;
        for (var round = 1; round <= 4; round++)
        {
            bad += Wrong(Fill(round, 32), round);
        }

        Console.WriteLine("rounds wrong " + bad);
        Console.WriteLine("after " + GC.GetTotalMemory(true));
        Console.WriteLine("kept wrong " + Wrong(kept, 0));

        // count arrays of 16384 ints (64 KB each), each element its own value
        static int[][] Fill(int seed, int count)
        {
            var arrays = new int[count][];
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

    /// <summary>What rp2350js's PSRAM model prints at the first access: window 1 as the bring-up sets it at 150 MHz.</summary>
    private const string Settings = "PSRAM: QPI, window 1 reads 0xeb and writes 0x38 on four lines, SCK 75.00 MHz (CLKDIV 2, " +
        "RXDELAY 2), CS1 low at most 7.25 us (MAX_SELECT 17) and high at least 20.0 ns (MIN_DESELECT 2), page break 1024, " +
        "cooldown 1, writable";

    [Fact]
    public void The_board_is_an_RP2350B_with_16_MB_of_flash_and_its_heap_in_8_MB_of_PSRAM_then_480_KB_of_SRAM()
    {
        var board = Targets.Load(Board);
        var zero = Targets.Load("rp2350-zero");

        Assert.Equal([Board, "rp2350", "armv7m"], board.InheritanceChain);
        Assert.Equal(new MemoryRegion(0x1000_0000, 16UL << 20), board.Memory["flash"]);
        Assert.Equal(new MemoryRegion(0x1100_0000, 8UL << 20), board.Memory["psram"]);
        Assert.Equal(new MemoryRegion(0x2000_0000, 480UL << 10), board.Memory["sram"]);
        // the variables' 32 KB and the stack's 8 KB at the end of SRAM, SRAM8 and SRAM9 the stack's as on the RP2350-Zero
        Assert.Equal(new MemoryRegion(0x2007_8000, 40UL << 10), board.Memory["ram"]);
        Assert.Equal(zero.Memory["ram"].End, board.Memory["ram"].End);
        Assert.Equal(board.Memory["sram"].End, board.Memory["ram"].Origin);
        Assert.Equal(["psram", "sram"], board.HeapRegions);
        Assert.Equal(8672UL << 10, board.HeapSize);
        Assert.True(Rp2350Runtime.HeapInPsram(board));
        Assert.False(Rp2350Runtime.HeapInPsram(zero));
        Assert.False(Rp2350Runtime.HeapInPsram(Targets.Load("weact-h743")));

        // the B's analog inputs are GPIO 40-47, which the runtime does not reach: none; no pin past the runtime's 29, so
        // never GPIO47, the PSRAM's chip select
        Assert.Equal(("0", "false"), (board.Capabilities["adc"], board.Capabilities["adcTemperature"]));
        Assert.Equal("[]", board.Settings["pinFunctions"]!["adc"]!.ToJsonString());
        foreach (var function in new[] { "pin", "pinEvent", "pwm", "pulseCounter", "uart0.tx", "uart1.rx" })
        {
            var pins = board.Settings["pinFunctions"]![function]!.AsArray().Select(pin => (int)pin!).ToList();
            Assert.True(pins.Count > 0 && pins.Max() <= 29, function);
        }

        // the board labels its pins by number: no "pinNames"; what it wires to them is in "pinUses", the refusals' reasons
        Assert.Null(board.Settings["pinNames"]);
        var uses = board.Settings["pinUses"]!.AsObject();
        Assert.StartsWith("the PSRAM's chip select", (string)uses["47"]!, StringComparison.Ordinal);
        Assert.StartsWith("the user switch", (string)uses["45"]!, StringComparison.Ordinal);
        Assert.StartsWith("the green user LED", (string)uses["25"]!, StringComparison.Ordinal);
        Assert.Equal(("25", "150000000", "Pico Plus 2"), (board.Pins["LED"], board.Setting("clockHz"), board.Setting("boardName")));
        Assert.Equal(("uf2", "0xe48bff59", "uf2-copy", "uart0"),
            (board.Image, board.Setting("uf2FamilyId"), board.Flasher, board.Setting("consolePort")));
        Assert.True(board.IsComplete);
    }

    /// <summary>
    /// chipsharp check refuses the PSRAM's chip select and the B's other pins, and Adc, saying what each pin is on the board
    /// (its file's "pinUses").
    /// </summary>
    [Fact]
    public void Check_refuses_GPIO47_the_Bs_pins_past_29_and_the_analog_inputs()
    {
        var analysis = ChipSharp.Frontend.Analysis.WholeProgramPass.Check(ChipSharp.Tests.Analysis.InterruptCheckTests.Load("""
            using ChipSharp.Hardware;

            class Program
            {
                static void Main()
                {
                    Pin.Output(47);
                    Pin.Input(45);
                    Pin.Output(25);
                    Adc.Read(26);
                }
            }
            """), Targets.Load(Board));

        var problems = analysis.Problems.Select(problem => problem.Line).ToList();
        Assert.Contains(problems, line => line.Contains("GPIO 47 cannot be a pin a program uses on the target 'pico-plus2'. " +
            "GPIO 47 is the PSRAM's chip select (the QMI's CS1, function 9): the runtime's, for the heap. A pin a program uses " +
            "can be GPIO 0 to 29.", StringComparison.Ordinal));
        Assert.Contains(problems, line => line.Contains("GPIO 45 cannot be a pin a program uses on the target 'pico-plus2'. " +
            "GPIO 45 is the user switch, the BOOT button", StringComparison.Ordinal));
        Assert.Contains(problems, line => line.Contains("Adc", StringComparison.Ordinal));
        Assert.DoesNotContain(problems, line => line.Contains("GPIO 25", StringComparison.Ordinal));
        Assert.Equal(3, problems.Count);
        output.WriteLine(string.Join("\n", problems));
    }

    /// <summary>
    /// The pins the board leaves programs but wires nothing to, or something to read (its file's "pinWarnings"): GPIO 23
    /// and 29 reach no pin of the board, GPIO 24 is the VBUS sense, which a program reads and need not be warned of.
    /// </summary>
    [Fact]
    public void Check_warns_of_GPIO_23_and_29_and_of_driving_the_VBUS_sense_but_not_of_reading_it()
    {
        var reading = ChipSharp.Tests.Analysis.PinUseCheckTests.Check(Targets.Load(Board), """
            Pin.Input(24);
            var powered = Pin.Read(24);
            Pin.Output(25);
            """);
        var other = ChipSharp.Tests.Analysis.PinUseCheckTests.Check(Targets.Load(Board), """
            Pin.Output(24);
            Pin.Output(23);
            Pwm.Output(29, 1000);
            """);

        Assert.True(reading.IsSupported && other.IsSupported, string.Join("\n", reading.Problems.Concat(other.Problems)));
        Assert.Empty(reading.Warnings);
        Assert.Equal(["GPIO 23", "GPIO 24", "GPIO 29"], other.WarningGroups.Select(group => group.Api).Order(StringComparer.Ordinal));
        Assert.Contains(other.WarningGroups, group => group.Line.EndsWith("GPIO 24 is the VBUS sense: it reads high while the " +
            "USB-C port has power, and an output on it drives against the divider from the port's 5 V.", StringComparison.Ordinal));
    }

    [Fact]
    public void The_heap_is_the_PSRAMs_window_then_SRAM_and_the_variables_and_the_stack_have_the_last_40_KB()
    {
        var board = Targets.Load(Board);
        var settings = ChipSettings.Read(board);

        var script = LinkerScript.Write(board, settings);

        Assert.Contains("flash (rx) : ORIGIN = 0x10000000, LENGTH = 0x1000000", script);
        Assert.Contains("ram (rwx) : ORIGIN = 0x20078000, LENGTH = 0x8000", script);
        Assert.Contains("heap (rw) : ORIGIN = 0x11000000, LENGTH = 0x800000", script);
        Assert.Contains("heap1 (rw) : ORIGIN = 0x20000000, LENGTH = 0x78000", script);
        Assert.Contains("stack (rw) : ORIGIN = 0x20080000, LENGTH = 0x2000", script);
        Assert.Contains("__chipsharp_stack_bottom = __chipsharp_bss_end;", script);
        // Storage's area runs to the end of the 16 MB, where chip select 1's window starts
        Assert.Contains("PROVIDE(__chipsharp_storage_end = 0x11000000);", script);
        Assert.Equal(["-DCHIPSHARP_HEAP_REGIONS=2", "-DCHIPSHARP_HEAP_MORE=__chipsharp_heap1_start,__chipsharp_heap1_end"],
            LinkerScript.HeapRegionsFlags(settings));
    }

    [Fact]
    public void Only_a_program_with_objects_on_a_board_whose_heap_is_in_PSRAM_has_the_PSRAMs_bring_up()
    {
        static List<string> Files(TargetDescription target) =>
            [.. new Rp2350Runtime().Startup(target).Files.Select(file => file.FileName)];

        var board = Targets.Load(Board);
        Assert.Contains(Rp2350Runtime.PsramFileName, Files(board));
        Assert.Contains(Rp2350Runtime.PsramHeaderFileName, Files(board));
        Assert.Contains(ArmV7MRuntime.HeapMemoryHeaderFileName, Files(board));
        Assert.Contains(ArmV7MRuntime.HeapChipFileName, Files(board));
        foreach (var other in new[] { board.WithoutHeap(), Targets.Load("rp2350-zero"), Targets.Load("rp2350-zero-usb") })
        {
            Assert.DoesNotContain(Rp2350Runtime.PsramFileName, Files(other));
            Assert.DoesNotContain(Rp2350Runtime.PsramHeaderFileName, Files(other));
            Assert.DoesNotContain(ArmV7MRuntime.HeapMemoryHeaderFileName, Files(other));
        }

        // armv7m_heap.c leaves its own out where the header is, and only there; the storage area's file keeps the PSRAM
        // only where its header is: so every other build's objects are as they were
        var heap = ArmV7MRuntime.Source(ArmV7MRuntime.HeapChipFileName).Content.ReplaceLineEndings("\n");
        Assert.Contains("#if !__has_include(\"armv7m_heap_memory.h\")\nvoid chipsharp_heap_memory(char **start, char **end)", heap);
        var storage = Rp2350Runtime.Source(Rp2350Runtime.StorageFileName).Content.ReplaceLineEndings("\n");
        Assert.Contains("#if __has_include(\"rp2350_psram.h\")\n", storage);
        Assert.Contains("#if defined(RP2350_STORAGE_PSRAM)\n    rp2350_psram_window window;\n    rp2350_psram_before_flash(&window);", storage);
        Assert.Contains("#if defined(RP2350_STORAGE_PSRAM)\n    rp2350_psram_after_flash(&window);", storage);
        Assert.Contains("void chipsharp_heap_memory(char **start, char **end)",
            Rp2350Runtime.Source(Rp2350Runtime.PsramFileName).Content);
    }

    [Fact]
    public void A_heap_in_the_XIP_space_anywhere_but_chip_select_1s_window_is_a_build_error()
    {
        const string Region = "\"psram\": { \"origin\": \"0x11000000\", \"size\": \"8M\" }";

        // the uncached mirror of the same window
        var uncached = Edited("uncached", Region, Region.Replace("0x11000000", "0x15000000", StringComparison.Ordinal));
        var error = Assert.Throws<ChipSharpException>(() => new Rp2350Runtime().Startup(uncached));
        Assert.Contains("'link.heap' is \"psram\", at 0x15000000", error.Message);
        Assert.Contains("the 16 MB the cache maps at 0x11000000", error.Message);
        // and so for a program without objects too: the board is wrong, whatever the program
        Assert.Throws<ChipSharpException>(() => new Rp2350Runtime().Startup(uncached.WithoutHeap()));

        // the flash's window, and more than chip select 1's 16 MB
        var flash = Edited("flash", Region, Region.Replace("0x11000000", "0x10800000", StringComparison.Ordinal));
        Assert.Throws<ChipSharpException>(() => new Rp2350Runtime().Startup(flash));
        var large = Edited("large", Region, Region.Replace("8M", "32M", StringComparison.Ordinal));
        Assert.Throws<ChipSharpException>(() => new Rp2350Runtime().Startup(large));
    }

    /// <summary>The registers rp2350_psram.h defines by hand are Raspberry Pi's SVD's, name and address, as rp2350_chip.h's are.</summary>
    [Fact]
    public void The_PSRAMs_registers_by_hand_are_the_SVDs()
    {
        var rp2350 = ChipSharp.Chips.Svd.Read(Path.Combine(ChipFiles.Folder, "svd", "RP2350.svd"));
        var header = Rp2350Runtime.Source(Rp2350Runtime.PsramHeaderFileName).Content;

        var defined = new List<string>();
        foreach (Match match in Regex.Matches(header, @"^#define (?<name>[A-Z][A-Z0-9_]*) 0x(?<value>[0-9a-f]+)u\r?$",
            RegexOptions.Multiline))
        {
            var name = match.Groups["name"].Value;
            if (name.StartsWith("XIP_MAINTENANCE", StringComparison.Ordinal))
            {
                continue; // an address of the cache's maintenance mirror, not a register
            }

            var register = rp2350.Register(name);
            Assert.True(register is not null, $"{name} is no register of the SVD");
            Assert.True(register!.Address == ulong.Parse(match.Groups["value"].Value, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture), $"{match.Value.Trim()}, but the SVD says 0x{register.Address:x}");
            defined.Add(name);
        }

        Assert.Equal(["QMI_DIRECT_CSR", "QMI_DIRECT_TX", "QMI_DIRECT_RX", "QMI_M1_TIMING", "QMI_M1_RFMT", "QMI_M1_RCMD",
            "QMI_M1_WFMT", "QMI_M1_WCMD", "IO_BANK0_GPIO47_CTRL", "PADS_BANK0_GPIO47", "XIP_CTRL_CTRL"], defined);
    }

    /// <summary>
    /// The program built as chipsharp build builds it: the heap's symbols at the window's ends and SRAM's, the bring-up in
    /// RAM (.data, copied there at start-up: no XIP access while the QMI is in direct mode) and chipsharp_heap_memory in
    /// flash, its messages in the image, the build's report; built for the RP2350-Zero, none of it.
    /// </summary>
    [PicoFact]
    public void A_program_with_objects_has_its_heap_in_the_PSRAM_and_the_bring_up_in_RAM()
    {
        var plus = Build(PsramProgram, "Psram", Board);
        var zero = Build(PsramProgram, "Psram", "rp2350-zero");

        var elf = ElfFile.Read(plus.Elf);
        Assert.Equal((0x1100_0000u, 0x1180_0000u), (elf.Symbols["__chipsharp_heap_start"], elf.Symbols["__chipsharp_heap_end"]));
        Assert.Equal((0x2000_0000u, 0x2007_8000u), (elf.Symbols["__chipsharp_heap1_start"], elf.Symbols["__chipsharp_heap1_end"]));
        Assert.InRange(elf.Symbols["bring_up"], elf.Symbols["__chipsharp_data_start"], elf.Symbols["__chipsharp_data_end"] - 1);
        Assert.InRange(elf.Symbols["chipsharp_heap_memory"], 0x1000_0000u, 0x10ff_ffffu);
        Assert.Contains("the PSRAM did not answer", Encoding.ASCII.GetString(File.ReadAllBytes(plus.Uf2)));
        Assert.DoesNotContain("the PSRAM did not answer", Encoding.ASCII.GetString(File.ReadAllBytes(zero.Uf2)));
        Assert.DoesNotContain("bring_up", ElfFile.Read(zero.Elf).Symbols.Keys);
        Assert.Equal(new RegionUse("psram", 0, 8UL << 20), plus.Memory.HeapRegion);
        Assert.EndsWith("heap 8192 KB in psram (8192 KB) + 480 KB in SRAM: 8672 KB in all", plus.Memory.Text);
        output.WriteLine(plus.Memory.Text);
    }

    /// <summary>
    /// In rp2350js with the board's PSRAM (--psram): the bring-up's settings as the model reads them, the megabyte and the
    /// four rounds after it as written, and the collector freeing the rounds' garbage, 9 MB in a heap of 8672 KB.
    /// </summary>
    [Rp2350SimulatorFact]
    [RunsLong]
    public async Task The_heap_in_8_MB_of_PSRAM_keeps_1_MB_of_arrays_and_collects_8_MB_of_garbage_in_rp2350js()
    {
        var program = Build(PsramProgram, "Psram", Board);

        var run = await Rp2350Simulator.RunAsync(program.Uf2, 3000, "--psram");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal([Settings], Lines(run, "PSRAM: "));
        var lines = Lines(run, "UART0: ").Select(line => line["UART0: ".Length..]).ToList();
        Assert.True(lines.Count == 5, run.ToString());
        Assert.Equal("wrong 0", lines[0]);
        // the megabyte: more than SRAM's 480 KB, so in the PSRAM
        Assert.InRange(long.Parse(lines[1]["used ".Length..], CultureInfo.InvariantCulture), 1L << 20, (1L << 20) + 4096);
        Assert.Equal("rounds wrong 0", lines[2]);
        // the first megabyte alive, the rounds' garbage freed (the stack is read conservatively: a word left of the last
        // round may keep it alive)
        Assert.InRange(long.Parse(lines[3]["after ".Length..], CultureInfo.InvariantCulture), 1L << 20, (3L << 20) + 8192);
        Assert.Equal("kept wrong 0", lines[4]);
        Assert.Contains("the program has finished", run.Stopped, StringComparison.Ordinal);
        output.WriteLine(string.Join(" | ", lines));
    }

    /// <summary>Without a PSRAM (--no-psram: nothing answers on CS1) the bring-up stops the program, saying so.</summary>
    [Rp2350SimulatorFact]
    public async Task Without_its_PSRAM_the_program_stops_with_a_fatal_error_saying_the_PSRAM_did_not_answer()
    {
        var program = Build(PsramProgram, "Psram", Board);

        var run = await Rp2350Simulator.RunAsync(program.Uf2, 200, "--no-psram");

        Assert.True(run.ExitCode == 3, run.ToString());
        Assert.Equal("Fatal error. The heap is in the board's PSRAM, but the PSRAM did not answer: its ID read 0xffffff (an " +
            "APS6404L's is 0x0d, 0x5d, then its size). Is there one, its CS on GPIO47?\r\n", Encoding.UTF8.GetString(run.Uart0));
        Assert.Empty(Lines(run, "PSRAM: "));
    }

    /// <summary>
    /// Storage with the heap in the PSRAM: the program's bytes in objects in the PSRAM, written to the flash through the
    /// runtime's page in SRAM and read back into another; each flash write cleans the XIP cache first and keeps window 1,
    /// which the model checks (a flush with the PSRAM's writes in the cache, or window 1 left at the bootrom's 03h read,
    /// stops the run).
    /// </summary>
    [Rp2350SimulatorFact]
    public async Task Storage_writes_from_and_reads_into_arrays_in_the_PSRAM_and_the_PSRAM_stays_up()
    {
        var program = Build(StoragePsramProgram.Source, "StoragePsram", Board);

        var run = await Rp2350Simulator.RunAsync(program.Uf2, 500, "--psram");

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(StoragePsramProgram.Expected,
            string.Join("\n", Lines(run, "UART0: ").Select(line => line["UART0: ".Length..])));
        Assert.Equal([Settings], Lines(run, "PSRAM: "));
    }

    /// <summary>
    /// The model has teeth: the runtime built with a step of its own left out, the run stops where the chip would go
    /// wrong, saying why. A bring-up without QPI, or without WRITABLE_M1 (its check writes through the uncached window);
    /// flash writes that leave the PSRAM alone, as rp2350_storage.c is built for every other board (the bootrom's flush
    /// drops the PSRAM's writes the cache holds); ones that clean the cache but leave window 1 as the bootrom left it (the
    /// next object read is a 03h serial read of a PSRAM in QPI).
    /// </summary>
    [Rp2350SimulatorTheory]
    [InlineData("no QPI", "COMMAND(ENTER_QPI);", "the PSRAM is not in QPI mode")]
    [InlineData("not writable", "REG(XIP_CTRL_CTRL + ALIAS_SET) = XIP_CTRL_WRITABLE_M1;", "XIP_CTRL.WRITABLE_M1 is clear")]
    [InlineData("no clean", "#define RP2350_STORAGE_PSRAM 1", "the XIP cache was invalidated (by set/way")]
    [InlineData("no restore", "rp2350_psram_after_flash(&window);", "reads are not 0xEB on four lines")]
    public async Task A_runtime_that_leaves_a_step_out_is_stopped_by_the_PSRAM_model(string name, string step, string why)
    {
        var storage = name.StartsWith("no clean", StringComparison.Ordinal) || name.StartsWith("no restore", StringComparison.Ordinal);
        var uf2 = BuildWithout(storage ? StoragePsramProgram.Source : PsramProgram, name.Replace(' ', '-'), step);

        var run = await Rp2350Simulator.RunAsync(uf2, 500, "--psram");

        Assert.True(run.ExitCode == 3 && run.Stopped.Contains(why, StringComparison.Ordinal), run.ToString());
    }

    private static List<string> Lines(SimulatorRun run, string start) =>
    [
        .. run.Output.ReplaceLineEndings("\n").Split('\n')
            .Select(line => line.Length > 16 && line[0] == '[' ? line[16..] : "")
            .Where(line => line.StartsWith(start, StringComparison.Ordinal)),
    ];

    /// <summary>A program built as <c>chipsharp build</c> builds it: its .uf2, its .elf, the memory report.</summary>
    private sealed record PsramBuild(string Uf2, string Elf, MemoryReport Memory);

    private PsramBuild Build(string source, string name, string target)
    {
        var folder = Path.Combine(_scratch, name + "-" + target);
        Directory.CreateDirectory(folder);
        var dll = Path.Combine(folder, name + ".dll");
        File.WriteAllBytes(dll, CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name));
        var result = ChipSharpBuilder.Build(dll, new BuildOptions
        {
            Target = target,
            TargetsFolder = Path.Combine(AppContext.BaseDirectory, "targets"),
            OutputFolder = Path.Combine(folder, target),
            KeepIntermediates = true,
        });
        return new PsramBuild(result.OutputPath, Path.ChangeExtension(result.OutputPath, ".elf"), result.Memory);
    }

    /// <summary>
    /// <paramref name="source"/> built for the board as chipsharp build builds it (the runtime's files, and Storage's for a
    /// program that uses it), but with <paramref name="step"/>, a line of the RP2350 runtime's C, left out: the .uf2.
    /// </summary>
    private string BuildWithout(string source, string name, string step)
    {
        var folder = Path.Combine(_scratch, name);
        Directory.CreateDirectory(folder);
        var target = Targets.Load(Board);
        var assembly = CSharpCompiler.Compile([source], [PicoBuild.HardwareAssembly], name);
        var program = ChipSharp.Frontend.Analysis.WholeProgramPass.Analyze(IlAssembly.Load(assembly, name + ".dll"), target);
        var module = IlToTir.Lower(program);
        IArchRuntime runtime = new Rp2350Runtime();
        List<GeneratedFile> files =
        [
            .. new LlvmCodeGenerator().Generate(module, target).Files,
            .. runtime.Startup(target).Files,
            .. runtime.InterruptEntry(target).Files,
            .. runtime.Atomics(target).Files,
            .. StorageRuntime.Files(runtime, module, target),
        ];
        var edited = files.Count(file => file.Content.Contains(step, StringComparison.Ordinal));
        Assert.True(edited == 1, $"'{step}' is in {edited} of the runtime's files, not one");
        var binary = new ClangToolchain(new ClangToolchainOptions { OutputFolder = folder, ProgramName = name, UseCache = false })
            .Build(new GeneratedCode([.. files.Select(file => file with { Content = file.Content.Replace(step, "", StringComparison.Ordinal) })]),
                target);
        var uf2 = Path.Combine(folder, name + ".uf2");
        using (var stream = File.Create(uf2))
        {
            new Uf2ImageFormat().Package(binary, target, stream);
        }

        return uf2;
    }

    /// <summary>The targets, copied, with the board's file's <paramref name="from"/> made <paramref name="to"/>.</summary>
    private TargetDescription Edited(string name, string from, string to)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "targets");
        var targets = Path.Combine(_scratch, "targets-" + name);
        foreach (var file in Directory.GetFiles(source, "*.json", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(targets, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            var text = File.ReadAllText(file);
            if (Path.GetFileNameWithoutExtension(file) == Board)
            {
                Assert.Contains(from, text);
                text = text.Replace(from, to, StringComparison.Ordinal);
            }

            File.WriteAllText(copy, text);
        }

        return new TargetLoader(targets).Load(Board);
    }
}

/// <summary>Like <see cref="Rp2350SimulatorFactAttribute"/>, for a test that runs once per case.</summary>
[XunitTestCaseDiscoverer("ChipSharp.Tests.Support.OwnCollectionTheoryDiscoverer", "ChipSharp.Tests")]
public sealed class Rp2350SimulatorTheoryAttribute : TheoryAttribute
{
    public Rp2350SimulatorTheoryAttribute()
    {
        if (Rp2350Tools.MissingSimulator.Value is { } reason)
        {
            Skip = reason;
        }
    }
}

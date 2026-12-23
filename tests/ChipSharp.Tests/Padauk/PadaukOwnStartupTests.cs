using System.Text;
using ChipSharp.Abstractions;
using ChipSharp.Flasher.EasyPdkProg;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Runtime.Pdk14;
using ChipSharp.Simulators;
using ChipSharp.Simulators.Devices;
using ChipSharp.Simulators.Pdk14;
using ChipSharp.Targets;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Padauk;
using Xunit.Abstractions;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The Padauk runtime for the toolchain "padauk" (ChipSharp's own assembler and linker, which take no C): its files are
/// assembly only, in place of each C file (pdk14_startup.s, the defaults, the failures, padauk_chip_init.s and
/// padauk_start.inc), and the SDCC route's lists are as they were. On every Padauk board: every file assembles with the
/// own assembler; a program of the own route's shape links with the own linker (RESET within its 16 words, the start's
/// words those of the SDCC route's __sdcc_external_startup, easypdkprog's marker among them) and, in chipsim's core with
/// RAM full of garbage, clears it, sets its starting values and runs to stopsys; and in chipsim on the board's chip it
/// writes its console's text.
/// </summary>
public sealed class PadaukOwnStartupTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>
    /// The start of a program as the own code generator writes one: a field with a starting value (GSINIT, 1234), one
    /// without, one for a product; then its parts (<see cref="Ints"/>, <see cref="Product"/>, <see cref="Long"/>), and
    /// <see cref="End"/>.
    /// </summary>
    private const string Start = """
            .module Program
            .globl _chipsharp_entry

            .area DATA
        _Program_value::
            .ds 2
        _Program_zero::
            .ds 1
        _Program_product::
            .ds 2

            .area GSINIT
            mov a, #210
            mov _Program_value+0, a
            mov a, #4
            mov _Program_value+1, a

            .area CODE
        _chipsharp_entry::

        """;

    /// <summary>The fields with and without a starting value on the console: "1234\r\n0\r\n".</summary>
    private const string Ints = """
            .globl _ChipSharp_Runtime_WriteLineInt32
            .globl _ChipSharp_Runtime_WriteLineInt32_PARM_1
            .area CODE
            mov a, _Program_value+0
            mov _ChipSharp_Runtime_WriteLineInt32_PARM_1+0, a
            mov a, _Program_value+1
            mov _ChipSharp_Runtime_WriteLineInt32_PARM_1+1, a
            clear _ChipSharp_Runtime_WriteLineInt32_PARM_1+2
            clear _ChipSharp_Runtime_WriteLineInt32_PARM_1+3
            call _ChipSharp_Runtime_WriteLineInt32
            mov a, _Program_zero
            mov _ChipSharp_Runtime_WriteLineInt32_PARM_1+0, a
            clear _ChipSharp_Runtime_WriteLineInt32_PARM_1+1
            clear _ChipSharp_Runtime_WriteLineInt32_PARM_1+2
            clear _ChipSharp_Runtime_WriteLineInt32_PARM_1+3
            call _ChipSharp_Runtime_WriteLineInt32

        """;

    /// <summary>300 * 7 by __cs_mul16 (the helpers' cells: 24 bytes of RAM), into the product's field.</summary>
    private const string Product = """
            .globl __cs_x
            .globl __cs_y
            .globl __cs_mul16
            .area CODE
            mov a, #44
            mov __cs_x+0, a
            mov a, #1
            mov __cs_x+1, a
            mov a, #7
            mov __cs_y+0, a
            clear __cs_y+1
            call __cs_mul16
            mov a, __cs_x+0
            mov _Program_product+0, a
            mov a, __cs_x+1
            mov _Program_product+1, a

        """;

    /// <summary>The product on the console, after <see cref="Ints"/> and <see cref="Product"/>: "2100\r\n".</summary>
    private const string ProductOut = """
            .area CODE
            mov a, _Program_product+0
            mov _ChipSharp_Runtime_WriteLineInt32_PARM_1+0, a
            mov a, _Program_product+1
            mov _ChipSharp_Runtime_WriteLineInt32_PARM_1+1, a
            call _ChipSharp_Runtime_WriteLineInt32

        """;

    /// <summary>long.MinValue on the console (padauk_console_long.s: 16 bytes of RAM): "-9223372036854775808\r\n".</summary>
    private const string Long = """
            .globl _ChipSharp_Runtime_WriteLineInt64
            .globl _ChipSharp_Runtime_WriteLineInt64_PARM_1
            .area CODE
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+0
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+1
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+2
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+3
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+4
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+5
            clear _ChipSharp_Runtime_WriteLineInt64_PARM_1+6
            mov a, #0x80
            mov _ChipSharp_Runtime_WriteLineInt64_PARM_1+7, a
            call _ChipSharp_Runtime_WriteLineInt64

        """;

    /// <summary>The entry's return.</summary>
    private const string End = "    .area CODE\n    ret\n";

    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void For_the_toolchain_padauk_the_runtime_gives_assembly_only_and_for_sdcc_the_files_it_gave(string board)
    {
        var sdcc = PadaukBoards.Targets.Load(board);
        var own = Own(board);

        var ownFiles = Files(own);
        var sdccFiles = Files(sdcc);

        Assert.All(ownFiles, file => Assert.True(file.FileName.EndsWith(".s", StringComparison.Ordinal)
            || file.FileName.EndsWith(".inc", StringComparison.Ordinal), file.FileName));
        Assert.Equal(["pdk14_startup.s", "padauk_chip_init.s", "pdk14_interrupt.s"],
            ownFiles.Where(file => !file.Library && file.FileName.EndsWith(".s", StringComparison.Ordinal)).Select(file => file.FileName));
        Assert.Equal(Pdk14Runtime.ArgumentFailures.Select(failure => Path.ChangeExtension(Pdk14Runtime.FailureFileName(failure.Name), ".s")),
            ownFiles.Select(file => file.FileName).Where(name => name.StartsWith("pdk14_fail_", StringComparison.Ordinal)));
        Assert.Contains(ownFiles, file => file.FileName == PadaukRuntime.StartIncludeFileName);
        Assert.Subset(ownFiles.Select(file => file.FileName).ToHashSet(), PadaukRuntime.HelperFileNames.ToHashSet());
        // the SDCC route: its C start-ups linked whole as before, no assembly start-up and no helper
        Assert.Equal(["pdk14_startup.c", "padauk_startup.c", "pdk14_interrupt.s"],
            sdccFiles.Where(file => !file.Library && (file.FileName.EndsWith(".c", StringComparison.Ordinal)
                || file.FileName.EndsWith(".s", StringComparison.Ordinal))).Select(file => file.FileName));
        Assert.DoesNotContain(sdccFiles, file => file.FileName is "pdk14_startup.s" or "padauk_chip_init.s"
            || file.FileName.StartsWith("padauk_cs_", StringComparison.Ordinal) || file.FileName.EndsWith(".inc", StringComparison.Ordinal)
                && file.FileName == PadaukRuntime.StartIncludeFileName);
    }

    [Fact]
    public void A_failures_assembly_has_one_cell_for_its_parameters_as_large_as_the_largest()
    {
        var file = Pdk14Runtime.ArgumentFailureAssembly("ChipSharp_Runtime_MinMaxInt64", "chipsharp_i64 min, chipsharp_i64 max");
        var text = Pdk14Runtime.ArgumentFailureAssembly("chipsharp_fail", "const char *message").Content;

        Assert.Equal("pdk14_fail_MinMaxInt64.s", file.FileName);
        Assert.True(file.Library);
        Assert.Contains("    .area DATA\n_ChipSharp_Runtime_MinMaxInt64_PARM_1::\n_ChipSharp_Runtime_MinMaxInt64_PARM_2::\n    .ds 8\n",
            file.Content, StringComparison.Ordinal);
        Assert.Contains("_ChipSharp_Runtime_MinMaxInt64::\n    goto _chipsharp_halt_failure\n", file.Content, StringComparison.Ordinal);
        Assert.Contains("_chipsharp_fail_PARM_1::\n    .ds 2\n", text, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => Pdk14Runtime.ArgumentFailureAssembly("x", "double d"));
    }

    /// <summary>
    /// Every assembly file the own route gives the board, and the failures and defaults it may take from the library,
    /// assembles with the own assembler for the board's core; the program links with them (the linker holds RESET to its
    /// 16 words and refuses an undefined symbol); the start's words are the SDCC route's (the trim, CLKMD, easypdkprog's
    /// marker, the code options), then a ret; and in chipsim's core, with RAM full of 0xa5 at reset, the start clears
    /// RAM from byte 2 to its end, the program's starting value is set, its other field 0, and it ends in stopsys.
    /// </summary>
    [Theory]
    [MemberData(nameof(PadaukBoards.Boards), MemberType = typeof(PadaukBoards))]
    public void A_program_links_with_the_own_toolchain_and_its_start_clears_RAM_sets_the_values_and_stops(string board)
    {
        var target = Own(board);
        var core = PadaukToolchain.CoreOf(target);
        var files = Files(target);
        var assembler = new PdkAssembler(core, name => files.FirstOrDefault(file => file.FileName == name)?.Content);

        var objects = files.Where(file => file.FileName.EndsWith(".s", StringComparison.Ordinal))
            .Select(file => new PdkLinkInput(assembler.Assemble(file.FileName, file.Content), file.Library)).ToList();
        // the target's memory, as the toolchain links for it: "link.code" in words, "link.data", "link.stack"
        var words = (int)(target.Memory[target.Setting("link.code")!].Size / 2);
        var bytes = (int)target.Memory[target.Setting("link.data")!].Size;
        // a stack of 16 bytes, more than the 10 it takes (the start's 8, the helper's 2): with the target's 36 the PDK13's 64
        // bytes would not hold the helpers' 24 beside it (the own route's stack is the build's computed bound)
        var program = new PdkLinker(core).Link([new PdkLinkInput(assembler.Assemble("Program.s", Start + Product + End)), .. objects],
            new PdkLinkOptions { ProgramWords = words, RamBytes = bytes, StackBytes = 16 });

        // the start: from chipsharp_pdk14_reset_init to its ret, the SDCC route's words
        var start = program.Symbols["_chipsharp_pdk14_reset_init"].Address;
        Assert.Equal(StartWords(target, core), program.Image.Skip(start).Take(StartWords(target, core).Count).Select(word => word!.Value));
        Assert.Contains(program.Placements, placement => placement.Area == "RESET" && placement.Start == 0 && placement.Size <= 16);
        Assert.Equal(bytes, program.Symbols[PdkLinker.RamEndSymbol].Address);

        // in chipsim's core, RAM 0xa5 at reset
        var rom = Enumerable.Repeat(core.BlankWord, core.ProgramWords).ToArray();
        for (var i = 0; i < program.Image.Count; i++)
        {
            rom[i] = program.Image[i] ?? core.BlankWord;
        }

        if (PadaukRuntime.FactoryIhrcTrim(target) is { } trim)
        {
            rom[trim] = core.Encode(PdkOp.RetK, 0x80); // the factory's trim, a ret k, which the chip has and no image writes
        }

        var ram = Enumerable.Repeat((byte)0xa5, bytes).ToArray();
        var cpu = new Pdk14Cpu(rom, ram, new QuietIo(), core);
        for (var cycles = 0L; cpu.Sleep == Pdk14Sleep.None; cycles += cpu.Step())
        {
            Assert.True(cycles < 2_000_000, $"{board}: runs on at pc 0x{cpu.Pc:x3}");
        }

        var value = program.Symbols["_Program_value"].Address;
        var zero = program.Symbols["_Program_zero"].Address;
        var product = program.Symbols["_Program_product"].Address;
        Assert.Equal((210, 4, 0, 2100), (ram[value], ram[value + 1], ram[zero], ram[product] | ram[product + 1] << 8));
        Assert.Equal((byte)program.StackStart, cpu.StackStart);
        // every byte from 2 to the stack's start was cleared: none left 0xa5 (none is written 0xa5 after)
        Assert.DoesNotContain((byte)0xa5, ram[2..program.StackStart]);
        output.WriteLine($"{board}: {program.CodeEnd} words, RAM to {program.DataEnd}, stack from {program.StackStart}");
    }

    /// <summary>The program built with the toolchain "padauk" itself, as a build would, run in chipsim on the board's chip: its console's text.</summary>
    /// <remarks>On the PMS150C (64 bytes of RAM), ints only: the helpers' cells or a long would not fit beside the console.</remarks>
    [Theory]
    [InlineData("pms150c-bare")]
    [InlineData("pfs154-bare")]
    [InlineData("pfs173-bare-8mhz")]
    public void The_program_built_with_the_toolchain_padauk_writes_its_text_in_chipsim(string board)
    {
        var small = board.StartsWith("pms150c", StringComparison.Ordinal);
        var target = Own(board);
        var source = Start + Ints + (small ? "" : Product + ProductOut + Long) + End;
        var binary = new PadaukToolchain(new PadaukToolchainOptions { OutputFolder = Path.Combine(_scratch, board), ProgramName = "Program" })
            .Build(new GeneratedCode([new GeneratedFile("Program.s", source), .. new PadaukRuntime().Startup(target).Files,
                .. new PadaukRuntime().InterruptEntry(target).Files]), target);

        var run = Simulation.Run(new SimulationOptions
        {
            Chip = PadaukBoards.Chip(board), Image = binary.Path, Milliseconds = 200,
            Console = new PinConsoleOption("PA7", PadaukRuntime.ConsoleOf(target).Baud),
        });

        output.WriteLine(run.Output);
        Assert.True(run.ExitCode == 0 && run.Stopped.StartsWith("stopped: the program has finished", StringComparison.Ordinal),
            run.ToString());
        Assert.Equal("1234\r\n0\r\n" + (small ? "" : "2100\r\n-9223372036854775808\r\n"),
            Encoding.UTF8.GetString(run.SerialOf(PinConsole.Name)));
    }

    /// <summary>
    /// The start's words: the factory's trim (call its word, mov.io ihrcr, a) on a chip with one, CLKMD for the clock,
    /// easypdkprog's marker, the code options on a chip with ROP, then ret (the SDCC route's ends ret 0, its C's result).
    /// </summary>
    private static List<ushort> StartWords(TargetDescription target, PdkCore core)
    {
        var (hertz, _, mode) = PadaukRuntime.SystemClock(target);
        List<ushort> words = [];
        if (PadaukRuntime.FactoryIhrcTrim(target) is { } trim)
        {
            words.AddRange([core.Encode(PdkOp.Call, trim), core.Encode(PdkOp.MovIoA, PadaukRuntime.IoRegister(target, "ihrcr"))]);
        }

        words.AddRange([core.Encode(PdkOp.MovAK, mode), core.Encode(PdkOp.MovIoA, PadaukRuntime.IoRegister(target, "clkmd")),
            .. EasyPdkProgFlasher.IhrcCalibrationMarker((uint)hertz, 5000, PdkWords.Of(target))]);
        if (PadaukRuntime.CodeOptions(target) is var (address, value))
        {
            words.AddRange([core.Encode(PdkOp.MovAK, value), core.Encode(PdkOp.MovIoA, address)]);
        }

        words.Add(core.Encode(PdkOp.Ret));
        return words;
    }

    /// <summary><paramref name="board"/> with the toolchain "padauk", as --backend own makes it.</summary>
    private static TargetDescription Own(string board) => PadaukBackends.Apply(PadaukBoards.Targets.Load(board), PadaukBackends.Own);

    private static List<GeneratedFile> Files(TargetDescription target)
    {
        var runtime = new PadaukRuntime();
        return [.. runtime.Startup(target).Files, .. runtime.InterruptEntry(target).Files];
    }

    /// <summary>No I/O but what the start writes, which goes nowhere.</summary>
    private sealed class QuietIo : IPdk14Io
    {
        public ushort Timer16 { get; set; }

        public byte Read(int address) => 0;

        public void Write(int address, byte value)
        {
        }

        public void ResetWatchdog()
        {
        }
    }
}

using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Image.Hex;
using ChipSharp.Runtime.Padauk;
using ChipSharp.Simulators;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Padauk;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The toolchain "padauk" (<see cref="PadaukToolchain"/>): the .s files of a build into &lt;name&gt;.ihx (word n in bytes
/// 2n and 2n + 1) and its map, with the size line SDCC's builds report; the core from the target's "pdk.core"; and a
/// whole link of a small program with the runtime's assembly (its files that are not C), the library files it uses
/// pulled in and no others, run in chipsim to its end.
/// </summary>
public sealed class PadaukToolchainTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    private PadaukToolchain Toolchain(string name = "Tiny") =>
        new(new PadaukToolchainOptions { OutputFolder = Path.Combine(_scratch, name), ProgramName = name });

    /// <summary>
    /// A program for any Padauk board: the stack, the variables cleared, main (with <paramref name="more"/> before its
    /// ret), then the runtime's halt.
    /// </summary>
    private static string Tiny(string more = "") => """
            .module Tiny
            .include "padauk_io.inc"
            .area RESET (CODE)
            mov a, #__cs_stack_start
            mov.io sp, a
            goto start
            .area PREG
        p:: .ds 2
            .area DATA
        _count:: .ds 1
            .area GSINIT
        start:
            clear _count
            .area GSFINAL
            call _tiny_main
            goto _chipsharp_halt
            .area CODE
        _tiny_main:
            set1.io IO_PAC, #4
            set1.io IO_PA, #4
            mov a, #3
            mov _count, a
        1$: dzsn _count
            goto 1$
        """ + "\n" + more + """
            ret
        _chipsharp_before_halt::
            ret
        """ + "\n";

    /// <summary>The runtime's files for <paramref name="target"/> that are not C: its assembly and its include files.</summary>
    private static List<GeneratedFile> RuntimeAssembly(TargetDescription target)
    {
        var runtime = new PadaukRuntime();
        return [.. runtime.Startup(target).Files.Concat(runtime.InterruptEntry(target).Files)
            .Where(file => file.FileName.EndsWith(".s", StringComparison.Ordinal) || file.FileName.EndsWith(".inc", StringComparison.Ordinal))];
    }

    [Theory]
    [InlineData("pms150c-bare", 13)]
    [InlineData("pfs154-bare", 14)]
    [InlineData("pfs173-bare", 15)]
    public void The_core_is_the_targets_pdk_core(string board, int core)
    {
        Assert.Equal(core, PadaukToolchain.CoreOf(PadaukBoards.Targets.Load(board)).Number);
    }

    [Fact]
    public void A_target_without_a_Padauk_core_and_a_build_with_C_or_without_assembly_are_refused()
    {
        var target = PadaukBoards.Targets.Load("pfs154-bare");

        Assert.Contains("the toolchain \"padauk\" needs its core, \"pdk\"",
            Assert.Throws<ChipSharpException>(() => PadaukToolchain.CoreOf(PadaukBoards.Targets.Load("uno"))).Message,
            StringComparison.Ordinal);
        Assert.Contains("the build has a C file, 'main.c', which only SDCC compiles",
            Assert.Throws<ChipSharpException>(() => Toolchain().Build(new GeneratedCode(
                [new("main.s", "    nop\n"), new("main.c", "void main(void) {}")]), target)).Message, StringComparison.Ordinal);
        Assert.Equal("There is nothing to assemble: the generated code has no .s file.",
            Assert.Throws<ChipSharpException>(() => Toolchain().Build(new GeneratedCode([new("a.inc", "X = 1\n")]), target)).Message);
    }

    [Fact]
    public void The_image_has_word_n_in_bytes_2n_and_2n_plus_1_and_the_map_gives_the_size_line()
    {
        var target = PadaukBoards.Targets.Load("pfs154-bare");
        var core = PadaukToolchain.CoreOf(target);

        var binary = Toolchain().Build(new GeneratedCode([new("Tiny.s", Tiny()), .. RuntimeAssembly(target)]), target);

        Assert.Equal(Path.Combine(_scratch, "Tiny", "Tiny.ihx"), binary.Path);
        var map = Assert.Single(binary.Companions);
        Assert.Equal(Path.Combine(_scratch, "Tiny", "Tiny.pdkmap"), map);
        var hex = IntelHexFile.Read(binary.Path);
        var bytes = hex.Blocks.SelectMany(block => block.Data.Select((value, i) => (Address: (int)block.Address + i, value)))
            .ToDictionary(entry => entry.Address, entry => entry.value);
        int Word(int address) => bytes[2 * address] | (bytes[(2 * address) + 1] << 8);

        // RESET: mov a, #__cs_stack_start (after p and _count, then pdk14_interrupt.s's flag: 4), mov.io sp, a, goto GSINIT
        Assert.Equal(core.Encode(PdkOp.MovAK, 4), Word(0));
        Assert.Equal(core.Encode(PdkOp.MovIoA, 2), Word(1));
        Assert.Equal(PdkOp.Goto, core.Decode(Word(2)).Op);
        Assert.False(bytes.ContainsKey(2 * 3), "word 3 is left out, as SDCC's .ihx leaves it");
        // the interrupt's handler at the vector: pdk14_interrupt.s's push af
        Assert.Equal(core.Encode(PdkOp.Pushaf), Word(0x10));
        Assert.Equal(0u, hex.Entry);

        var use = PadaukMemoryUse.Read(binary);
        var words = (int)use.CodeUsed / 2;
        // the stack: the build's bound (PdkStackBound), not "link.stack": Main's call of _tiny_main (2 bytes) and the
        // interrupt's 8 on top (the core's 2 for its return, pdk14_interrupt.s's three push af)
        Assert.Equal(new PadaukMemoryUse("program", (ulong)words * 2, 4032, 2, "ram", 4, 128, 10), use);
        Assert.Equal($"program {words} words of 2016 words ({100.0 * words / 2016:0.0}%), RAM 4 bytes of 128 bytes " +
            "(stack 10 bytes reserved)", use.Text);
        Assert.Contains("; " + use.Text, File.ReadAllText(map), StringComparison.Ordinal);
        Assert.Contains("symbol code 0x", File.ReadAllText(map), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pms150c-bare")]
    [InlineData("pfs154-bare")]
    [InlineData("pfs173-bare")]
    public void A_small_program_links_with_the_runtimes_assembly_takes_only_what_it_uses_and_runs_to_its_end(string board)
    {
        var target = PadaukBoards.Targets.Load(board);
        var core = PadaukToolchain.CoreOf(target);
        var files = RuntimeAssembly(target);
        var toolchain = Toolchain();

        var binary = toolchain.Build(new GeneratedCode([new("Tiny.s", Tiny()), .. files]), target);

        // linked: the program, the interrupt handler (linked whole) and the halt's file, pulled from the library
        var map = File.ReadAllText(Assert.Single(binary.Companions));
        var linked = map.Split('\n').Where(line => line.StartsWith("file ", StringComparison.Ordinal)).Select(line => line[5..]).ToList();
        Assert.Equal(["Tiny.s", "pdk14_interrupt.s", "pdk14_stops.s"], linked.Order(StringComparer.Ordinal));
        Assert.Equal("Tiny.s", linked[0]);
        // every word of the image is an instruction of the core
        var hex = IntelHexFile.Read(binary.Path);
        foreach (var (address, data) in hex.Blocks)
        {
            for (var i = 0; i < data.Length; i += 2)
            {
                var word = data[i] | (data[i + 1] << 8);
                Assert.True(core.Decode(word).Op != PdkOp.Unknown, $"{board}: word 0x{(address + i) / 2:x3} is 0x{word:x4}");
            }
        }

        var run = Simulation.Run(new SimulationOptions { Chip = PadaukBoards.Chip(board), Image = binary.Path, Milliseconds = 10 });
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.StartsWith("stopped: the program has finished", run.Stopped, StringComparison.Ordinal);
    }

    [Fact]
    public void A_library_file_with_interrupt_code_goes_between_the_handlers_head_and_tail()
    {
        var target = PadaukBoards.Targets.Load("pfs154-bare");
        var program = Tiny("    call _ChipSharp_Runtime_ClockFrequency\n");

        var binary = Toolchain().Build(new GeneratedCode([new("Tiny.s", program), .. RuntimeAssembly(target)]), target);

        var areas = File.ReadAllText(Assert.Single(binary.Companions)).Split('\n')
            .Where(line => line.StartsWith("area ", StringComparison.Ordinal))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.Equal(["INTHEAD pdk14_interrupt.s 0x010", "INTSRC padauk_clock.s", "INTTAIL pdk14_interrupt.s"],
            areas.Where(area => area[1].StartsWith("INT", StringComparison.Ordinal))
                .Select(area => area[1] == "INTHEAD" ? $"{area[1]} {area[5]} {area[3]}" : $"{area[1]} {area[5]}"));
        Assert.Equal(["Tiny.s", "padauk_clock.s"], areas.Where(area => area[1] == "GSINIT").Select(area => area[5]));
    }

    [Fact]
    public void A_program_too_big_for_the_target_fails_naming_the_target_and_its_memory()
    {
        var target = PadaukBoards.Targets.Load("pms150c-bare");
        var big = Tiny(string.Concat(Enumerable.Repeat("    nop\n", 1000)));

        var message = Assert.Throws<ChipSharpException>(() => Toolchain("Big").Build(
            new GeneratedCode([new("Big.s", big), .. RuntimeAssembly(target)]), target)).Message;

        Assert.StartsWith("Big does not fit in target 'pms150c-bare': its code and constants need ", message, StringComparison.Ordinal);
        // main is a local label, so the biggest functions (global symbols) say little: the biggest parts instead
        Assert.Contains("more than the target's 1008 words. The biggest parts: Big.s's CODE (1008 words), ", message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_target_whose_program_memory_is_not_words_from_0_is_refused()
    {
        var target = PadaukBoards.Targets.Load("pfs154-bare");
        var settings = target.Settings.DeepClone().AsObject();
        settings["memory"]!["program"]!["wordSize"] = JsonValue.Create(1);
        var odd = new TargetDescription
        {
            Name = target.Name,
            InheritanceChain = target.InheritanceChain,
            Backend = target.Backend,
            PointerSize = target.PointerSize,
            Endian = target.Endian,
            Memory = target.Memory,
            Settings = settings,
        };

        Assert.Contains("must start at 0 and be counted in words of 2 bytes of the .ihx", Assert.Throws<ChipSharpException>(
            () => Toolchain().Build(new GeneratedCode([new("Tiny.s", Tiny()), .. RuntimeAssembly(target)]), odd)).Message,
            StringComparison.Ordinal);
    }
}

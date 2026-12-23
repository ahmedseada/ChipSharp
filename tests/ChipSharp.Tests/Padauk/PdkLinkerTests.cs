using ChipSharp.Abstractions;
using ChipSharp.Toolchain.Padauk;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// ChipSharp's own Padauk linker (<see cref="PdkLinker"/>) on the layout docs/contributing/padauk-backend.md fixes:
/// RESET at word 0, the interrupt's areas at word 0x10 (or a single reti), then GSINIT, GSFINAL, CODE and CONST; PREG at
/// byte 0, DATA from 2, the stack's start after it, even; library files linked only for a symbol a linked file uses; and
/// its errors: a symbol undefined or defined twice, a program that does not fit (naming what is biggest), and an operand
/// that does not reach its symbol on the core.
/// </summary>
public sealed class PdkLinkerTests
{
    private static PdkCore Core(int number) => PdkCore.All.Single(core => core.Number == number);

    private static PdkLinkInput File(string name, string text, int core = 14, bool library = false) =>
        new(new PdkAssembler(Core(core)).Assemble(name, text), library);

    private static PdkLinkedProgram Link(int core, params PdkLinkInput[] inputs) => new PdkLinker(Core(core)).Link(inputs);

    private static string Error(int core, PdkLinkOptions? options, params PdkLinkInput[] inputs) =>
        Assert.Throws<ChipSharpException>(() => new PdkLinker(Core(core)).Link(inputs, options)).Message;

    private const string Main = """
            .module main
            .area RESET (CODE)
            nop
            goto start
            .area INTHEAD (CODE)
            push af
            .area INTSRC (CODE)
            t1sn.io 0x05, #0
            .area INTTAIL (CODE)
            pop af
            reti
            .area GSINIT
        start:
            clear _v
            .area GSFINAL
            goto _main
            .area CODE
        _main::
            call _helper
            ret
            .area CONST (CODE)
        _table::
            ret #1
            .area PREG
        p:: .ds 2
            .area DATA
        _v:: .ds 1
        """;

    private const string Helper = """
            .module helper
            .area INTSRC (CODE)
            t1sn.io 0x05, #1
            .area CODE
        _helper::
            mov a, #<_table
            mov a, #>_table
            idxm a, p
            mov a, #__cs_stack_start
            ret
            .area DATA
            .even
        _w:: .ds 2
        """;

    /// <summary>The start-up clears RAM up to the linker's <c>__cs_ram_end</c>: the core's RAM, or the target's when it says less.</summary>
    [Theory]
    [InlineData(13, null, 64)]
    [InlineData(14, null, 128)]
    [InlineData(15, null, 256)]
    [InlineData(14, 96, 96)]
    public void The_linker_says_where_RAM_ends(int core, int? ramBytes, int end)
    {
        var program = new PdkLinker(Core(core)).Link(
            [File("clear.s", "    .area CODE\n_clear::\n    mov a, #<__cs_ram_end\n    ret\n", core)],
            ramBytes is { } bytes ? new PdkLinkOptions { RamBytes = bytes } : null);

        Assert.Equal(end, program.Symbols[PdkLinker.RamEndSymbol].Address);
    }

    /// <summary>RESET jumps to <c>__cs_gsinit</c>: GSINIT's first word, the program's file's (linked first), else GSFINAL's.</summary>
    [Fact]
    public void The_linker_says_where_the_start_up_steps_begin()
    {
        const string StartUp = "    .area RESET\n    goto __cs_gsinit\n    .area GSFINAL\n_final::\n    stopsys\n";
        var withInit = Link(14, File("program.s", "    .area GSINIT\n_init::\n    nop\n"), File("startup.s", StartUp));
        var without = Link(14, File("startup.s", StartUp));

        Assert.Equal(0x11, withInit.Symbols[PdkLinker.StartUpSymbol].Address);   // after the vector's reti
        Assert.Equal(withInit.Symbols["_init"].Address, withInit.Symbols[PdkLinker.StartUpSymbol].Address);
        Assert.Equal(without.Symbols["_final"].Address, without.Symbols[PdkLinker.StartUpSymbol].Address);
    }

    [Fact]
    public void Program_memory_has_RESET_at_0_the_interrupts_areas_at_0x10_in_link_order_then_the_rest()
    {
        var core = Core(14);
        var program = Link(14, File("main.s", Main), File("helper.s", Helper));

        ushort?[] expected =
        [
            core.Encode(PdkOp.Nop), core.Encode(PdkOp.Goto, 0x15),
            null, null, null, null, null, null, null, null, null, null, null, null, null, null,
            core.Encode(PdkOp.Pushaf), core.Encode(PdkOp.T1snIo, 0x05, 0), core.Encode(PdkOp.T1snIo, 0x05, 1),
            core.Encode(PdkOp.Popaf), core.Encode(PdkOp.Reti),
            core.Encode(PdkOp.ClearM, 2), core.Encode(PdkOp.Goto, 0x17),
            core.Encode(PdkOp.Call, 0x19), core.Encode(PdkOp.Ret),
            core.Encode(PdkOp.MovAK, 0x1e), core.Encode(PdkOp.MovAK, 0x00), core.Encode(PdkOp.IdxmAM, 0),
            core.Encode(PdkOp.MovAK, 6), core.Encode(PdkOp.Ret),
            core.Encode(PdkOp.RetK, 1),
        ];
        Assert.Equal(expected, program.Image);
        Assert.Equal(0x1f, program.CodeEnd);
        // the .ihx's runs of words: RESET's two, then from the vector on
        Assert.Equal([(0, 2), (0x10, 15)], program.Blocks().Select(block => (block.Address, block.Words.Length)));
        Assert.Equal(["main.s", "helper.s"], program.Files);
        Assert.Equal(["RESET main.s 0", "INTHEAD main.s 16", "INTSRC main.s 17", "INTSRC helper.s 18", "INTTAIL main.s 19",
                "GSINIT main.s 21", "GSFINAL main.s 22", "CODE main.s 23", "CODE helper.s 25", "CONST main.s 30"],
            program.Placements.Where(placement => placement.IsCode && placement.Size > 0)
                .Select(placement => $"{placement.Area} {placement.File} {placement.Start}"));
        Assert.Equal(new PdkLinkedSymbol("_table", 0x1e, PdkSpace.Code, "main.s"), program.Symbols["_table"]);
    }

    [Fact]
    public void RAM_has_p_at_0_the_variables_from_2_in_link_order_and_the_stack_from_the_next_even_address()
    {
        var program = Link(14, File("main.s", Main), File("helper.s", Helper));

        Assert.Equal(0, program.Symbols["p"].Address);
        Assert.Equal(PdkSpace.Ram, program.Symbols["p"].Space);
        Assert.Equal(2, program.Symbols["_v"].Address);
        // helper.s's DATA has .even: at 4, not 3
        Assert.Equal(4, program.Symbols["_w"].Address);
        Assert.Equal(6, program.DataEnd);
        Assert.Equal(6, program.StackStart);
        Assert.Equal(new PdkLinkedSymbol(PdkLinker.StackStartSymbol, 6, PdkSpace.Ram, "(the linker)"),
            program.Symbols[PdkLinker.StackStartSymbol]);

        var odd = Link(14, File("odd.s", "    .area DATA\n_a:: .ds 3\n    .area CODE\n    mov a, #__cs_stack_start\n"));
        Assert.Equal(5, odd.DataEnd);
        Assert.Equal(6, odd.StackStart);
        Assert.Equal(Core(14).Encode(PdkOp.MovAK, 6), odd.Image[0x11]);
    }

    [Fact]
    public void A_program_without_interrupt_code_has_a_single_reti_at_the_vector()
    {
        var core = Core(13);
        var program = Link(13, File("main.s", "    .area RESET (CODE)\n    goto 1$\n    .area CODE\n1$: stopsys\n", 13));

        Assert.Equal([core.Encode(PdkOp.Goto, 0x11)], program.Image.Take(1));
        Assert.Equal(core.Encode(PdkOp.Reti), program.Image[0x10]);
        Assert.Equal(core.Encode(PdkOp.Stopsys), program.Image[0x11]);
        Assert.All(program.Image.Skip(1).Take(15), word => Assert.Null(word));
    }

    [Fact]
    public void A_library_file_is_linked_only_when_a_linked_file_uses_one_of_its_symbols_and_in_the_order_given()
    {
        var program = Link(14,
            File("main.s", "    .area CODE\n_main::\n    call _a\n    ret\n"),
            File("unused.s", "    .area CODE\n_c::\n    ret\n    .area DATA\n_cdata:: .ds 8\n", library: true),
            File("b.s", "    .area CODE\n_b::\n    ret\n", library: true),
            File("a.s", "    .area CODE\n_a::\n    goto _b\n", library: true),
            File("a2.s", "    .area CODE\n_a::\n    ret\n", library: true),
            File("whole.s", "    .area CODE\n_whole::\n    ret\n"),
            File("shadowed.s", "    .area CODE\n_whole::\n    nop\n    ret\n", library: true));

        Assert.Equal(["main.s", "b.s", "a.s", "whole.s"], program.Files);
        Assert.False(program.Symbols.ContainsKey("_c"));
        Assert.Equal(0, program.DataEnd);
        Assert.Equal("a.s", program.Symbols["_a"].File);
        Assert.Equal("whole.s", program.Symbols["_whole"].File);
    }

    [Fact]
    public void A_symbol_no_file_defines_or_two_files_define_is_an_error_naming_where()
    {
        var undefined = Error(14, null, File("main.s", "    .area CODE\n    call _nowhere\n    goto _nowhere\n"));
        var twice = Error(14, null, File("a.s", "    .area CODE\n_f::\n    ret\n"), File("b.s", "    .area CODE\n\n_f::\n    ret\n"));

        Assert.Equal("_nowhere is not defined by any file of the build; used at main.s:2, main.s:3.", undefined);
        Assert.Equal("_f is defined twice: at a.s:2 and at b.s:3.", twice);
        Assert.Contains("__cs_stack_start is defined twice: at a.s:1 and at (the linker):0.",
            Error(14, null, File("a.s", "__cs_stack_start == 4\n")), StringComparison.Ordinal);
    }

    [Fact]
    public void An_operand_that_does_not_reach_its_symbol_on_the_core_is_an_error()
    {
        var far = File("far.s", "FAR == 0x400\nRAM == 0x40\nBIT == 0x10\n", 13);
        var message = Error(13, null, far, File("near.s", """
                .area DATA
            _x:: .ds 1
            _odd:: .ds 2
                .area CODE
            _code::
                goto FAR
                mov a, RAM
                t1sn BIT, #1
                idxm a, _odd
                mov a, _code
                goto _x
            """, 13));

        Assert.Equal("""
            near.s:6: goto k FAR: word 0x400 is past the 1024 words the PDK13's goto and call reach (10 bits)
            near.s:7: mov a, m: RAM is at RAM address 0x40, past what it reaches on the PDK13, 0x00-0x3f
            near.s:8: t1sn m.n: BIT is at RAM address 0x10, past what it reaches on the PDK13, 0x00-0x0f
            near.s:9: idxm a, m takes an even RAM address (a 16-bit cell): _odd is at 0x03
            near.s:10: mov a, m: _code is in program memory, not RAM
            near.s:11: goto k: _x is in RAM, not program memory
            """.ReplaceLineEndings("\n"), message);
    }

    [Fact]
    public void A_constant_takes_a_byte_of_a_code_labels_word_address()
    {
        var core = Core(14);
        var nops = string.Concat(Enumerable.Repeat("    nop\n", 0x120));
        var program = Link(14, File("t.s", $"    .area CODE\n    mov a, #<far\n    mov a, #>far\n    mov a, #>(far + 0x100)\n{nops}far::\n    ret\n"));

        // far: after the reti at 0x10, the three movs and 0x120 nops: word 0x11 + 3 + 0x120 = 0x134
        Assert.Equal(0x134, program.Symbols["far"].Address);
        Assert.Equal([core.Encode(PdkOp.MovAK, 0x34), core.Encode(PdkOp.MovAK, 0x01), core.Encode(PdkOp.MovAK, 0x02)],
            program.Image.Skip(0x11).Take(3));
        Assert.Contains("t.s:2: mov a, k: far is 0x132, which does not fit in a byte: take #<far or #>far",
            Error(14, null, File("t.s", $"    .area CODE\n    mov a, #far\n{nops}far::\n    ret\n")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_program_that_does_not_fit_fails_with_what_it_needs_and_what_is_biggest()
    {
        var big = File("big.s", "    .area CODE\n_big::\n" + string.Concat(Enumerable.Repeat("    nop\n", 30)) +
            "_small::\n    ret\n    .area DATA\n_buf:: .ds 10\n_flag:: .ds 1\n");
        var options = new PdkLinkOptions { ProgramWords = 40, RamBytes = 16, StackBytes = 8, Program = "Big", Target = "test" };

        var message = Error(14, options, big);

        // 0x11 + 31 = 48 words; RAM 2 + 11 = 13 bytes and 8 of stack
        Assert.Equal("Big does not fit in target 'test': its code and constants need 48 words of program memory, 8 words more " +
            "than the target's 40 words; its variables (13 bytes) and the stack (8 bytes, link.stack) need 21 bytes of RAM, 5 " +
            "bytes more than the target's 16 bytes. The biggest functions: _big (30 words), _small (1 word). The biggest " +
            "variables: _buf (10 bytes), _flag (1 byte). Make the program smaller, or build it for a chip with more memory.",
            message);
    }

    [Fact]
    public void The_layouts_limits_are_errors()
    {
        var reset = File("reset.s", "    .area RESET (CODE)\n" + string.Concat(Enumerable.Repeat("    nop\n", 17)));
        var preg = File("preg.s", "    .area PREG\np:: .ds 3\n");
        var home = File("home.s", "    .area HOME (CODE)\n    nop\n");
        var other = new PdkLinkInput(new PdkAssembler(Core(13)).Assemble("other.s", "    nop\n"));

        Assert.Contains("RESET has 17 words (reset.s 17): at most 16 fit before the interrupt vector at word 0x10.",
            Error(14, null, reset), StringComparison.Ordinal);
        Assert.Contains("PREG has 3 bytes (preg.s 3): it is p, 2 bytes at address 0.", Error(14, null, preg), StringComparison.Ordinal);
        Assert.Contains("home.s: the area HOME is not one the linker places: program memory has RESET, INTHEAD, INTSRC, " +
            "INTTAIL, GSINIT, GSFINAL, CODE, CONST, RAM PREG and DATA.", Error(14, null, home), StringComparison.Ordinal);
        Assert.Equal("other.s was assembled for the PDK13 core, not the PDK14 this program is linked for.",
            Error(14, null, other));
    }
}

using ChipSharp.Abstractions;
using ChipSharp.Isa.Padauk;
using ChipSharp.Toolchain.Padauk;

namespace ChipSharp.Tests.Padauk;

/// <summary>
/// The stack's bound of a linked Padauk program, found from its words before it runs (<see cref="PdkStackBound"/>): the
/// deepest the code from word 0 goes (calls 2 bytes each, push af 2, sp moved around a reentrant call), the interrupt's
/// on top (its return address and its code's), and what it refuses rather than guess (a function that calls itself, a
/// loop that grows the stack, a return with the stack moved, sp written from a value it cannot follow). Hand-written
/// programs, assembled and linked by ChipSharp's own toolchain, on the three cores.
/// </summary>
public sealed class PdkStackBoundTests
{
    private static PdkCore Core(int number) => PdkCore.All.Single(core => core.Number == number);

    private static PdkStackBound Bound(int core, string text)
    {
        var program = new PdkLinker(Core(core)).Link([new PdkLinkInput(new PdkAssembler(Core(core)).Assemble("p.s", text), false)]);
        return PdkStackBound.Of(Core(core), program.Image);
    }

    private static string Refused(int core, string text) =>
        Assert.Throws<ChipSharpException>(() => Bound(core, text)).Message;

    /// <summary>A start-up as the runtime's: sp from the stack's start, then a call into the program, then a halt.</summary>
    private const string Start = """
            .area PREG
        p:: .ds 2
            .area RESET
            mov a, #__cs_stack_start
            mov.io sp, a
            goto __cs_gsinit
            .area GSFINAL
            call _main
        9$: goto 9$
            .area CODE

        """;

    [Theory]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public void Calls_inside_calls_and_push_af_add_up_and_a_function_counts_once_however_often_it_is_called(int core)
    {
        var bound = Bound(core, Start + """
            _main::
                call _a
                call _b
                call _a
                ret
            _a:
                call _leaf
                ret
            _b:
                push af
                call _a
                pop af
                ret
            _leaf:
                ret
            """);

        // _main (2), _b (2), its push af (2), _a (2), _leaf (2)
        Assert.Equal(10, bound.Main);
        Assert.Equal(0, bound.Interrupt);    // word 0x10 is the lone reti the linker puts there
        Assert.Equal(10, bound.Total);
    }

    [Fact]
    public void Both_ways_of_a_skip_and_a_pcadd_table_are_followed()
    {
        var bound = Bound(14, Start + """
            _main::
                t1sn.io 0x10, #0
                call _deep
                pcadd a
                goto 1$
                goto 2$
            1$: ret
            2$: call _leaf
                ret
            _deep:
                call _leaf
                ret
            _leaf:
                ret
            """);

        Assert.Equal(6, bound.Main);
    }

    /// <summary>A caller that makes room for a reentrant function's arguments by moving sp, as SDCC's convention does.</summary>
    [Fact]
    public void Sp_moved_by_a_constant_around_a_call_is_followed()
    {
        var bound = Bound(14, Start + """
            _main::
                mov.io a, sp
                add a, #4
                mov.io sp, a
                call _reads
                mov.io a, sp
                add a, #-4
                mov.io sp, a
                ret
            _reads:
                ret
            """);

        // _main (2), the 4 bytes of arguments, _reads (2)
        Assert.Equal(8, bound.Main);
    }

    [Fact]
    public void The_interrupt_counts_on_top_its_return_address_and_what_its_code_saves()
    {
        var bound = Bound(14, Start + """
            _main::
                call _leaf
                ret
            _leaf:
                ret
                .area INTHEAD (CODE)
                push af
                call _handler
                pop af
                reti
                .area CODE
            _handler:
                ret
            """);

        Assert.Equal(4, bound.Main);
        Assert.Equal(6, bound.Interrupt);     // the core's 2, push af's 2, the handler's call 2
        Assert.Equal(10, bound.Total);
    }

    /// <summary>A call of the chip's own words at the end of program memory: a calibration value's ret k, not the program's.</summary>
    [Fact]
    public void A_call_of_the_chips_reserved_words_takes_its_return_address_alone()
    {
        var core = Core(14);
        var program = new PdkLinker(core).Link([new PdkLinkInput(new PdkAssembler(core).Assemble("p.s",
            Start + "_main::\n    call 0x7ed\n    ret\n"), false)]);

        Assert.Equal(4, PdkStackBound.Of(core, program.Image, reservedFrom: 2016).Main);
        Assert.Contains("where the program has nothing",
            Assert.Throws<ChipSharpException>(() => PdkStackBound.Of(core, program.Image)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A table read through program memory (padauk_console.s's _padauk_console_read): the ret k word's address pushed as a
    /// return address, then ret goes there, and its ret k returns to the reader's caller.
    /// </summary>
    [Fact]
    public void A_table_reads_jump_into_a_ret_k_returns_from_the_reader()
    {
        var bound = Bound(14, Start + """
            _main::
                call _read
                ret
            _read:
                mov a, #<_table
                push af
                mov.io a, sp
                add a, #-1
                xch a, p
                mov a, #>_table
                idxm p, a
                ret
            _table:
                ret #0x42
            """);

        // _main (2), _read (2), the pushed address (2)
        Assert.Equal(6, bound.Main);
    }

    [Fact]
    public void What_cannot_be_bounded_is_refused_saying_why()
    {
        Assert.Contains("calls itself, through others or not",
            Refused(14, Start + "_main::\n    call _ping\n    ret\n_ping:\n    call _pong\n    ret\n_pong:\n    call _ping\n    ret\n"),
            StringComparison.Ordinal);
        Assert.Contains("a loop that grows the stack",
            Refused(14, Start + "_main::\n1$: push af\n    goto 1$\n"), StringComparison.Ordinal);
        Assert.Contains("returns at word",
            Refused(14, Start + "_main::\n    push af\n    push af\n    ret\n"), StringComparison.Ordinal);
        Assert.Contains("writes sp from a value the bound cannot follow",
            Refused(14, Start + "_main::\n    mov a, p\n    mov.io sp, a\n    ret\n"), StringComparison.Ordinal);
        // a ret over one pushed pair is the table read's jump only right after idxm p, a
        Assert.Contains("returns at word", Refused(14, Start + "_main::\n    push af\n    ret\n"), StringComparison.Ordinal);
        Assert.Contains("changes sp's bits", Refused(14, Start + "_main::\n    set1.io sp, #1\n    ret\n"), StringComparison.Ordinal);
        Assert.EndsWith("build it through C and SDCC, whose stack check runs as it goes: --backend sdcc.",
            Refused(14, Start + "_main::\n    push af\n    ret\n"), StringComparison.Ordinal);
        Assert.StartsWith("The stack's depth cannot be bounded: ",
            Refused(14, Start + "_main::\n    mov a, p\n    mov.io sp, a\n    ret\n"), StringComparison.Ordinal);
    }
}

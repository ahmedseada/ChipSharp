using System.Text.RegularExpressions;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using LlvmTools = ChipSharp.Tests.Llvm.LlvmTools;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The toolchain's reading of LLVM's AVR assembly for additions carried the wrong way round (AvrCarries: r/avr-carry,
/// ad8affa6), and for instructions the chip does not have (AvrOperands: d5dc25ed), on text. An <c>adc</c> after the
/// <c>subi</c> and <c>sbci</c> of a constant's negative gets the opposite carry; an <c>sbci</c> by itself after an addition
/// becomes an increment where there is a carry, and the constant; what is right stays as it is, and what cannot be told is
/// said. An instruction with a constant on r0 to r15, which LLVM's object writer would give another register without a word,
/// goes through r16.
/// </summary>
public sealed class AvrCarriesTests
{
    [Fact]
    public void An_adc_that_takes_the_borrow_of_a_constant_gets_the_opposite_carry()
    {
        var assembly = Lines("Program_F:", "\tsubi\tr22, 48", "\tsbci\tr23, 250", "\tadc\tr24, r20", "\tadc\tr25, r21", "\tret");

        Assert.True(AvrCarries.Repair(assembly, out var repaired, out var method));

        Assert.Equal("Program_F", method);
        Assert.Equal(Lines("Program_F:", "\tsubi\tr22, 48", "\tsbci\tr23, 250",
            "\tbrcs\t.LChipSharp_carry0", "\tsec", "\trjmp\t.LChipSharp_carry1", ".LChipSharp_carry0:", "\tclc", ".LChipSharp_carry1:",
            "\tadc\tr24, r20", "\tadc\tr25, r21", "\tret"), repaired);
    }

    /// <summary>x + 0 + carry, and x + 3 + carry (LLVM's <c>sbci</c> has the constant's negative, 253).</summary>
    [Theory]
    [InlineData("0", null)]
    [InlineData("253", "\tsubi\tr24, 253")]
    public void An_sbci_by_itself_after_an_addition_adds_the_carry(string constant, string? then)
    {
        var assembly = Lines("Program_F:", "\tadd\tr22, r18", "\tadc\tr23, r19", $"\tsbci\tr24, {constant}", "\tret");

        Assert.True(AvrCarries.Repair(assembly, out var repaired, out _));

        string[] added = ["\tbrcc\t.LChipSharp_carry0", "\tinc\tr24", ".LChipSharp_carry0:", .. then is null ? Array.Empty<string>() : [then]];
        Assert.Equal(Lines(["Program_F:", "\tadd\tr22, r18", "\tadc\tr23, r19", .. added, "\tret"]), repaired);
    }

    /// <summary>
    /// An access beyond Y+63 between the two keeps the flags in r0: the carry is the one from before it, right after an
    /// addition, wrong after a subtraction, whatever the access itself does to the flags.
    /// </summary>
    [Theory]
    [InlineData("\tadd\tr22, r18", "\tadc\tr23, r19", false)]
    [InlineData("\tsubi\tr22, 48", "\tsbci\tr23, 250", true)]
    public void The_carry_is_followed_through_an_access_far_in_the_frame(string low, string high, bool isWrong)
    {
        var assembly = Lines("Program_F:", low, high, "\tin\tr0, 63", "\tadiw\tr28, 2", "\tldd\tr20, Y+62", "\tsbiw\tr28, 2",
            "\tout\t63, r0", "\tadc\tr24, r20", "\tret");

        Assert.Equal(isWrong, AvrCarries.Repair(assembly, out var repaired, out _));
        Assert.Equal(isWrong, repaired is not null);
        if (isWrong)
        {
            Assert.Contains("\tout\t63, r0\n\tbrcs\t.LChipSharp_carry0\n", repaired, StringComparison.Ordinal);
        }
    }

    [Theory]
    // sums and differences as LLVM writes them right
    [InlineData("\tadd\tr22, r18", "\tadc\tr23, r19", "\tadc\tr24, r20", "\tadc\tr25, r21")]
    [InlineData("\tsubi\tr22, 48", "\tsbci\tr23, 250", "\tsbci\tr24, 255", "\tsbci\tr25, 255")]
    // a shift by 15: what the first rol takes is cleared
    [InlineData("\tsub\tr20, r21", "\trol\tr24", "\tclr\tr24", "\trol\tr24")]
    // the two halves of a subtraction, each way with its own low one
    [InlineData("\tbreq\t.LBB0_2", "\tsubi\tr22, 1", "\trjmp\t.LBB0_3", ".LBB0_2:", "\tsubi\tr22, 2", ".LBB0_3:", "\tsbci\tr23, 0")]
    public void What_is_right_is_left_as_it_is(params string[] lines)
    {
        Assert.False(AvrCarries.Repair(Lines(["Program_F:", .. lines, "\tret"]), out var repaired, out var method));
        Assert.Null(repaired);
        Assert.Null(method);
    }

    /// <summary>An addition on one way, a subtraction on the other: no repair, for the build without tail merging.</summary>
    [Fact]
    public void A_carry_from_an_addition_or_a_subtraction_is_said_and_not_repaired()
    {
        var assembly = Lines("Program_F:", "\tbreq\t.LBB0_2", "\tsubi\tr22, 48", "\trjmp\t.LBB0_3", ".LBB0_2:", "\tadd\tr22, r18",
            ".LBB0_3:", "\tadc\tr24, r20", "\tret");

        Assert.True(AvrCarries.Repair(assembly, out var repaired, out var method));
        Assert.Null(repaired);
        Assert.Equal("Program_F", method);
    }

    /// <summary>
    /// The same in LLVM's own code, of a function whose two ways end alike (its passes over the IR off, which would join
    /// them another way): with the ends merged the carry is an addition's or a subtraction's, and with tail merging off,
    /// what the build then asks for, each way has its own and the wrong one is repaired.
    /// </summary>
    [AvrFact]
    public async Task Without_tail_merging_LLVMs_code_can_be_repaired()
    {
        var scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(scratch, "tm.ll"), TwoEnds);

            Assert.True(AvrCarries.Repair(await AssemblyAsync([]), out var repaired, out var method));
            Assert.Null(repaired);
            Assert.Equal("tm", method);

            Assert.True(AvrCarries.Repair(await AssemblyAsync(AvrCarries.WithoutTailMerging), out repaired, out method));
            Assert.Equal("tm", method);
            Assert.Single(Regex.Matches(repaired!, @"\tbrcs\t\.LChipSharp_carry"));
            Assert.False(AvrCarries.Repair(repaired!, out _, out _));
        }
        finally
        {
            Scratch.Delete(scratch);
        }

        async Task<string> AssemblyAsync(IEnumerable<string> flags)
        {
            var result = await LlvmTools.RunAsync(AvrTools.Zig.FindZig(), ["cc", .. AvrCoreProgram.CompileFlags,
                "-Wno-unused-command-line-argument", "-Xclang", "-disable-llvm-passes", .. flags, "-S", "tm.ll", "-o", "tm.s"], scratch);
            Assert.True(result.ExitCode == 0, result.ToString());
            return await File.ReadAllTextAsync(Path.Combine(scratch, "tm.s"));
        }
    }

    private const string TwoEnds = """
        target triple = "avr"
        declare void @sink(i32, i16) nounwind
        define void @tm(i32 %x, i16 %h, i16 %y, i1 %c) nounwind {
        entry:
          %z = zext i16 %h to i32
          %s = shl nuw i32 %z, 16
          br i1 %c, label %a, label %b
        a:
          %k = or disjoint i32 %s, 1488
          %r = add i32 %x, %k
          tail call void @sink(i32 %r, i16 %h)
          ret void
        b:
          %zy = zext i16 %y to i32
          %k2 = or disjoint i32 %s, %zy
          %r2 = add i32 %x, %k2
          tail call void @sink(i32 %r2, i16 %h)
          ret void
        }
        """;

    [Fact]
    public void An_instruction_with_a_constant_on_a_low_register_goes_through_r16()
    {
        var assembly = Lines("k:", "\tsbci\tr5, 250", "\tser\tr2", "\tandi\tr3, lo8(sym)", "\tcpi\tr16, 3", "\tldi\tr30, lo8(-(x-32768))",
            "\tldd\tr2, Z+63", "\tret");

        Assert.True(AvrOperands.Repair(assembly, out var repaired, out var line, out _));

        Assert.Null(line);
        Assert.Equal(Lines("k:",
            "\tpush\tr16", "\tldi\tr16, 250", "\tsbc\tr5, r16", "\tpop\tr16",
            "\tpush\tr16", "\tldi\tr16, 255", "\tmov\tr2, r16", "\tpop\tr16",
            "\tpush\tr16", "\tldi\tr16, lo8(sym)", "\tand\tr3, r16", "\tpop\tr16",
            "\tcpi\tr16, 3", "\tldi\tr30, lo8(-(x-32768))", "\tldd\tr2, Z+63", "\tret"), repaired);
    }

    /// <summary>
    /// What four instructions cannot stand for: an access past Y+63, a pair that begins at an odd register, a constant's
    /// instruction that the one before may jump over; with the line and the function.
    /// </summary>
    [Theory]
    [InlineData("std Y+65, r24", "\tstd\tY+65, r24")]
    [InlineData("movw r25, r2", "\tmovw\tr25, r2")]
    [InlineData("adiw r20, 1", "\tadiw\tr20, 1")]
    [InlineData("ldi r5, 3", "\tsbrc\tr24, 0", "\tldi\tr5, 3")]
    public void An_instruction_that_cannot_be_put_right_is_said_with_its_function(string expected, params string[] lines)
    {
        Assert.True(AvrOperands.Repair(Lines(["f:", .. lines, "\tret"]), out var repaired, out var line, out var method));

        Assert.Null(repaired);
        Assert.Equal((expected, "f"), (line, method));
    }

    [Theory]
    [InlineData("\tldi\tr16, 3", "\tsbiw\tr28, 63", "\tstd\tY+63, r1", "\tmovw\tr24, r2", "\tcpi\tr31, 255", "\tmuls\tr16, r31")]
    public void Instructions_the_chip_has_are_left_as_they_are(params string[] lines) =>
        Assert.False(AvrOperands.Repair(Lines(["f:", .. lines, "\tret"]), out _, out _, out _));

    private static string Lines(params string[] lines) => string.Join('\n', lines) + "\n";
}

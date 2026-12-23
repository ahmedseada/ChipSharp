using System.Globalization;
using System.Text;
using ChipSharp.Tests.Support;
using ChipSharp.Toolchain.Clang;
using LlvmTools = ChipSharp.Tests.Llvm.LlvmTools;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The comparisons and shifts LLVM 22.1.8 gets wrong on an AVR (r/avr-last-two: AvrComparisons, c287aa40, and AvrRotates,
/// bba6053d). To compare a number by halves LLVM writes "x &gt; c" as "x &gt;= c + 1", which wraps for the largest c, so that it is
/// always true: the build picks the suspects from the assembly, asks LLVM for its print of the instructions it chose, where the
/// fault shows, and has those comparisons compiled in another form. And of a shift whose upper half it takes for undefined it
/// adds two registers where it means one twice: the build finds them in LLVM's last print and writes the rotate.
/// <para>
/// <see cref="Every_comparison_with_a_number_at_an_edge_is_right_once_it_is_rewritten"/> is the one to look at when LLVM is
/// updated: it has LLVM's real prints, whose instructions' names the code reads.
/// </para>
/// </summary>
public sealed class AvrComparisonsTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Scratch.Delete(_scratch);
    }

    /// <summary>
    /// A comparison with the smallest number is a suspect: 0 in every byte, or with a sign 0x80 (128) in the last; one that has
    /// another constant, or whose branch is not by order, is none. A label in between is a way in from elsewhere.
    /// </summary>
    [Theory]
    [InlineData(true, "\tcp\tr22, r1", "\tcpc\tr23, r1", "\tbrsh\t.LBB0_2")]
    [InlineData(true, "\tldi\tr18, 128", "\tcp\tr22, r1", "\tcpc\tr23, r18", "\tbrge\t.LBB0_2")]
    [InlineData(true, "\tcp\tr22, r1", "\tcpc\tr23, r1", ".LBB0_2:", "\tbrsh\t.LBB0_2")]
    [InlineData(false, "\tldi\tr18, 127", "\tcp\tr22, r1", "\tcpc\tr23, r18", "\tbrge\t.LBB0_2")]
    [InlineData(false, "\tcpi\tr22, 5", "\tcpc\tr23, r1", "\tbrsh\t.LBB0_2")]
    [InlineData(false, "\tcp\tr22, r1", "\tcpc\tr23, r1", "\tbreq\t.LBB0_2")]
    public void A_comparison_with_the_smallest_number_is_a_suspect(bool isSuspect, params string[] lines)
    {
        var assembly = string.Join('\n', (string[])["Program_F:", .. lines, ".LBB0_2:", "\tret", "\trjmp\t.LBB0_2"]) + "\n";

        Assert.Equal(isSuspect ? ["Program_F"] : [], AvrComparisons.Suspects(assembly));
    }

    /// <summary>
    /// Every comparison, minimum, maximum, three-way comparison and sum that says whether it overflowed, of 8 to 64 bits, with
    /// the numbers at the ends of each width: some are wrong as LLVM chooses its instructions, and none once those functions
    /// are written otherwise.
    /// </summary>
    [AvrFact]
    public async Task Every_comparison_with_a_number_at_an_edge_is_right_once_it_is_rewritten()
    {
        Directory.CreateDirectory(_scratch);
        var (table, names) = Table();
        await File.WriteAllTextAsync(Path.Combine(_scratch, "table.ll"), table);

        var faulty = AvrComparisons.Faulty(await PrintAsync("table.ll", AvrComparisons.Selected, names));

        Assert.NotEmpty(faulty);
        Assert.Contains("ugt_64_1", faulty);
        Assert.All(faulty, name => Assert.Contains(name, names));
        Assert.DoesNotContain(faulty, name => name.Contains("eq_", StringComparison.Ordinal));

        await ZigAsync("-S", "-emit-llvm", "table.ll", "-o", "optimized.ll");
        await File.WriteAllTextAsync(Path.Combine(_scratch, "rewritten.ll"),
            AvrComparisons.Rewrite(await File.ReadAllTextAsync(Path.Combine(_scratch, "optimized.ll")), faulty));
        Assert.Empty(AvrComparisons.Faulty(await PrintAsync("rewritten.ll", AvrComparisons.Selected, names, [.. AvrComparisons.AsItIs])));
    }

    /// <summary>
    /// LLVM's print of an <c>adc</c> of two undefined registers, which is to be one twice: the assembly's becomes a rotate. One
    /// of two registers that hold numbers stays.
    /// </summary>
    [Fact]
    public void An_adc_of_two_undefined_registers_becomes_a_rotate()
    {
        var assembly = "join:\n\tlsl\tr18\n\trol\tr19\n\tadc\tr20, r24\n\tadc\tr21, r25\n\tret\n.Lfunc_end0:\n";

        Assert.Equal(["join"], AvrRotates.Suspects(assembly));
        Assert.True(AvrRotates.Repair(assembly, Listing("r19 r19", "undef r20 undef r24", "r21 r25"), out var repaired, out var method));

        Assert.Equal("join", method);
        Assert.Equal("join:\n\tlsl\tr18\n\trol\tr19\n\trol\tr20\n\tadc\tr21, r25\n\tret\n.Lfunc_end0:\n", repaired);
        Assert.False(AvrRotates.Repair(assembly, Listing("r19 r19", "r20 r24", "r21 r25"), out repaired, out _));
        Assert.Null(repaired);
    }

    /// <summary>A print whose additions are not the assembly's, one after the other: it cannot be told which is which.</summary>
    [Fact]
    public void A_print_in_another_order_than_the_assembly_gives_no_repair()
    {
        var assembly = "join:\n\tlsl\tr18\n\trol\tr19\n\tadc\tr20, r24\n\tadc\tr21, r25\n\tret\n.Lfunc_end0:\n";

        Assert.True(AvrRotates.Repair(assembly, Listing("r19 r19", "r21 r25", "undef r20 undef r24"), out var repaired, out var method));

        Assert.Null(repaired);
        Assert.Equal("join", method);
    }

    /// <summary>Lines of LLVM's print after the assembly printer, of <c>join</c>, an ADCRdRr for each of <paramref name="additions"/>.</summary>
    private static string Listing(params string[] additions)
    {
        var text = new StringBuilder("# Machine code for function join: NoPHIs, TracksLiveness, NoVRegs\n\nbb.0 (%ir-block.0):\n");
        foreach (var addition in additions)
        {
            var words = addition.Split(' ');
            var (first, second) = words.Length == 4 ? ("undef $" + words[1], "undef $" + words[3]) : ("$" + words[0], "$" + words[1]);
            text.Append(CultureInfo.InvariantCulture,
                $"  ${words[^(words.Length == 4 ? 3 : 2)]} = ADCRdRr {first}(tied-def 0), {second}, implicit-def $sreg, implicit $sreg\n");
        }

        return text.Append("\n# End machine code for function join.\n").ToString();
    }

    /// <summary>The LLVM IR with a function for each operation, width and constant, and the functions' names.</summary>
    private static (string Text, IReadOnlyList<string> Names) Table()
    {
        var text = new StringBuilder("target triple = \"avr\"\n");
        var names = new List<string>();
        foreach (var bits in (int[])[8, 16, 32, 64])
        {
            var most = bits == 64 ? long.MaxValue : (1L << (bits - 1)) - 1;
            // the largest with a sign and without, the smallest, one below the largest, and the ends of the lower half
            long[] constants = [most, -1, -most - 1, most - 1, .. bits > 16 ? (long[])[(1L << (bits / 2)) - 1, 1L << (bits / 2), most - 5] : []];
            // 1 is all ones of the lower half where there is one: ulong > uint.MaxValue
            constants = bits > 16 ? [constants[0], constants[4], constants[1], constants[2], constants[3], constants[5], constants[6]] : constants;
            for (var i = 0; i < constants.Length; i++)
            {
                var (type, constant) = ($"i{bits}", constants[i].ToString(CultureInfo.InvariantCulture));
                foreach (var order in (string[])["sgt", "sge", "slt", "sle", "ugt", "uge", "ult", "ule", "eq", "ne"])
                {
                    Add($"{order}_{bits}_{i}", $"i8 @NAME({type} %x, i8 %a, i8 %b)",
                        $" %c = icmp {order} {type} %x, {constant}\n %r = select i1 %c, i8 %a, i8 %b\n ret i8 %r\n");
                }

                foreach (var least in (string[])["smax", "smin", "umax", "umin", "sadd.sat", "ssub.sat", "uadd.sat", "usub.sat"])
                {
                    Add($"{least}_{bits}_{i}", $"{type} @NAME({type} %x)",
                        $" %r = call {type} @llvm.{least}.{type}({type} %x, {type} {constant})\n ret {type} %r\n");
                }

                foreach (var threeWay in (string[])["scmp", "ucmp"])
                {
                    Add($"{threeWay}_{bits}_{i}", $"i8 @NAME({type} %x)",
                        $" %r = call i8 @llvm.{threeWay}.i8.{type}({type} %x, {type} {constant})\n ret i8 %r\n");
                }

                foreach (var sum in (string[])["sadd", "ssub", "uadd", "usub"])
                {
                    Add($"{sum}o_{bits}_{i}", $"i8 @NAME({type} %x, i8 %a, i8 %b)",
                        $" %s = call {{{type}, i1}} @llvm.{sum}.with.overflow.{type}({type} %x, {type} {constant})\n" +
                        $" %c = extractvalue {{{type}, i1}} %s, 1\n %r = select i1 %c, i8 %a, i8 %b\n ret i8 %r\n");
                }
            }
        }

        return (text.ToString(), names);

        void Add(string name, string head, string body)
        {
            names.Add(name);
            text.Append("define ").Append(head.Replace("NAME", name, StringComparison.Ordinal)).Append(" {\n").Append(body).Append("}\n");
        }
    }

    private async Task<string> PrintAsync(string file, string when, IReadOnlyList<string> functions, string[]? flags = null)
    {
        // a list too long for a command line: every function, and a name of its own for the command, as the build gives it
        var result = await ZigAsync([.. flags ?? [], "-mllvm", when, $"-DCHIPSHARP_PRINT={Guid.NewGuid():N}", "-S", file, "-o", file + ".s"]);
        Assert.All(functions, name => Assert.Contains($"# Machine code for function {name}:", result, StringComparison.Ordinal));
        return result;
    }

    private async Task<string> ZigAsync(params string[] arguments)
    {
        var result = await LlvmTools.RunAsync(AvrTools.Zig.FindZig(),
            ["cc", .. AvrCoreProgram.CompileFlags, "-Wno-unused-command-line-argument", .. arguments], _scratch);
        Assert.True(result.ExitCode == 0, result.ToString());
        return result.Output + result.Errors;
    }
}

using System.Text.Json.Nodes;
using ChipSharp.Abstractions;
using ChipSharp.Toolchain.Clang;

namespace ChipSharp.Tests.Avr;

/// <summary>
/// The toolchain's reading of LLVM's AVR assembly for the products LLVM 22.1.8 loses in r0 (AvrProducts: r/avr-r0-product,
/// 9dd15817 and c22bf77b): MUL leaves its product in r1:r0, and r0 is also where an access beyond Y+63 keeps the flags
/// (<c>in r0, 63</c> ... <c>out 63, r0</c>). Where the flags reach a read of a product, the accesses get a push and a pop of
/// r0; an access that stores the product itself goes through r24; what cannot be put right so is said, for the slower way.
/// Also the target's switch, "clang.lostProducts", and the note a build gives for an object compiled the slower way.
/// </summary>
public sealed class AvrProductsTests : IDisposable
{
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "chipsharp-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_scratch))
        {
            Directory.Delete(_scratch, recursive: true);
        }
    }

    [Fact]
    public void An_assembly_whose_products_are_read_before_any_access_is_left_as_it_is()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tret");

        Assert.False(AvrProducts.Repair(assembly, out var repaired, out var method));
        Assert.Null(repaired);
        Assert.Null(method);
    }

    /// <summary>
    /// The product, an access that takes the flags in r0, then the product's read: a push and a pop around the access.
    /// </summary>
    [Fact]
    public void A_product_lost_in_a_straight_run_gets_a_push_and_a_pop_of_r0_around_the_access()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret",
            "chipsharp_test_f = pm(Program_F)");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out var method));

        Assert.Equal("Program_F", method);
        Assert.Equal(Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tpush\tr0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tpop\tr0",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret",
            // LLVM's own assembler does not read its "pm(...)": written plainly in an assembly put right
            "chipsharp_test_f = Program_F"), repaired);
    }

    /// <summary>The access on one way of a branch only: it is put right there, and the other way is left alone.</summary>
    [Fact]
    public void A_product_lost_across_a_branch_is_put_right_on_the_way_with_the_access()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tcpi\tr20, 0",
            "\tbreq\t.LBB0_2",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tstd\tY+62, r25",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            ".LBB0_2:",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out var method));

        Assert.Equal("Program_F", method);
        Assert.Equal(Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tcpi\tr20, 0",
            "\tbreq\t.LBB0_2",
            "\tpush\tr0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tstd\tY+62, r25",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tpop\tr0",
            ".LBB0_2:",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret"), repaired);
    }

    /// <summary>
    /// The access in a loop between the product and its read: the push and the pop in the loop, each time round.
    /// </summary>
    [Fact]
    public void A_product_lost_across_a_loop_is_put_right_in_the_loop()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tldi\tr20, 3",
            ".LBB0_1:",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tdec\tr20",
            "\tbrne\t.LBB0_1",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out var method));

        // the method is the function's symbol, not a label of LLVM's inside it
        Assert.Equal("Program_F", method);
        Assert.Equal(Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tldi\tr20, 3",
            ".LBB0_1:",
            "\tpush\tr0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tpop\tr0",
            "\tdec\tr20",
            "\tbrne\t.LBB0_1",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret"), repaired);
    }

    /// <summary>Two accesses in a row, nothing between them that needs r0 or the stack: one push and one pop for both.</summary>
    [Fact]
    public void Accesses_in_a_row_share_one_push_and_pop()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 4",
            "\tstd\tY+62, r25",
            "\tsbiw\tr28, 4",
            "\tout\t63, r0",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out _));

        Assert.Equal(Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tpush\tr0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 4",
            "\tstd\tY+62, r25",
            "\tsbiw\tr28, 4",
            "\tout\t63, r0",
            "\tpop\tr0",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret"), repaired);
    }

    /// <summary>
    /// <c>std Y+62, r0</c> in the access stores the product itself, and would store the flags: it goes through r24, which
    /// is kept on the stack, and the product is back in r0 after the access (c22bf77b).
    /// </summary>
    [Fact]
    public void An_access_that_stores_the_product_itself_stores_it_through_r24()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tstd\tY+62, r0",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tclr\tr1",
            "\tret");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out var method));

        Assert.Equal("Program_F", method);
        Assert.Equal(Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tpush\tr24",
            "\tmov\tr24, r0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tstd\tY+62, r24",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tmov\tr0, r24",
            "\tpop\tr24",
            "\tclr\tr1",
            "\tret"), repaired);
    }

    /// <summary>A multiplication whose factor is the product before (<c>mul r0, r18</c>) reads it too.</summary>
    [Fact]
    public void A_multiplication_of_the_product_before_reads_it()
    {
        var assembly = Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tmul\tr0, r18",
            "\tmovw\tr24, r0",
            "\tclr\tr1",
            "\tret");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out _));

        Assert.Equal(Lines(
            "Program_F:",
            "\tmul\tr24, r22",
            "\tpush\tr0",
            "\tin\tr0, 63",
            "\tadiw\tr28, 2",
            "\tldd\tr25, Y+62",
            "\tsbiw\tr28, 2",
            "\tout\t63, r0",
            "\tpop\tr0",
            "\tmul\tr0, r18",
            "\tmovw\tr24, r0",
            "\tclr\tr1",
            "\tret"), repaired);
    }

    /// <summary>An interrupt handler keeps the flags in r0 and pushes them: that push is no read of a product.</summary>
    [Fact]
    public void An_interrupt_prologues_push_of_r0_is_no_lost_product()
    {
        var assembly = Lines(
            "__vector_11:",
            "\tpush\tr1",
            "\tpush\tr0",
            "\tin\tr0, 63",
            "\tpush\tr0",
            "\tclr\tr1",
            "\tpush\tr24",
            "\tmul\tr24, r24",
            "\tsts\tcounter, r0",
            "\tclr\tr1",
            "\tpop\tr24",
            "\tpop\tr0",
            "\tout\t63, r0",
            "\tpop\tr0",
            "\tpop\tr1",
            "\treti");

        Assert.False(AvrProducts.Repair(assembly, out var repaired, out _));
        Assert.Null(repaired);
    }

    /// <summary>
    /// The stack pointer changed between the access that took the flags and the line that puts them back (a frame set up
    /// with the product alive): a push and a pop cannot go around that, so the assembly cannot be put right in place. It
    /// says which function, for the build's note.
    /// </summary>
    [Fact]
    public void A_product_lost_where_the_stack_pointer_moves_in_between_cannot_be_put_right_in_place()
    {
        var assembly = Lines(
            "Program_G:",
            "\tret",
            "Program_F:",
            "\tmul\tr24, r22",
            "\tin\tr0, 63",
            "\tcli",
            "\tout\t62, r29",
            "\tout\t63, r0",
            "\tout\t61, r28",
            "\tmov\tr18, r0",
            "\tclr\tr1",
            "\tret");

        Assert.True(AvrProducts.Repair(assembly, out var repaired, out var method));

        Assert.Null(repaired);
        Assert.Equal("Program_F", method);
    }

    /// <summary>
    /// "clang.lostProducts" of an AVR's target: repair by default, withoutCoalescer, ignore; anything else is an error.
    /// </summary>
    [Fact]
    public void Each_value_of_lostProducts_is_its_mode_and_any_other_is_an_error()
    {
        Assert.Equal(AvrProducts.Mode.Repair, AvrProducts.ModeOf(Target("{}"), isAvr: true));
        Assert.Equal(AvrProducts.Mode.Repair, AvrProducts.ModeOf(Target("""{ "clang": { "flags": [] } }"""), isAvr: true));
        Assert.Equal(AvrProducts.Mode.Repair, AvrProducts.ModeOf(Target(Clang("repair")), isAvr: true));
        Assert.Equal(AvrProducts.Mode.WithoutCoalescer, AvrProducts.ModeOf(Target(Clang("withoutCoalescer")), isAvr: true));
        Assert.Equal(AvrProducts.Mode.Ignore, AvrProducts.ModeOf(Target(Clang("ignore")), isAvr: true));
        Assert.Null(AvrProducts.ModeOf(Target(Clang("anything")), isAvr: false));

        foreach (var other in new[] { "Repair", "off", "" })
        {
            var error = Assert.Throws<ChipSharpException>(() => AvrProducts.ModeOf(Target(Clang(other)), isAvr: true));
            Assert.Equal($"Target 'test-avr': 'clang.lostProducts' is \"{other}\"; it is \"repair\", \"withoutCoalescer\" or " +
                "\"ignore\".", error.Message);
        }

        // objects of a build that looked for lost products in another way are not taken from the build cache
        Assert.Equal(3, Enum.GetValues<AvrProducts.Mode>().Select(AvrProducts.CacheKey).Distinct().Count());
    }

    /// <summary>
    /// The note of a build some of whose objects were compiled without the coalescer: each method with its source (a
    /// function's part with its frame by the function's name), from the mark after the end of the object; or, when the target
    /// wants everything so, that; none for objects without the mark.
    /// </summary>
    [Fact]
    public void The_note_names_each_method_compiled_the_slower_way_or_says_everything_was()
    {
        Directory.CreateDirectory(_scratch);
        string Object(string name, string? method, bool marked)
        {
            var path = Path.Combine(_scratch, name);
            File.WriteAllBytes(path, [0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 2, 3, 0]);
            if (marked)
            {
                AvrProducts.MarkObject(path, method);
            }

            return path;
        }

        var plain = Object("plain.o", null, marked: false);
        var frame = Object("frame.o", "Program_Work.frame", marked: true);
        var other = Object("other.o", "P_Run", marked: true);
        var everything = Object("everything.o", null, marked: true);

        Assert.Null(AvrProducts.Note([("Program.ll", plain)]));
        Assert.Equal("Program_Work (Program.ll), P_Run (Other.ll): LLVM's code for the AVR would lose the result of a " +
            "multiplication here, and ChipSharp cannot put it right in place, so the whole file is compiled without LLVM's " +
            "register coalescer: the program is right, but some 10 to 20% bigger.",
            AvrProducts.Note([("runtime.c", plain), ("Program.ll", frame), ("Other.ll", other)]));
        Assert.Equal("the program and the runtime are compiled without LLVM's register coalescer, as the target's " +
            "\"clang.lostProducts\" says: some 10 to 20% more flash.",
            AvrProducts.Note([("Program.ll", everything), ("runtime.c", everything)]));
    }

    private static string Lines(params string[] lines) => string.Join('\n', lines);

    private static string Clang(string lostProducts) => $$"""{ "clang": { "lostProducts": "{{lostProducts}}" } }""";

    private static TargetDescription Target(string settings) => new()
    {
        Name = "test-avr",
        InheritanceChain = ["test-avr"],
        Backend = "llvm",
        Triple = "avr",
        PointerSize = 2,
        Endian = Endianness.Little,
        Settings = JsonNode.Parse(settings)!.AsObject(),
    };
}
